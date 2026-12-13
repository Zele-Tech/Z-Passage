// Modified for Z-Passage by Zele-Tech; this notice added 2026-12-02.
// Prior changes: patches 0001-0024; see FORK_CHANGES.md for archived patch dates.
/* Copyright (C) 2002-2005 RealVNC Ltd.  All Rights Reserved.
 * Copyright 2011 Pierre Ossman <ossman@cendio.se> for Cendio AB
 * Copyright (C) 2011 D. R. Commander.  All Rights Reserved.
 * 
 * This is free software; you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation; either version 2 of the License, or
 * (at your option) any later version.
 * 
 * This software is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this software; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307,
 * USA.
 */

#ifdef HAVE_CONFIG_H
#include <config.h>
#endif

#include <assert.h>
#include <chrono>
#include <string.h>
#include <stdio.h>
#include <ctype.h>
#include <stdlib.h>
#include <errno.h>
#include <signal.h>
#include <locale.h>
#include <fcntl.h>
#include <unistd.h>
#include <sys/stat.h>

#ifdef WIN32
#include <core/winerrno.h>
#include <direct.h>
#endif

#ifdef __APPLE__
#include <Carbon/Carbon.h>
#endif

#if !defined(WIN32) && !defined(__APPLE__)
#include <X11/Xlib.h>
#include <X11/XKBlib.h>
#endif

#include <core/Exception.h>
#include <rfb/Exception.h>
#include <core/Logger_stdio.h>
#include <core/LogWriter.h>
#include <core/Timer.h>
#include <core/time.h>

#ifdef HAVE_GNUTLS
#include <rfb/CSecurityTLS.h>
#endif

#include <core/xdgdirs.h>

#include <network/TcpSocket.h>
#include <rdr/InStream.h>

#include <FL/Fl_PNG_Image.H>
#include <FL/Fl_Sys_Menu_Bar.H>
#include <FL/fl_ask.H>
#include <FL/x.H>

#include "fltk/theme.h"
#include "fltk/util.h"
#include "i18n.h"
#include "parameters.h"
#include "CConn.h"
#include "PlcDiagnostics.h"
#include "PlcRetryGate.h"
#include "DesktopWindow.h"
#include "ServerDialog.h"
#include "UserDialog.h"
#include "touch.h"
#include "vncviewer.h"

#ifdef WIN32
#include "resource.h"
#include "win32.h"
#include "PlcNativeDialog.h"
#include "PlcLiveSettings.h"
#endif
#include "PlcAuthText.h"

static core::LogWriter vlog("main");

char vncServerName[VNCSERVERNAMELEN] = { '\0' };

static const char *argv0 = nullptr;

static bool inMainloop = false;
static bool exitMainloop = false;
static char *exitError = nullptr;
static bool fatalError = false;
static bool plcLoop = false;
static bool transportLost = false;
static plc::LossReason lastLoss = plc::LossReason::None;
static bool userClosed = false;
static bool authFailed = false;
static plc::RetryGate retryGate;

static const char *about_text()
{
  static char buffer[1024];

  // This is used in multiple places with potentially different
  // encodings, so we need to make sure we get a fresh string every
  // time.
  snprintf(buffer, sizeof(buffer),
           _("Z-Passage HMI (engine %s)\n"
             "Built on: %s\n"
             "Copyright (C) 1999-%d TigerVNC team and many others (see README.rst)\n"
             "See https://www.tigervnc.org for information on TigerVNC."),
           PACKAGE_VERSION, BUILD_TIMESTAMP, 2026);

  return buffer;
}


static void plcAlert(const char* message)
{
#ifdef WIN32
  plc::nativeMessage(nullptr, "Z-Passage HMI", message, MB_OK | MB_ICONERROR);
#else
  fl_alert("%s", message);
#endif
}

void abort_vncviewer(const char *error, ...)
{
  fatalError = true;

  // Prioritise the first error we get as that is probably the most
  // relevant one.
  if (exitError == nullptr) {
    va_list ap;

    va_start(ap, error);
    exitError = (char*)malloc(1024);
    vsnprintf(exitError, 1024, error, ap);
    va_end(ap);
  }

  if (inMainloop)
    exitMainloop = true;
  else {
    // We're early in the startup. Assume we can just exit().
    if (alertOnFatalError && (exitError != nullptr))
      plcAlert(exitError);
    exit(EXIT_FAILURE);
  }
}

void abort_connection(const char *error, ...)
{
  assert(inMainloop);

  // Prioritise the first error we get as that is probably the most
  // relevant one.
  if (exitError == nullptr) {
    va_list ap;

    va_start(ap, error);
    exitError = (char*)malloc(1024);
    vsnprintf(exitError, 1024, error, ap);
    va_end(ap);
  }

  exitMainloop = true;
}

void abort_connection_with_unexpected_error(const std::exception &e) {
  if (plcLoop && (dynamic_cast<const core::socket_error*>(&e) ||
                  dynamic_cast<const rdr::end_of_stream*>(&e))) {
    connection_lost(e.what(), dynamic_cast<const rdr::end_of_stream*>(&e) ? plc::LossReason::PeerClosed : plc::LossReason::Transport);
    return;
  }
  if (plcLoop) {
    abort_connection("%s", plc::connectionText(plcLanguage.getValueStr(), plc::failureTextKey(e.what())));
    return;
  }
  abort_connection(_("An unexpected error occurred when communicating "
                     "with the server:\n\n%s"), e.what());
}

void disconnect()
{
  userClosed = true;
  exitMainloop = true;
}

void connection_lost(const char* reason, plc::LossReason kind)
{
  if (!exitError) lastLoss = kind;
  transportLost = true;
  abort_connection("%s", reason);
}

bool toggle_plc_retry()
{
  if (!plcLoop || userClosed || fatalError) return retryGate.isPaused();
  bool paused = retryGate.toggle(plc::RetryGate::Clock::now());
  plc::appendEvent(plcDiagnosticsPath.getValueStr(), paused ? plc::Event::RetryPaused : plc::Event::RetryResumed);
  // Cancel only an in-progress startup. The window owns the control;
  // once a valid frame arrives the button is hidden and cannot stop live input.
  if (paused && !exitMainloop)
    connection_lost("Retry paused by user", plc::LossReason::Paused);
  return paused;
}

void plc_retry_now()
{
  if (plcLoop && !userClosed && !fatalError && exitMainloop)
    retryGate.now(plc::RetryGate::Clock::now());
}
void plc_retry_succeeded()
{
  if (plcLoop) retryGate.succeeded();
}

void plc_auth_failed() {
  authFailed=true;
  abort_connection("%s",plc::authText(plcLanguage.getValueStr(),plc::AuthText::FailedTitle));
}
bool should_disconnect()
{
  return exitMainloop;
}

void about_vncviewer()
{
  fl_message_title("Z-Passage");
  fl_message("%s", about_text());
}

#ifdef WIN32
// Named kernel objects keep ownership in the HMI process, not the manager.
// Windows releases them when the process terminates, including crashes.
class PlcInstance {
public:
  PlcInstance() = default;
  ~PlcInstance() {
    Fl::remove_timeout(poll, this);
    if (owned) {
      setState(State::Connecting);
      if (alive) ResetEvent(alive);
      ReleaseMutex(lock);
    }
    for (HANDLE h : {lock, activate, connected, retrying, failed, preview, alive, paused, stopped})
      if (h) CloseHandle(h);
  }
  bool acquire(const std::string& id) {
    if (id.empty()) return true; // Standalone upstream-style invocation.
    if (id.size() != 32 || id.find_first_not_of("0123456789abcdef") != std::string::npos)
      throw std::runtime_error("Invalid PLC profile ID");
    const std::string base = "Local\\ZeleTech.ZPassage.HMI." + id;
    activate = CreateEventA(nullptr, FALSE, FALSE, (base + ".Activate").c_str());
    if (!activate) throw std::runtime_error("Cannot create PLC activation event");
    lock = CreateMutexA(nullptr, FALSE, (base + ".Session").c_str());
    if (!lock) throw std::runtime_error("Cannot create PLC session lock");
    const DWORD result = WaitForSingleObject(lock, 0);
    if (result == WAIT_TIMEOUT) {
      if (!SetEvent(activate)) throw std::runtime_error("Cannot activate PLC session");
      return false;
    }
    if (result != WAIT_OBJECT_0 && result != WAIT_ABANDONED)
      throw std::runtime_error("Cannot acquire PLC session lock");
    owned = true;
    connected = CreateEventA(nullptr, TRUE, FALSE, (base + ".Connected").c_str());
    retrying = CreateEventA(nullptr, TRUE, FALSE, (base + ".Retrying").c_str());
    failed = CreateEventA(nullptr, TRUE, FALSE, (base + ".Failed").c_str());
    preview = CreateEventA(nullptr, FALSE, FALSE, (base + ".RefreshPreview").c_str());
    paused = CreateEventA(nullptr, TRUE, FALSE, (base + ".Paused").c_str());
    stopped = CreateEventA(nullptr, TRUE, FALSE, (base + ".Stopped").c_str());
    alive = CreateEventA(nullptr, TRUE, FALSE, (base + ".Alive").c_str());
    if (!connected || !retrying || !failed || !preview || !alive || !paused || !stopped)
      throw std::runtime_error("Cannot create PLC session events");
    ResetEvent(preview);
    setState(State::Connecting);
    SetEvent(alive);
    return true;
  }
  enum class State { Connecting, Connected, Retrying, Failed, Paused, Stopped };
  void setState(State state) {
    if (connected) (state == State::Connected ? SetEvent : ResetEvent)(connected);
    if (retrying) (state == State::Retrying ? SetEvent : ResetEvent)(retrying);
    if (failed) (state == State::Failed ? SetEvent : ResetEvent)(failed);
    if (paused) (state == State::Paused ? SetEvent : ResetEvent)(paused);
    if (stopped) (state == State::Stopped ? SetEvent : ResetEvent)(stopped);
  }
  void setConnection(CConn* c) { connection = c; optionsOnReady=false; }
  void watch(DesktopWindow* w) {
    window = w;
    if (activate) {
      window->restorePlcPlacement();
      refreshLive();
      Fl::add_timeout(0.1, poll, this);
    }
  }
  void stop() {
    Fl::remove_timeout(poll, this);
    if (window && owned) window->savePlcPlacement();
    window = nullptr;
  }
private:
  void refreshLive() {
    auto path=plc::dialogWide(plcLiveSettingsPath.getValueStr().c_str());
    if(path.empty()) return;
    HANDLE f=CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL,nullptr);
    if(f==INVALID_HANDLE_VALUE) return;
    char bytes[4097]; DWORD size=0;
    bool ok=ReadFile(f,bytes,sizeof(bytes),&size,nullptr)!=0; CloseHandle(f);
    if(!ok||size==0||size>4096) return;
    plc::LiveOptions next; if(!plc::parseLiveOptions(std::string(bytes,size),next)||next==applied) return;
    if(next.at("ViewOnly")=="1"&&!viewOnly) window->prepareViewOnly();
    bool retryChanged=false;
    for(const auto& item:next) {
      auto old=applied.find(item.first);
      if(old!=applied.end()&&old->second==item.second) continue;
      core::Configuration::setParam(item.first.c_str(),item.second.c_str());
      if(item.first=="PLCAutoReconnect"||item.first=="PLCRetrySeconds"||item.first=="PLCRetryLimit") retryChanged=true;
    }
    applied.swap(next);
    if(retryChanged) retryGate.configure(plcAutoReconnect,plcRetrySeconds,plcRetryLimit,plc::RetryGate::Clock::now());
    window->applyLiveOptions();
  }
  plc::LiveOptions applied;
  static void poll(void* data) {
    auto* self = static_cast<PlcInstance*>(data);
    if (!self->window) return;
    if (self->connection && self->connection->readyForInput()) {
      self->setState(State::Connected);
      if(!self->optionsOnReady) { self->optionsOnReady=true; try { self->window->applyLiveOptions(); } catch(const std::exception& e) { abort_connection_with_unexpected_error(e); } }
      if (WaitForSingleObject(self->preview, 0) == WAIT_OBJECT_0) {
        try { self->connection->requestPreview(); }
        catch (const std::exception& e) { abort_connection_with_unexpected_error(e); }
      }
    }
    if (WaitForSingleObject(self->activate, 0) == WAIT_OBJECT_0) {
      HWND hwnd = fl_xid(self->window);
      if (hwnd) {
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        if (!SetForegroundWindow(hwnd)) {
          FLASHWINFO flash = {sizeof(FLASHWINFO), hwnd, FLASHW_TRAY, 3, 0};
          FlashWindowEx(&flash);
        }
      }
    }
    if (++self->placementTicks >= 10) {
      try { self->refreshLive(); } catch (const std::exception& e) { vlog.error("Live settings: %s",e.what()); }
      self->placementTicks = 0;
      self->window->savePlcPlacement();
    }
    Fl::repeat_timeout(0.1, poll, data);
  }
  HANDLE lock = nullptr, activate = nullptr, connected = nullptr,
         retrying = nullptr, failed = nullptr, preview = nullptr, alive = nullptr, paused = nullptr, stopped = nullptr;
  bool owned = false, optionsOnReady=false;
  int placementTicks = 0;
  DesktopWindow* window = nullptr;
  CConn* connection = nullptr;
};
#endif

// One independently owned HMI window per viewer process. Only the RFB
// connection and its viewport are recreated on a transport failure.
static void plc_mainloop(const char* vncserver)
{
#ifdef WIN32
  PlcInstance instance;
  try {
    if (!instance.acquire(plcProfileId.getValueStr())) return;
  } catch (const std::exception& e) {
    plcAlert(e.what());
    return;
  }
#endif
  plcLoop = true;
  userClosed = false;
  retryGate = plc::RetryGate(plcAutoReconnect, plcRetrySeconds, plcRetryLimit);
#ifdef WIN32
  if (!plcProfileId.getValueStr().empty()) {
    fullScreen.setParam(false);
    // Explicit Manager -Maximize preference is applied after restoring placement.
  }
#endif
  DesktopWindow* window = new DesktopWindow(800, 600, nullptr, vncserver ? vncserver : "");
#ifdef WIN32
  instance.watch(window);
#endif
  while (!userClosed && !fatalError) {
    exitMainloop = false;
    transportLost = false;
    authFailed = false;
    lastLoss = plc::LossReason::None;
    window->setConnectionStage(1);
    plc::appendEvent(plcDiagnosticsPath.getValueStr(), plc::Event::Attempt);
    retryGate.begin();
    window->setRetryDisplay(1, retryGate.attempts(), retryGate.limit(), 0, 0, retryGate.automatic());
    CConn* cc = new CConn(window);
#ifdef WIN32
    instance.setConnection(cc);
#endif
    try { cc->connect(vncserver); }
    catch (const rfb::auth_cancelled&) { disconnect(); }
    catch (const rfb::auth_error&) {
#ifdef WIN32
      cc->resetPassword();
      plc::appendEvent(plcDiagnosticsPath.getValueStr(), plc::Event::AuthFailed);
      plc_auth_failed();
#else
      abort_connection("%s",plc::authText(plcLanguage.getValueStr(),plc::AuthText::FailedTitle));
#endif
    }
    catch (const std::exception& e) { abort_connection_with_unexpected_error(e); }
    while (!exitMainloop) {
      int next = core::Timer::checkTimeouts();
      if (next < 0)
        next = INT_MAX;
      if (Fl::wait((double)next / 1000.0) < 0.0) {
        userClosed = true;
        break;
      }
    }
#ifdef WIN32
    instance.setConnection(nullptr);
    instance.setState(PlcInstance::State::Connecting);
#endif
    delete cc;
    if (userClosed || fatalError)
      break;
#ifdef WIN32
    if(authFailed) {
      const auto lang=plcLanguage.getValueStr();
      using A=plc::AuthText;
      window->setConnectionStatus(plc::authText(lang,A::Failed));
      int choice=plc::nativeAuthFailure(fl_xid(window),lang);
      if(choice<0){
        fl_message_title(plc::authText(lang,A::FailedTitle));
        choice=fl_choice("%s",plc::authText(lang,A::Cancel),plc::authText(lang,A::Retry),plc::authText(lang,A::Edit),plc::authText(lang,A::Failed));
      }
      if(!userClosed&&!fatalError&&(choice==1||choice==2)) {
        UserDialog::chooseAuthRetry(choice);
        free(exitError); exitError=nullptr; retryGate=plc::RetryGate(plcAutoReconnect,plcRetrySeconds,plcRetryLimit);
        continue;
      }
      UserDialog::clearAttempt(); userClosed=true; break;
    }
#endif
    if (!transportLost) {
      plc::appendEvent(plcDiagnosticsPath.getValueStr(), plc::Event::SessionFailed);
      // Authentication/protocol errors must not be retried blindly.
#ifdef WIN32
      instance.setState(PlcInstance::State::Failed);
#endif
      window->setRetryControl(false, false);
      window->setConnectionStatus(exitError ? exitError : plc::connectionText(plcLanguage.getValueStr(),plc::ConnectionText::SessionEnded));
      while (!userClosed && !fatalError && Fl::wait() >= 0.0) {}
      break;
    }
    window->setLossReason(lastLoss);
    free(exitError);
    exitError = nullptr;
    if (!retryGate.isPaused()) plc::appendEvent(plcDiagnosticsPath.getValueStr(), plc::Event::TransportLost);
    retryGate.failed(plc::RetryGate::Clock::now());
    int previousState = -1;
    while (!userClosed && !fatalError) {
      const auto now = plc::RetryGate::Clock::now();
      if (retryGate.canAttempt(now)) break;
      const int state = retryGate.stopped() ? 4 : retryGate.isPaused() ? 3 : 2;
      if (state != previousState) {
#ifdef WIN32
        instance.setState(state == 2 ? PlcInstance::State::Retrying : state == 3 ? PlcInstance::State::Paused : PlcInstance::State::Stopped);
#endif
        if (state == 4) plc::appendEvent(plcDiagnosticsPath.getValueStr(), plc::Event::RetryStopped);
        previousState = state;
      }
      window->setRetryDisplay(state, state == 4 ? retryGate.attempts() : retryGate.nextAttempt(),
          retryGate.limit(), retryGate.secondsLeft(now), retryGate.fraction(now), retryGate.automatic());
      if (Fl::wait(state == 2 ? 0.05 : 0.25) < 0.0) {
        userClosed = true;
        break;
      }
    }
  }
#ifdef WIN32
  UserDialog::clearAttempt();
  instance.stop();
#endif
  delete window;
  plc::appendEvent(plcDiagnosticsPath.getValueStr(), plc::Event::Closed);
  free(exitError);
  exitError = nullptr;
  plcLoop = false;
}

static void mainloop(const char* vncserver, network::Socket* sock)
{
  if (plcPersistentWindow && !sock) {
    plc_mainloop(vncserver);
    return;
  }
  while (true) {
    CConn *cc;

    exitMainloop = false;

    cc = new CConn();
    cc->connect(vncserver, sock);

    while (!exitMainloop) {
      int next_timer;

      next_timer = core::Timer::checkTimeouts();
      if (next_timer < 0)
        next_timer = INT_MAX;

      if (Fl::wait((double)next_timer / 1000.0) < 0.0) {
        vlog.error(_("Internal FLTK error. Exiting."));
        exit(-1);
      }
    }

    delete cc;

    if (fatalError) {
      assert(exitError != nullptr);
      if (alertOnFatalError)
        plcAlert(exitError);
      break;
    }

    if (exitError == nullptr)
      break;

    if(reconnectOnError && (sock == nullptr)) {
      int ret;
      ret = fl_choice(_("%s\n\n"
                        "Attempt to reconnect?"),
                      nullptr, fl_yes, fl_no, exitError);
      free(exitError);
      exitError = nullptr;
      if (ret == 1)
        continue;
      else
        break;
    }

    if (alertOnFatalError)
      plcAlert(exitError);

    break;
  }
}

#ifdef __APPLE__
static void about_callback(Fl_Widget* /*widget*/, void* /*data*/)
{
  about_vncviewer();
}

static void new_connection_cb(Fl_Widget* /*widget*/, void* /*data*/)
{
  const char *argv[2];
  pid_t pid;

  pid = fork();
  if (pid == -1) {
    vlog.error(_("Error starting new connection: %s"), strerror(errno));
    return;
  }

  if (pid != 0)
    return;

  argv[0] = argv0;
  argv[1] = nullptr;

  execvp(argv[0], (char * const *)argv);

  vlog.error(_("Error starting new connection: %s"), strerror(errno));
  _exit(1);
}
#endif

static void CleanupSignalHandler(int sig)
{
  // CleanupSignalHandler allows C++ object cleanup to happen because it calls
  // exit() rather than the default which is to abort.
  vlog.info(_("Termination signal %d has been received. Z-Passage HMI will now exit."), sig);
  exit(1);
}

static const char* getlocaledir()
{
#if defined(WIN32)
  static char localebuf[PATH_MAX];
  char *slash;

  GetModuleFileName(nullptr, localebuf, sizeof(localebuf));

  slash = strrchr(localebuf, '\\');
  if (slash == nullptr)
    return nullptr;

  *slash = '\0';

  if ((strlen(localebuf) + strlen("\\locale")) >= sizeof(localebuf))
    return nullptr;

  strcat(localebuf, "\\locale");

  return localebuf;
#elif defined(__APPLE__)
  CFBundleRef bundle;
  CFURLRef localeurl;
  CFStringRef localestr;
  Boolean ret;

  static char localebuf[PATH_MAX];

  bundle = CFBundleGetMainBundle();
  if (bundle == nullptr)
    return nullptr;

  localeurl = CFBundleCopyResourceURL(bundle, CFSTR("locale"),
                                      nullptr, nullptr);
  if (localeurl == nullptr)
    return nullptr;

  localestr = CFURLCopyFileSystemPath(localeurl, kCFURLPOSIXPathStyle);

  CFRelease(localeurl);

  ret = CFStringGetCString(localestr, localebuf, sizeof(localebuf),
                           kCFStringEncodingUTF8);
  if (!ret)
    return nullptr;

  return localebuf;
#else
  return CMAKE_INSTALL_FULL_LOCALEDIR;
#endif
}
static void init_fltk()
{
  // Adjust look of FLTK
  init_theme();

  // Proper Gnome Shell integration requires that we set a sensible
  // WM_CLASS for the window.
  Fl_Window::default_xclass("Z-Passage-HMI");

  // Set the default icon for all windows.
#ifdef WIN32
  HICON lg, sm;

  lg = (HICON)LoadImage(GetModuleHandle(nullptr),
                        MAKEINTRESOURCE(IDI_ICON),
                        IMAGE_ICON, GetSystemMetrics(SM_CXICON),
                        GetSystemMetrics(SM_CYICON),
                        LR_DEFAULTCOLOR | LR_SHARED);
  sm = (HICON)LoadImage(GetModuleHandle(nullptr),
                        MAKEINTRESOURCE(IDI_ICON),
                        IMAGE_ICON, GetSystemMetrics(SM_CXSMICON),
                        GetSystemMetrics(SM_CYSMICON),
                        LR_DEFAULTCOLOR | LR_SHARED);

  Fl_Window::default_icons(lg, sm);
#elif ! defined(__APPLE__)
  const int icon_sizes[] = {128, 64, 48, 32, 24, 22, 16};

  Fl_PNG_Image *icons[sizeof(icon_sizes)/sizeof(icon_sizes[0])];
  int count;

  count = 0;

  // FIXME: Follow icon theme specification
  for (int icon_size : icon_sizes) {
      char icon_path[PATH_MAX];
      bool exists;

      sprintf(icon_path, "%s/icons/hicolor/%dx%d/apps/tigervnc.png",
              CMAKE_INSTALL_FULL_DATADIR, icon_size, icon_size);

      struct stat st;
      if (stat(icon_path, &st) != 0)
        exists = false;
      else
        exists = true;

      if (exists) {
          icons[count] = new Fl_PNG_Image(icon_path);
          if (icons[count]->w() == 0 ||
              icons[count]->h() == 0 ||
              icons[count]->d() != 4) {
              delete icons[count];
              continue;
          }

          count++;
      }
  }

  Fl_Window::default_icons((const Fl_RGB_Image**)icons, count);

  for (int i = 0;i < count;i++)
      delete icons[i];
#endif

  // Turn off the annoying behaviour where popups track the mouse.
  fl_message_hotspot(false);

  // Avoid empty titles for popups
  fl_message_title_default("Z-Passage");

  // FLTK exposes these so that we can translate them.
  fl_no     = _("No");
  fl_yes    = _("Yes");
  fl_ok     = _("OK");
  fl_cancel = _("Cancel");
  fl_close  = _("Close");

#ifdef __APPLE__
  /* Needs trailing space */
  static char fltk_about[16];
  snprintf(fltk_about, sizeof(fltk_about), "%s ", _("About"));
  Fl_Mac_App_Menu::about = fltk_about;
  static char fltk_hide[16];
  snprintf(fltk_hide, sizeof(fltk_hide), "%s ", _("Hide"));
  Fl_Mac_App_Menu::hide = fltk_hide;
  static char fltk_quit[16];
  snprintf(fltk_quit, sizeof(fltk_quit), "%s ", _("Quit"));
  Fl_Mac_App_Menu::quit = fltk_quit;

  Fl_Mac_App_Menu::print = ""; // Don't want the print item
  Fl_Mac_App_Menu::services = _("Services");
  Fl_Mac_App_Menu::hide_others = _("Hide others");
  Fl_Mac_App_Menu::show = _("Show all");

  fl_mac_set_about(about_callback, nullptr);

  Fl_Sys_Menu_Bar *menubar;
  char buffer[1024];
  menubar = new Fl_Sys_Menu_Bar(0, 0, 500, 25);
  // Fl_Sys_Menu_Bar overrides methods without them being virtual,
  // which means we cannot use our generic Fl_Menu_ helpers.
  if (fltk_menu_escape(p_("SysMenu|", "&File"),
                       buffer, sizeof(buffer)) < sizeof(buffer))
      menubar->add(buffer, 0, nullptr, nullptr, FL_SUBMENU);
  if (fltk_menu_escape(p_("SysMenu|File|", "&New Connection"),
                       buffer, sizeof(buffer)) < sizeof(buffer))
      menubar->insert(1, buffer, FL_COMMAND | 'n', new_connection_cb);
#endif
}

static void usage(const char *programName)
{
#ifdef WIN32
  // If we don't have a console then we need to create one for output
  if (GetConsoleWindow() == nullptr) {
    HANDLE handle;
    int fd;

    AllocConsole();

    handle = GetStdHandle(STD_ERROR_HANDLE);
    fd = _open_osfhandle((intptr_t)handle, O_TEXT);
    *stderr = *fdopen(fd, "w");
  }
#endif

  fprintf(stderr, _(
          "\n"
          "Usage: %s [parameters] [host][:displayNum]\n"
          "       %s [parameters] [host][::port]\n"
#ifndef WIN32
          "       %s [parameters] [unix socket]\n"
#endif
          "       %s [parameters] -listen [port]\n"
          "       %s [parameters] [.tigervnc file]\n"),
          programName, programName,
#ifndef WIN32
          programName,
#endif
          programName, programName);

#if !defined(WIN32) && !defined(__APPLE__)
  fprintf(stderr, _("\n"
          "Options:\n\n"
          "  -display Xdisplay  - Specifies the X display for the viewer window\n"
          "  -geometry geometry - Initial position of the main viewer window. See the\n"
          "                       man page for details.\n"));
#endif

  fprintf(stderr, _("\n"
          "Parameters can be turned on with -<param> or off with -<param>=0\n"
          "Parameters which take a value can be specified as "
          "-<param> <value>\n"
          "Other valid forms are <param>=<value> -<param>=<value> "
          "--<param>=<value>\n"
          "Parameter names are case-insensitive.  The parameters are:\n\n"));
  core::Configuration::listParams(79, 14);

#ifdef WIN32
  // Just wait for the user to kill the console window
  Sleep(INFINITE);
#endif

  exit(1);
}

static void
potentiallyLoadConfigurationFile(const char *filename)
{
  const bool hasPathSeparator = (strchr(filename, '/') != nullptr ||
                                 (strchr(filename, '\\')) != nullptr);

  if (hasPathSeparator) {
#ifndef WIN32
    struct stat sb;

    // This might be a UNIX socket, we need to check
    if (stat(filename, &sb) == -1) {
      // Some access problem; let loadViewerParameters() deal with it...
    } else {
      if ((sb.st_mode & S_IFMT) == S_IFSOCK)
        return;
    }
#endif

    try {
      const char* newServerName;
      newServerName = loadViewerParameters(filename);
      // This might be empty, but we still need to clear it so we
      // don't try to connect to the filename
      strncpy(vncServerName, newServerName, VNCSERVERNAMELEN-1);
      vncServerName[VNCSERVERNAMELEN-1] = '\0';
    } catch (std::exception& e) {
      vlog.error("%s", e.what());
      abort_vncviewer(_("Unable to load the specified configuration "
                        "file:\n\n%s"), e.what());
    }
  }
}

static void
migrateDeprecatedOptions()
{
  if (fullScreenAllMonitors) {
    vlog.info(_("FullScreenAllMonitors is deprecated, set FullScreenMode to 'all' instead"));

    fullScreenMode.setParam("all");
  }
  if (dotWhenNoCursor) {
    vlog.info(_("DotWhenNoCursor is deprecated, set AlwaysCursor to 1 and CursorType to 'Dot' instead"));

    alwaysCursor.setParam(true);
    cursorType.setParam("Dot");
  }
}

static void
create_base_dirs()
{
  const char *dir;

  dir = core::getvncconfigdir();
  if (dir == nullptr) {
    vlog.error(_("Could not determine VNC config directory path"));
    return;
  }

#ifndef WIN32
  const char *dotdir = strrchr(dir, '.');
  if (dotdir != nullptr && strcmp(dotdir, ".vnc") == 0)
    vlog.info(_("~/.vnc is deprecated, please consult 'man vncviewer' for paths to migrate to."));
#endif

  if (core::mkdir_p(dir, 0755) == -1) {
    if (errno != EEXIST)
      vlog.error(_("Could not create VNC config directory \"%s\": %s"),
                 dir, strerror(errno));
  }

  dir = core::getvncdatadir();
  if (dir == nullptr) {
    vlog.error(_("Could not determine VNC data directory path"));
    return;
  }

  if (core::mkdir_p(dir, 0755) == -1) {
    if (errno != EEXIST)
      vlog.error(_("Could not create VNC data directory \"%s\": %s"),
                 dir, strerror(errno));
  }

  dir = core::getvncstatedir();
  if (dir == nullptr) {
    vlog.error(_("Could not determine VNC state directory path"));
    return;
  }

  if (core::mkdir_p(dir, 0755) == -1) {
    if (errno != EEXIST)
      vlog.error(_("Could not create VNC state directory \"%s\": %s"),
                 dir, strerror(errno));
  }
}

#ifndef WIN32
static void
createTunnel(const char *gatewayHost, const char *remoteHost,
             int remotePort, int localPort)
{
  const char *cmd = getenv("VNC_VIA_CMD");
  char *cmd2, *percent;
  char lport[10], rport[10];
  sprintf(lport, "%d", localPort);
  sprintf(rport, "%d", remotePort);
  setenv("G", gatewayHost, 1);
  setenv("H", remoteHost, 1);
  setenv("R", rport, 1);
  setenv("L", lport, 1);
  if (!cmd)
    cmd = "/usr/bin/ssh -f -L \"$L\":\"$H\":\"$R\" \"$G\" sleep 20";
  /* Compatibility with TigerVNC's method. */
  cmd2 = strdup(cmd);
  while ((percent = strchr(cmd2, '%')) != nullptr)
    *percent = '$';
  int res = system(cmd2);
  if (res != 0)
    fprintf(stderr, "Failed to create tunnel: '%s' returned %d\n", cmd2, res);
  free(cmd2);
}

static void mktunnel()
{
  const char *gatewayHost;
  std::string remoteHost;
  int localPort = network::findFreeTcpPort();
  int remotePort;

  network::getHostAndPort(vncServerName, &remoteHost, &remotePort);
  snprintf(vncServerName, VNCSERVERNAMELEN, "localhost::%d", localPort);
  vncServerName[VNCSERVERNAMELEN - 1] = '\0';
  gatewayHost = (const char*)via;
  createTunnel(gatewayHost, remoteHost.c_str(), remotePort, localPort);
}
#endif /* !WIN32 */

int main(int argc, char** argv)
{
  const char *localedir;
#ifdef WIN32
  const char* messageDomain="z-passage-hmi";
#else
  const char* messageDomain=PACKAGE_NAME;
#endif

  argv0 = argv[0];

  setlocale(LC_ALL, "");

  localedir = getlocaledir();
  if (localedir == nullptr)
    fprintf(stderr, "Failed to determine locale directory\n");
  else
    bindtextdomain(messageDomain, localedir);
  textdomain(messageDomain);

  // Write about text to console, still using normal locale codeset
  fprintf(stderr,"\n%s\n", about_text());

  // Set gettext codeset to what our GUI toolkit uses. Since we are
  // passing strings from strerror/gai_strerror to the GUI, these must
  // be in GUI codeset as well.
  bind_textdomain_codeset(messageDomain, "UTF-8");
  bind_textdomain_codeset("libc", "UTF-8");

  core::initStdIOLoggers();
  core::LogWriter::setLogParams("*:stderr:30");

#ifdef SIGHUP
  signal(SIGHUP, CleanupSignalHandler);
#endif
  signal(SIGINT, CleanupSignalHandler);
  signal(SIGTERM, CleanupSignalHandler);

#ifndef WIN32
  /* Load the default parameter settings */
  char defaultServerName[VNCSERVERNAMELEN] = "";
  try {
    const char* configServerName;
    configServerName = loadViewerParameters(nullptr);
    if (configServerName != nullptr) {
      strncpy(defaultServerName, configServerName, VNCSERVERNAMELEN-1);
      defaultServerName[VNCSERVERNAMELEN-1] = '\0';
    }
  } catch (std::exception& e) {
    vlog.error("%s", e.what());
  }

#endif

  for (int i = 1; i < argc;) {
    int ret;

    ret = core::Configuration::handleParamArg(argc, argv, i);
    if (ret > 0) {
      i += ret;
      continue;
    }

    if (strcmp(argv[i], "-h") == 0 ||
        strcmp(argv[i], "--help") == 0) {
      usage(argv[0]);
    }

    if (strcmp(argv[i], "-v") == 0 ||
        strcmp(argv[i], "--version") == 0) {
      /* We already print version on every start */
      return 0;
    }

    if (argv[i][0] == '-') {
      fprintf(stderr, "\n");
      fprintf(stderr, _("%s: Unrecognized option '%s'\n"),
              argv[0], argv[i]);
      fprintf(stderr, _("See '%s --help' for more information.\n"),
              argv[0]);
      exit(1);
    }

    if (vncServerName[0] != '\0') {
      fprintf(stderr, "\n");
      fprintf(stderr, _("%s: Extra argument '%s'\n"), argv[0], argv[i]);
      fprintf(stderr, _("See '%s --help' for more information.\n"),
              argv[0]);
      exit(0);
    }

    strncpy(vncServerName, argv[i], VNCSERVERNAMELEN);
    vncServerName[VNCSERVERNAMELEN - 1] = '\0';
    i++;
  }

#if !defined(WIN32) && !defined(__APPLE__)
  if (strcmp(display, "") != 0) {
    Fl::display(display);
  }
  fl_open_display();
  XkbSetDetectableAutoRepeat(fl_display, True, nullptr);
#endif

  init_fltk();
  enable_touch();

#ifdef WIN32
  // The installed HMI engine accepts managed profile launches only. Never
  // load a legacy default, open the upstream server dialog, or listen for peers.
  if (!plcPersistentWindow || listenMode || vncServerName[0] == '\0' ||
      plcProfileId.getValueStr().empty()) {
    plc::nativeMessage(nullptr, "Z-Passage HMI",
        plc::connectionText(plcLanguage.getValueStr(),plc::ConnectionText::OpenSavedPlc), MB_OK | MB_ICONINFORMATION);
    return 1;
  }
#else
  // Upstream configuration files are retained for non-Windows development.
  potentiallyLoadConfigurationFile(vncServerName);
#endif

  migrateDeprecatedOptions();

  create_base_dirs();

  network::Socket* sock = nullptr;

#ifndef WIN32
  /* Specifying -via and -listen together is nonsense */
  if (listenMode && strlen(via) > 0) {
    // TRANSLATORS: "Parameters" are command line arguments, or settings
    // from a file or the Windows registry.
    vlog.error(_("Parameters -listen and -via are incompatible"));
    abort_vncviewer(_("Parameters -listen and -via are incompatible"));
    return 1; /* Not reached */
  }
#endif

  if (listenMode) {
    std::list<network::SocketListener*> listeners;
    try {
      int port = 5500;
      if (isdigit(vncServerName[0]))
        port = atoi(vncServerName);

      createTcpListeners(&listeners, nullptr, port);
      if (listeners.empty())
        throw std::runtime_error(_("Unable to listen for incoming connections"));

      vlog.info(_("Listening on port %d"), port);

      /* Wait for a connection */
      while (sock == nullptr) {
        fd_set rfds;
        FD_ZERO(&rfds);
        for (network::SocketListener* listener : listeners)
          FD_SET(listener->getFd(), &rfds);

        int n = select(FD_SETSIZE, &rfds, nullptr, nullptr, nullptr);
        if (n < 0) {
          if (errno == EINTR) {
            vlog.debug("Interrupted select() system call");
            continue;
          } else {
            throw core::socket_error("select", errno);
          }
        }

        for (network::SocketListener* listener : listeners)
          if (FD_ISSET(listener->getFd(), &rfds)) {
            sock = listener->accept();
            if (sock)
              /* Got a connection */
              break;
          }
      }
    } catch (std::exception& e) {
      vlog.error("%s", e.what());
      abort_vncviewer(_("Failure waiting for incoming VNC connection:\n\n%s"), e.what());
      return 1; /* Not reached */
    }

    while (!listeners.empty()) {
      delete listeners.back();
      listeners.pop_back();
    }
  } else {
#ifndef WIN32
    if (vncServerName[0] == '\0') {
      ServerDialog::run(defaultServerName, vncServerName);
      if (vncServerName[0] == '\0')
        return 1;
    }

#endif

#ifndef WIN32
    if (strlen(via) > 0) {
      try {
        mktunnel();
      } catch (std::exception& e) {
        vlog.error("%s", e.what());
        abort_vncviewer(_("Failure setting up encrypted tunnel:\n\n%s"), e.what());
      }
    }
#endif
  }

  inMainloop = true;
  mainloop(vncServerName, sock);
  inMainloop = false;

  return 0;
}
