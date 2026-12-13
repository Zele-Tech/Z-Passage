// Modified for Z-Passage by Zele-Tech; this notice added 2026-12-02.
// Prior changes: patches 0001-0024; see FORK_CHANGES.md for archived patch dates.
/* Copyright (C) 2002-2005 RealVNC Ltd.  All Rights Reserved.
 * Copyright 2011-2025 Pierre Ossman <ossman@cendio.se> for Cendio AB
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

#include <algorithm>
#include <cmath>

#include <assert.h>
#include <stdio.h>
#include <string.h>
#include <time.h>
#include <unistd.h>
#include <sys/time.h>

#include <core/LogWriter.h>
#include <core/string.h>
#include <core/time.h>

#include <rfb/CMsgWriter.h>
#include <rfb/ScreenSet.h>

#include "DesktopWindow.h"
#include "OptionsDialog.h"
#include "i18n.h"
#include "parameters.h"
#include "vncviewer.h"
#include "CConn.h"
#include "Surface.h"
#include "Viewport.h"
#include "PlcScaling.h"
#include "touch.h"
#include "fltk/event_dispatch_handler.h"

#include <FL/Fl.H>
#include <FL/Fl_Button.H>
#include "PlcRetryText.h"
#include "PlcRetryPresentation.h"
#include "PlcReconnectPaint.h"
#include <FL/Fl_Image_Surface.H>
#include <FL/Fl_Scrollbar.H>
#include <FL/fl_draw.H>
#include <FL/x.H>

#ifdef WIN32
#include "win32.h"
#include <commctrl.h>
#include <dwmapi.h>
#include <shellapi.h>
#include "PlcMenuText.h"
#include "PlcNativeDialog.h"
#include "PlcToolbarPolicy.h"
#include "PlcWindowAppearance.h"
#include <windowsx.h>
#endif

#ifdef __APPLE__
#include "cocoa.h"
#include <Carbon/Carbon.h>
#endif

// width of each "edge" region where scrolling happens,
// as a ratio compared to the window size
// default: 1/16th of the window size
#define EDGE_SCROLL_SIZE 16
// edge width is calculated at runtime; these values are just examples
static int edge_scroll_size_x = 128;
static int edge_scroll_size_y = 96;
// maximum pixels to scroll per frame
#define EDGE_SCROLL_SPEED 16
// how long to wait between viewport scroll position changes
// default: roughly 60 fps for smooth motion
#define EDGE_SCROLL_SECONDS_PER_FRAME 0.016666

// Time before we show an overlay tip again
const time_t OVERLAY_REPEAT_TIMEOUT = 600;

static core::LogWriter vlog("DesktopWindow");

// Global due to http://www.fltk.org/str.php?L2177 and the similar
// issue for Fl::event_dispatch.
static std::set<DesktopWindow *> instances;

#ifdef WIN32
// Monitor device interface ID is more stable than its current screen index.
static std::wstring plcMonitorId(HMONITOR monitor)
{
  MONITORINFOEXW info = {};
  info.cbSize = sizeof(info);
  if (!monitor || !GetMonitorInfoW(monitor, reinterpret_cast<MONITORINFO*>(&info)))
    return L"";
  DISPLAY_DEVICEW device = {};
  device.cb = sizeof(device);
  if (EnumDisplayDevicesW(info.szDevice, 0, &device, EDD_GET_DEVICE_INTERFACE_NAME) && device.DeviceID[0])
    return device.DeviceID;
  return info.szDevice;
}

struct PLCMonitorSearch {
  const std::wstring* id;
  bool found;
  HMONITOR monitor;
};
static BOOL CALLBACK plcFindMonitor(HMONITOR monitor, HDC, LPRECT, LPARAM data)
{
  PLCMonitorSearch* search = reinterpret_cast<PLCMonitorSearch*>(data);
  if (plcMonitorId(monitor) == *search->id) {
    search->found = true;
    search->monitor = monitor;
    return FALSE;
  }
  return TRUE;
}
#endif

#ifdef WIN32
namespace {
// Independent of upstream config and monitor index; one value per stable PLC GUID.
struct PlcPlacementRecord {
  DWORD version;
  int x, y, w, h;
  DWORD fullscreen;
  wchar_t monitor[512];
};
const wchar_t* plcPlacementKey = L"Software\\Zele-Tech\\Z-Passage\\Placement";
std::wstring plcPlacementName()
{
  auto id = plcProfileId.getValueStr();
  if (id.size() != 32 || id.find_first_not_of("0123456789abcdef") != std::string::npos)
    return L"";
  return std::wstring(id.begin(), id.end());
}
bool validPlacement(const PlcPlacementRecord& r)
{
  return r.version == 1 && r.w > 0 && r.h > 0 && r.w <= 32768 && r.h <= 32768 &&
         r.x >= -32768 && r.x <= 32768 && r.y >= -32768 && r.y <= 32768 &&
         r.fullscreen <= 1 && r.monitor[0] && r.monitor[511] == 0;
}
HMONITOR findPlcMonitor(const std::wstring& id)
{
  PLCMonitorSearch search = {&id, false, nullptr};
  EnumDisplayMonitors(nullptr, nullptr, plcFindMonitor, reinterpret_cast<LPARAM>(&search));
  return search.monitor;
}
bool placePlcWindow(HWND hwnd, HMONITOR monitor, int x, int y, int width, int height, bool center)
{
  MONITORINFO info = {}; info.cbSize = sizeof(info);
  if (!monitor || !GetMonitorInfoW(monitor, &info)) return false;
  const auto& a = info.rcWork;
  const int aw = a.right-a.left, ah = a.bottom-a.top;
  if (aw <= 0 || ah <= 0) return false;
  width = (std::min)(aw, (std::max)(200, width));
  height = (std::min)(ah, (std::max)(150, height));
  x = center ? (aw-width)/2 : (std::max)(0, (std::min)(aw-width, x));
  y = center ? (ah-height)/2 : (std::max)(0, (std::min)(ah-height, y));
  return SetWindowPos(hwnd, nullptr, a.left+x, a.top+y, width, height,
                      SWP_NOACTIVATE | SWP_NOZORDER) != FALSE;
}
}

void DesktopWindow::restorePlcPlacement()
{
  auto name = plcPlacementName(); if (name.empty()) return;
  PlcPlacementRecord r = {}; DWORD size = sizeof(r);
  if (RegGetValueW(HKEY_CURRENT_USER, plcPlacementKey, name.c_str(), RRF_RT_REG_BINARY,
                   nullptr, &r, &size) != ERROR_SUCCESS || size != sizeof(r) || !validPlacement(r)) {
    if (plcStartupFullscreen) { fullscreen_on(); fullScreen.setParam(true); }
    else if (::maximize) { savePlcPlacement(); maximizeWindow(); }
    return;
  }
  HWND hwnd = fl_xid(this); if (!hwnd) return;
  HMONITOR monitor = findPlcMonitor(r.monitor);
  const bool missing = !monitor;
  if (missing) monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTOPRIMARY);
  if (!placePlcWindow(hwnd, monitor, r.x, r.y, r.w, r.h, missing)) return;
  savePlcPlacement(); // remember normal rectangle before fullscreen
  if ((plcStartupFullscreen || (r.fullscreen && !::maximize)) && !missing) { fullscreen_on(); fullScreen.setParam(true); }
  else if (::maximize && !plcStartupFullscreen) {
    if (fullscreen_active()) { fullscreen_off(); fullScreen.setParam(false); }
    maximizeWindow();
  }
  savePlcPlacement();
}

void DesktopWindow::savePlcPlacement()
{
  auto name = plcPlacementName(); if (name.empty() || !shown()) return;
  HWND hwnd = fl_xid(this); if (!hwnd || IsIconic(hwnd)) return;
  HMONITOR monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
  auto id = plcMonitorId(monitor);
  if (id.empty() || id.size() >= 512) return;
  // If a fullscreen monitor vanishes, do not persist a different fullscreen target.
  if (fullscreen_active() && !plcFullscreenMonitor.empty() && !findPlcMonitor(plcFullscreenMonitor)) {
    fullscreen_off(); fullScreen.setParam(false);
    monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTOPRIMARY);
    placePlcWindow(hwnd, monitor, 0, 0, plcNormalW, plcNormalH, true);
    plcFullscreenMonitor.clear();
    id = plcMonitorId(monitor);
    if (id.empty() || id.size() >= 512) return;
  }
  if (!fullscreen_active() && !IsZoomed(hwnd)) {
    RECT rect; MONITORINFO mi = {}; mi.cbSize = sizeof(mi);
    if (GetWindowRect(hwnd, &rect) && GetMonitorInfoW(monitor, &mi)) {
      plcNormalX = rect.left-mi.rcWork.left; plcNormalY = rect.top-mi.rcWork.top;
      plcNormalW = rect.right-rect.left; plcNormalH = rect.bottom-rect.top;
      plcNormalMonitor = id; plcNormalValid = true;
    }
  }
  if (!plcNormalValid) return;
  PlcPlacementRecord r = {};
  r.version = 1; r.x = plcNormalX; r.y = plcNormalY;
  r.w = plcNormalW; r.h = plcNormalH; r.fullscreen = fullscreen_active() ? 1 : 0;
  const auto& savedId = r.fullscreen ? id : plcNormalMonitor;
  std::copy(savedId.begin(), savedId.end(), r.monitor);
  if (!validPlacement(r)) return;
  PlcPlacementRecord old = {}; DWORD size = sizeof(old);
  if (RegGetValueW(HKEY_CURRENT_USER, plcPlacementKey, name.c_str(), RRF_RT_REG_BINARY,
                   nullptr, &old, &size) == ERROR_SUCCESS && size == sizeof(old) &&
      memcmp(&old, &r, sizeof(r)) == 0) return;
  HKEY key;
  if (RegCreateKeyExW(HKEY_CURRENT_USER, plcPlacementKey, 0, nullptr, 0, KEY_SET_VALUE,
                      nullptr, &key, nullptr) == ERROR_SUCCESS) {
    RegSetValueExW(key, name.c_str(), 0, REG_BINARY, reinterpret_cast<const BYTE*>(&r), sizeof(r));
    RegCloseKey(key);
  }
}
#endif

#ifdef WIN32
// Only the disconnected UI uses this FLTK buffer. The live framebuffer
// continues to use the existing TigerVNC Surface rendering path.
struct DesktopWindow::ReconnectBuffer {
  Fl_Offscreen bitmap;
  int width, height;
  ReconnectBuffer(int w, int h)
    : bitmap(fl_create_offscreen(w, h)), width(w), height(h) {}
  ~ReconnectBuffer() { if (bitmap) fl_delete_offscreen(bitmap); }
};

void DesktopWindow::releaseReconnectBuffer()
{
  delete reconnectBuffer;
  reconnectBuffer = nullptr;
}
#endif

#ifdef WIN32
namespace {
static bool plcDarkTheme();
}
static bool plcHighContrast() {
  HIGHCONTRASTW settings={};
  settings.cbSize=sizeof(settings);
  return SystemParametersInfoW(SPI_GETHIGHCONTRAST,sizeof(settings),&settings,0) &&
         (settings.dwFlags&HCF_HIGHCONTRASTON);
}
static plc::RetryRgb retryWinColor(COLORREF color) {
  return {GetRValue(color),GetGValue(color),GetBValue(color)};
}
#endif
static Fl_Color retryFlColor(plc::RetryRgb color) {
  return fl_rgb_color(color.r,color.g,color.b);
}
struct ReconnectColors {
  plc::RetryRgb background, foreground, muted, track, accent;
  bool highContrast;
};

static ReconnectColors reconnectColors() {
#ifdef WIN32
  if (plcHighContrast())
    return {retryWinColor(GetSysColor(COLOR_WINDOW)),retryWinColor(GetSysColor(COLOR_WINDOWTEXT)),
            retryWinColor(GetSysColor(COLOR_WINDOWTEXT)),retryWinColor(GetSysColor(COLOR_GRAYTEXT)),
            retryWinColor(GetSysColor(COLOR_HIGHLIGHT)),true};
  auto accent=retryWinColor(plc::appearanceAccent());
  if (!plcDarkTheme())
    return {{249,249,249},{26,26,26},{75,75,75},{214,214,214},accent,false};
  return {{32,32,32},{245,245,245},{183,183,183},{65,65,65},accent,false};
#else
  return {{32,32,32},{245,245,245},{183,183,183},{65,65,65},{59,130,246},false};
#endif
}

// Keep FLTK's native keyboard, pointer, callback and focus handling. Only
// replace its legacy dotted focus drawing. The buffer stays private to this UI.
class PlcReconnectButton : public Fl_Button {
public:
  PlcReconnectButton(bool primary) : Fl_Button(0,0,1,1), primary(primary) {}
  ~PlcReconnectButton() override { Fl::remove_timeout(animate,this); }
protected:
  void draw() override {
    const bool focused=Fl::focus()==this && Fl::visible_focus();
    const auto colors=reconnectColors();
    const auto bg=colors.background;
    const auto base=primary ? colors.accent : plc::retryBlend(bg,colors.foreground,1,12);
    const auto fill=colors.highContrast ? (value()||hovered||primary ? colors.accent : bg) :
      plc::retryBlend(base,colors.accent,value()?6:hoverFrame,6);
    const auto border=focused ? colors.foreground :
      (primary || hovered ? colors.accent : plc::retryBlend(bg,colors.foreground,1,4));
    auto pixels=plc::retryButtonFace(w(),h(),bg,fill,border,focused);
    if(!pixels.empty()) fl_draw_image(pixels.data(),x(),y(),w(),h(),3);
    else { fl_color(retryFlColor(fill)); fl_rectf(x(),y(),w(),h()); }
#ifdef WIN32
    if (colors.highContrast)
      labelcolor(retryFlColor(retryWinColor(GetSysColor(value()||hovered||primary ? COLOR_HIGHLIGHTTEXT : COLOR_WINDOWTEXT))));
    else
      labelcolor(retryFlColor(retryWinColor(plc::appearanceAccentText(RGB(fill.r,fill.g,fill.b)))));
#else
    labelcolor(retryFlColor(colors.foreground));
#endif
    draw_label(x(),y(),w(),h());
  }
  int handle(int event) override {
    if(event==FL_ENTER || event==FL_LEAVE) {
      hovered=event==FL_ENTER;
      Fl_Button::handle(event);
      Fl::remove_timeout(animate,this);
      Fl::add_timeout(0.016,animate,this);
      redraw();
      return 1;
    }
    const int handled=Fl_Button::handle(event);
    if(event==FL_FOCUS || event==FL_UNFOCUS) redraw();
    return handled;
  }
private:
  static void animate(void* data) {
    auto* button=static_cast<PlcReconnectButton*>(data);
    const int target=button->hovered?6:0;
    if (button->hoverFrame==target) return;
    button->hoverFrame+=button->hovered?1:-1;
    button->redraw();
    if (button->hoverFrame!=target) Fl::repeat_timeout(0.016,animate,button);
  }
  bool primary, hovered=false;
  int hoverFrame=0;
};

DesktopWindow::DesktopWindow(int w, int h, CConn* cc_,
                             const std::string& targetName)
  : Fl_Window(w, h), cc(cc_), viewportGroup(nullptr),
    connectionStatus(plc::retryText(plcLanguage.getValueStr(),plc::RetryText::Connecting)), plcTargetName(targetName),
    viewport(nullptr), offscreen(nullptr),
    firstUpdate(true),
    delayedFullscreen(false), sentDesktopSize(false),
    pendingRemoteResize(false), lastResize({0, 0}),
    keyboardGrabbed(false), mouseGrabbed(false), regrabOnFocus(false),
    statsLastUpdates(0), statsLastPixels(0), statsLastPosition(0),
    statsGraph(nullptr)
{
  Fl_Group* group;

  // Dummy group to prevent FLTK from moving our widgets around
  group = new Fl_Group(0, 0, w, h);
  viewportGroup = group;
  group->resizable(nullptr);
  resizable(group);

  if (cc)
    viewport = new Viewport(w, h, cc);

  // Position will be adjusted later
  hscroll = new Fl_Scrollbar(0, 0, 0, 0);
  vscroll = new Fl_Scrollbar(0, 0, 0, 0);
  hscroll->type(FL_HORIZONTAL);
  hscroll->callback(handleScroll, this);
  vscroll->callback(handleScroll, this);

  group->end();

  if (plcPersistentWindow) {
    retryButton = new PlcReconnectButton(false);
    retryButton->hide();
    retryButton->callback([](Fl_Widget*, void* data) {
      (void)data;
      toggle_plc_retry();
    }, this);
    retryNowButton = new PlcReconnectButton(true);
    retryNowButton->hide();
    retryNowButton->callback([](Fl_Widget*, void* data) {
      auto* self=static_cast<DesktopWindow*>(data);
      if (self->retryView==1) disconnect(); else plc_retry_now();
    }, this);
    for (auto* button : {retryButton, retryNowButton}) {
      button->box(FL_FLAT_BOX);
      button->color(fl_rgb_color(48,59,64));
      button->selection_color(fl_rgb_color(27,156,133));
      button->labelcolor(FL_WHITE);
      button->labelsize(14);
      button->align(FL_ALIGN_CENTER | FL_ALIGN_INSIDE | FL_ALIGN_WRAP);
    }
  }
  callback(handleClose, this);

  updateCaption();

  OptionsDialog::addCallback(handleOptions, this);

  // Some events need to be caught globally
  if (instances.size() == 0)
    Fl::add_handler(fltkHandle);
  instances.insert(this);

  // Hack. See below...
  fl_add_event_dispatch(fltkDispatch, this);

  // Support for -geometry option. Note that although we do support
  // negative coordinates, we do not support -XOFF-YOFF (ie
  // coordinates relative to the right edge / bottom edge) at this
  // time.
  int geom_x = 0, geom_y = 0;
  if (strcmp(geometry, "") != 0) {
    int matched;
    matched = sscanf((const char*)geometry, "+%d+%d", &geom_x, &geom_y);
    if (matched == 2) {
      force_position(1);
    } else {
      int geom_w, geom_h;
      matched = sscanf((const char*)geometry, "%dx%d+%d+%d", &geom_w, &geom_h, &geom_x, &geom_y);
      switch (matched) {
      case 4:
        force_position(1);
        /* fall through */
      case 2:
        w = geom_w;
        h = geom_h;
        break;
      default:
        geom_x = geom_y = 0;
        vlog.error(_("Invalid geometry specified!"));
      }
    }
  }

  // Many window managers don't properly resize overly large windows,
  // so we'll have to do some sanity checks ourselves here
  int sx, sy, sw, sh;
  if (force_position()) {
    Fl::screen_work_area(sx, sy, sw, sh, geom_x, geom_y);
  } else {
    int mx, my;

    // If we don't explicitly request a position then we don't know which
    // monitor the window manager might place us on. Assume the popular
    // behaviour of following the cursor.

    Fl::get_mouse(mx, my);
    Fl::screen_work_area(sx, sy, sw, sh, mx, my);
  }
  if ((w > sw) || (h > sh)) {
    vlog.info(_("Reducing window size to fit on current monitor"));
    if (w > sw)
      w = sw;
    if (h > sh)
      h = sh;
  }

#ifdef __APPLE__
  // On OS X we can do the maximize thing properly before the
  // window is showned. Other platforms handled further down...
  if (::maximize) {
    int dummy;
    Fl::screen_work_area(dummy, dummy, w, h, geom_x, geom_y);
  }
#endif

  if (force_position()) {
    resize(geom_x, geom_y, w, h);
  } else {
    size(w, h);
  }

  if (fullScreen) {
    // Hack: Window managers seem to be rather crappy at respecting
    // fullscreen hints on initial windows. So on X11 we'll have to
    // wait until after we've been mapped.
#if defined(WIN32) || defined(__APPLE__)
    fullscreen_on();
#else
    delayedFullscreen = true;
#endif
  }

  show();

#ifdef __APPLE__
  // FLTK does its own full screen, so disable the system one
  cocoa_prevent_native_fullscreen(this);
#endif

  // Full screen events are not sent out for a hidden window,
  // so send a fake one here to set up things properly.
  if (fullscreen_active())
    handle(FL_FULLSCREEN);

  // Unfortunately, current FLTK does not allow us to set the
  // maximized property on Windows and X11 before showing the window.
  // See STR #2083 and STR #2178
#ifndef __APPLE__
  if (::maximize
#ifdef WIN32
      && !plcPersistentWindow // applied after restoring the PLC-specific placement
#endif
      ) {
    maximizeWindow();
  }
#endif

  // Adjust layout now that we're visible and know our final size
  repositionWidgets();

  // Throughput graph for debugging
  if (cc && !plcPersistentWindow && vlog.getLevel() >= core::LogWriter::LEVEL_DEBUG) {
    memset(&stats, 0, sizeof(stats));
    Fl::add_timeout(0, handleStatsTimeout, this);
  }

  // Show hint about menu shortcut
  unsigned modifierMask;

  modifierMask = 0;
  for (core::EnumListEntry key : shortcutModifiers)
    modifierMask |= ShortcutHandler::parseModifier(key.getValueStr().c_str());

  if (!plcPersistentWindow && modifierMask)
    addOverlayTip(_("Press %sM to open the context menu"),
                  ShortcutHandler::modifierPrefix(modifierMask));

  // By default we get a slight delay when we warp the pointer, something
  // we don't want or we'll get jerky movement
#ifdef __APPLE__
  CGEventSourceRef event = CGEventSourceCreate(kCGEventSourceStateCombinedSessionState);
  CGEventSourceSetLocalEventsSuppressionInterval(event, 0);
  CFRelease(event);
#endif
}


DesktopWindow::~DesktopWindow()
{
  // Don't leave any dangling grabs as they are not automatically
  // cleaned up on all platforms
  ungrabPointer();
  ungrabKeyboard();

  // Unregister all timeouts in case they get a change tro trigger
  // again later when this object is already gone.
  Fl::remove_timeout(handleResizeTimeout, this);
  Fl::remove_timeout(handleFullscreenTimeout, this);
  Fl::remove_timeout(handleEdgeScroll, this);
  Fl::remove_timeout(handleStatsTimeout, this);
  Fl::remove_timeout(updateOverlay, this);
  Fl::remove_idle(checkFocus, this);

  OptionsDialog::removeCallback(handleOptions);

  while (!overlays.empty()) {
    delete overlays.front().surface;
    overlays.pop_front();
  }
  delete offscreen;
#ifdef WIN32
  Fl::remove_timeout(handlePlcMenu, this);
  releaseReconnectBuffer();
#endif

  delete statsGraph;

  instances.erase(this);

  if (instances.size() == 0)
    Fl::remove_handler(fltkHandle);

  fl_remove_event_dispatch(fltkDispatch, this);

  // FLTK automatically deletes all child widgets, so we shouldn't touch
  // them ourselves here
}


void DesktopWindow::attachConnection(int width, int height, CConn* connection)
{
  assert(!cc && !viewport);
  cc = connection;
  firstUpdate = true;
  pendingRemoteResize = false;
  sentDesktopSize = false;
  Fl_Group* previous = Fl_Group::current();
  viewportGroup->begin();
  viewport = new Viewport(width, height, cc);
  Fl_Group::current(previous);
  setConnectionStatus(plc::connectionText(plcLanguage.getValueStr(),plc::ConnectionText::Frame));
  updateCaption();
  repositionWidgets();
}

void DesktopWindow::detachConnection()
{
  // Stop local callbacks and destroy input state, including emulation timers.
  Fl::remove_timeout(handleResizeTimeout, this);
  Fl::remove_timeout(handleEdgeScroll, this);
  Fl::remove_idle(checkFocus, this);
  ungrabKeyboard();
  regrabOnFocus = false;
  if (viewport) {
    viewport->deactivate();
    viewport->hide();
    viewport->removeSessionMenu();
    delete viewport;
    viewport = nullptr;
  }
  cc = nullptr;
  cursor(FL_CURSOR_DEFAULT);
  setConnectionStatus(plc::retryText(plcLanguage.getValueStr(),plc::RetryText::Lost));
  repositionWidgets();
}

void DesktopWindow::setConnectionStatus(const char* status)
{
  connectionStatus = status;
  redraw();
}

void DesktopWindow::setConnectionStage(int stage)
{
  connectionStage=stage;
  redraw();
}

void DesktopWindow::setLossReason(plc::LossReason reason)
{
  lossReason=reason;
  redraw();
}

void DesktopWindow::setRetryControl(bool available, bool paused)
{
  if (!retryButton) return;
  if (available) retryButton->show();
  else { retryButton->hide(); if (retryNowButton) retryNowButton->hide(); retryView=0; }
  (void)paused;
  repositionWidgets();
  redraw();
}

void DesktopWindow::setRetryDisplay(int state, int attempt, int maximum, int seconds, double fraction, bool automatic)
{
  if (!retryButton || !retryNowButton) return;
  using RT=plc::RetryText;
  const auto lang=plcLanguage.getValueStr();
  // The scheduler still uses the full-precision steady clock. Only the
  // displayed ring is quantized so input events cannot trigger unlimited paints.
  fraction = plc::retryPaintFraction(fraction, plcRetrySeconds);
  bool layout=retryView!=state || retryAutomatic!=automatic;
  bool changed=layout || retryAttempt!=attempt || retryMaximum!=maximum || retrySecondsLeft!=seconds || retryFraction!=fraction;
  retryView=state; retryAttempt=attempt; retryMaximum=maximum; retrySecondsLeft=seconds; retryFraction=fraction; retryAutomatic=automatic;
  connectionStatus=plc::retryText(lang, RT::Connecting); // blocks stale HMI input/rendering
  if (layout) {
    retryButton->copy_label(plc::retryText(lang, state==3 ? RT::Resume : RT::Pause));
    retryNowButton->copy_label(state==1 ? plc::connectionText(lang,plc::ConnectionText::Cancel) :
                              plc::retryText(lang, state==4 && automatic ? RT::Restart : RT::Now));
    if (automatic && state!=4) retryButton->show(); else retryButton->hide();
    if (state>=1) retryNowButton->show(); else retryNowButton->hide();
    repositionWidgets();
  }
  if (changed) redraw();
}

void DesktopWindow::frameReady()
{
  plc_retry_succeeded();
  setRetryControl(false, false);
  connectionStatus.clear();
  lossReason=plc::LossReason::None;
#ifdef WIN32
  releaseReconnectBuffer();
#endif
  redraw();
}

const rfb::PixelFormat &DesktopWindow::getPreferredPF()
{
  return viewport->getPreferredPF();
}


void DesktopWindow::updateCaption()
{
  const size_t maxLen = 100;
  std::string windowName;
  const char *labelFormat;
  size_t maxNameSize;
  std::string name;

  // FIXME: All of this consideres bytes, not characters

  if (keyboardGrabbed)
    labelFormat = _("%s - TigerVNC (keyboard grabbed)");
  else
    labelFormat = _("%s - TigerVNC");

  // Ignore the length of '%s' since it is
  // a format marker which won't take up space
  maxNameSize = maxLen - strlen(labelFormat) + 2;

  if (plcPersistentWindow && !plcProfileName.getValueStr().empty()) {
    copy_label((plcProfileName.getValueStr() + " - Z-Passage").c_str());
    return;
  }
  if (!cc) {
    copy_label(plcTargetName.empty() ? "Z-Passage" :
               (plcTargetName + " - Z-Passage").c_str());
    return;
  }
  name = cc->server.name();
  if (plcPersistentWindow) {
    copy_label((name + " - Z-Passage").c_str());
    return;
  }

  if (name.size() > maxNameSize) {
    if (maxNameSize <= strlen("...")) {
      // Even an ellipsis won't fit
      name.clear();
    }
    else {
      int offset;

      // We need to truncate, add an ellipsis
      offset = maxNameSize - strlen("...");
      name.resize(offset);
      name += "...";
    }
  }

#pragma GCC diagnostic push
#pragma GCC diagnostic ignored "-Wformat-nonliteral"

  windowName = core::format(labelFormat, name.c_str());

#pragma GCC diagnostic pop

  copy_label(windowName.c_str());
}


// Copy the areas of the framebuffer that have been changed (damaged)
// to the displayed window.

void DesktopWindow::updateWindow()
{
  if (firstUpdate) {
    firstUpdate = false;
    remoteResize();
  }

  viewport->updateWindow();
}


void DesktopWindow::resizeFramebuffer(int new_w, int new_h)
{
  bool maximized;

  if ((new_w == viewport->nativeWidth()) && (new_h == viewport->nativeHeight()))
    return;

  maximized = false;

#ifdef WIN32
  WINDOWPLACEMENT wndpl;
  memset(&wndpl, 0, sizeof(WINDOWPLACEMENT));
  wndpl.length = sizeof(WINDOWPLACEMENT);
  GetWindowPlacement(fl_xid(this), &wndpl);
  if (wndpl.showCmd == SW_SHOWMAXIMIZED)
    maximized = true;
#elif defined(__APPLE__)
  if (cocoa_win_is_zoomed(this))
    maximized = true;
#else
  Atom net_wm_state = XInternAtom (fl_display, "_NET_WM_STATE", 0);
  Atom net_wm_state_maximized_vert = XInternAtom (fl_display, "_NET_WM_STATE_MAXIMIZED_VERT", 0);
  Atom net_wm_state_maximized_horz = XInternAtom (fl_display, "_NET_WM_STATE_MAXIMIZED_HORZ", 0);

  Atom type;
  int format;
  unsigned long nitems, remain;
  Atom *atoms;

  XGetWindowProperty(fl_display, fl_xid(this), net_wm_state, 0, 1024, False, XA_ATOM, &type, &format, &nitems, &remain, (unsigned char**)&atoms);

  for (unsigned long n = 0;n < nitems;n++) {
    if ((atoms[n] == net_wm_state_maximized_vert) ||
        (atoms[n] == net_wm_state_maximized_horz)) {
      maximized = true;
      break;
    }
  }

  XFree(atoms);
#endif

  // If we're letting the viewport match the window perfectly, then
  // keep things that way for the new size, otherwise just keep things
  // like they are.
  if (!fullscreen_active() && !maximized
#ifdef WIN32
      && !(plcPersistentWindow && plcFitWindow)
#endif
  ) {
    if ((w() == viewport->w()) && (h() == viewport->h()))
      size(new_w, new_h);
  }

  viewport->resizeFramebuffer(new_w, new_h);

  repositionWidgets();
}


void DesktopWindow::setDesktopSizeDone(unsigned result)
{
  pendingRemoteResize = false;

  if (result != 0)
    return;

  // We might have resized again whilst waiting for the previous
  // request, so check if we are in sync
  remoteResize();
}


void DesktopWindow::setCursor()
{
  viewport->setCursor();
}


void DesktopWindow::setCursorPos(const core::Point& pos)
{
  if (!mouseGrabbed) {
    // Do nothing if we do not have the mouse captured.
    return;
  }
#if defined(WIN32)
  const int px=plcPersistentWindow && plcFitWindow ? plc::sourcePixel(pos.x,viewport->nativeWidth(),viewport->w()) : pos.x;
  const int py=plcPersistentWindow && plcFitWindow ? plc::sourcePixel(pos.y,viewport->nativeHeight(),viewport->h()) : pos.y;
  SetCursorPos(px + x_root() + viewport->x(), py + y_root() + viewport->y());
#elif defined(__APPLE__)
  CGPoint new_pos;
  new_pos.x = pos.x + x_root() + viewport->x();
  new_pos.y = pos.y + y_root() + viewport->y();
  CGWarpMouseCursorPosition(new_pos);
#else // Assume this is Xlib
  Window rootwindow = DefaultRootWindow(fl_display);
  XWarpPointer(fl_display, rootwindow, rootwindow, 0, 0, 0, 0,
               pos.x + x_root() + viewport->x(),
               pos.y + y_root() + viewport->y());
#endif
}


#ifdef WIN32
namespace {
constexpr UINT_PTR plcMenuSubclass = 0x5a56;
enum PlcMenuCommand : unsigned { PlcFit=0x7101, PlcFullscreen, PlcRefresh, PlcInfo, PlcSettings, PlcViewOnly, PlcClose };
static bool isPlcMenuCommand(unsigned command) { return command>=PlcFit && command<=PlcClose; }
// A real child HWND overlays the HMI client area; never resize the remote viewport.
constexpr int plcToolbarId=0x5a57;
constexpr UINT_PTR plcToolbarTimer=1;
constexpr int toolbarCount=8;
struct ToolbarState {
  DesktopWindow* owner;
  plc::ToolbarPolicy policy;
  HWND tips=nullptr;
  std::wstring readonlyTip;
  int width=0, height=0, down=-1, hover=-1;
  bool ready=false, fullscreen=false, fit=false, readonly=false, dark=true;
  explicit ToolbarState(DesktopWindow* window):owner(window) {}
};
static ToolbarState* toolbarState(HWND hwnd) {
  return reinterpret_cast<ToolbarState*>(GetWindowLongPtrW(hwnd,GWLP_USERDATA));
}
static HWND toolbarFor(HWND parent) { return GetDlgItem(parent,plcToolbarId); }
static bool plcDarkTheme() { return plc::darkAppearance(plcWindowTheme.getValueStr()); }
static int toolbarDpi(HWND hwnd) {
  using GetDpi=UINT(WINAPI*)(HWND);
  static auto fn=reinterpret_cast<GetDpi>(GetProcAddress(GetModuleHandleW(L"user32.dll"),"GetDpiForWindow"));
  return fn?int(fn(hwnd)):96;
}
static bool mouseButtonsDown() {
  return (GetAsyncKeyState(VK_LBUTTON)&0x8000)||(GetAsyncKeyState(VK_RBUTTON)&0x8000)||
         (GetAsyncKeyState(VK_MBUTTON)&0x8000)||(GetAsyncKeyState(VK_XBUTTON1)&0x8000)||(GetAsyncKeyState(VK_XBUTTON2)&0x8000);
}
static RECT toolRect(int i,int width,int height) { return RECT{i*width/toolbarCount,0,(i+1)*width/toolbarCount,height}; }
static int toolAt(HWND hwnd, LPARAM lp) {
  RECT r={}; GetClientRect(hwnd,&r);
  POINT pt={GET_X_LPARAM(lp),GET_Y_LPARAM(lp)};
  if (!PtInRect(&r,pt) || r.right<=0) return -1;
  return std::min(toolbarCount-1,int(((pt.x+1)*toolbarCount-1)/r.right));
}
static void updateToolbarTips(HWND hwnd, ToolbarState* t) {
  if (!t->tips) {
    t->tips=CreateWindowExW(WS_EX_TOPMOST,TOOLTIPS_CLASSW,nullptr,WS_POPUP|TTS_ALWAYSTIP|TTS_NOPREFIX,
                             CW_USEDEFAULT,CW_USEDEFAULT,CW_USEDEFAULT,CW_USEDEFAULT,hwnd,nullptr,GetModuleHandleW(nullptr),nullptr);
    if (!t->tips) return;
    const auto& labels=plc::menuText(plcLanguage.getValueStr());
    t->readonlyTip=plc::dialogWide(plc::connectionText(plcLanguage.getValueStr(),plc::ConnectionText::ViewOnly));
    const wchar_t* names[]={labels.fit,labels.fullscreen,labels.refresh,labels.info,labels.hmiSettings,t->readonlyTip.c_str(),labels.pin,labels.close};
    for (int i=0;i<toolbarCount;++i) {
      TOOLINFOW ti={}; ti.cbSize=sizeof(ti); ti.uFlags=TTF_SUBCLASS; ti.hwnd=hwnd; ti.uId=i+1;
      ti.rect=toolRect(i,t->width,t->height); ti.lpszText=const_cast<wchar_t*>(names[i]);
      SendMessageW(t->tips,TTM_ADDTOOLW,0,reinterpret_cast<LPARAM>(&ti));
    }
  } else for (int i=0;i<toolbarCount;++i) {
    TOOLINFOW ti={}; ti.cbSize=sizeof(ti); ti.hwnd=hwnd; ti.uId=i+1; ti.rect=toolRect(i,t->width,t->height);
    SendMessageW(t->tips,TTM_NEWTOOLRECTW,0,reinterpret_cast<LPARAM>(&ti));
  }
}
static void placeToolbar(HWND hwnd, ToolbarState* t) {
  HWND parent=GetParent(hwnd); RECT r={}; GetClientRect(parent,&r);
  const auto geometry=plc::toolbarGeometry(r.right,r.bottom,toolbarDpi(parent));
  const int w=geometry.w,h=geometry.h;
  if (w<=0 || h<=0) { ShowWindow(hwnd,SW_HIDE); return; }
  const bool changed=w!=t->width || h!=t->height;
  t->width=w; t->height=h;
  RECT actual={}; GetWindowRect(hwnd,&actual); POINT pos={actual.left,actual.top}; ScreenToClient(parent,&pos);
  if(changed || pos.x!=geometry.x || pos.y!=0 || bool(IsWindowVisible(hwnd))!=t->policy.visible)
    SetWindowPos(hwnd,HWND_TOP,geometry.x,0,w,h,SWP_NOACTIVATE|(t->policy.visible?SWP_SHOWWINDOW:SWP_HIDEWINDOW));
  if (changed) updateToolbarTips(hwnd,t);
}
static void toolbarTick(HWND hwnd, ToolbarState* t) {
  HWND parent=GetParent(hwnd); RECT client={}; GetClientRect(parent,&client);
  POINT pt={}; GetCursorPos(&pt); HWND hit=WindowFromPoint(pt); ScreenToClient(parent,&pt);
  const bool active=IsWindowVisible(parent)&&!IsIconic(parent)&&GetForegroundWindow()==parent;
  const auto geometry=plc::toolbarGeometry(client.right,client.bottom,toolbarDpi(parent));
  const int w=geometry.w,left=geometry.x;
  const bool own=hit==parent || hit==hwnd || IsChild(parent,hit);
  const bool horizontal=pt.x>=left&&pt.x<left+w;
  const bool hot=own&&horizontal&&pt.y>=0&&pt.y<MulDiv(5,toolbarDpi(parent),96);
  const bool inside=own&&horizontal&&pt.y>=0&&pt.y<t->height;
  bool was=t->policy.visible;
  const bool buttons=mouseButtonsDown()||GetCapture()==hwnd;
  t->policy.tick(GetTickCount64(),active,hot,inside,buttons);
  if (!buttons&&(was!=t->policy.visible || t->policy.visible)) placeToolbar(hwnd,t);
  if (was&&!t->policy.visible) { t->hover=-1; if(t->tips) SendMessageW(t->tips,TTM_POP,0,0); InvalidateRect(parent,nullptr,FALSE); }
  if (t->policy.visible) t->owner->updatePlcMenu();
  if (!was&&t->policy.visible) InvalidateRect(hwnd,nullptr,FALSE);
}
static void paintToolbar(HWND hwnd, ToolbarState* t) {
  PAINTSTRUCT ps={}; HDC dc=BeginPaint(hwnd,&ps); RECT r={}; GetClientRect(hwnd,&r);
  COLORREF bg=t->dark?RGB(33,40,44):RGB(245,247,248), fg=t->dark?RGB(239,244,245):RGB(30,38,42);
  HIGHCONTRASTW hc={}; hc.cbSize=sizeof(hc);
  const bool high=SystemParametersInfoW(SPI_GETHIGHCONTRAST,sizeof(hc),&hc,0)&&(hc.dwFlags&HCF_HIGHCONTRASTON);
  if (high) { bg=GetSysColor(COLOR_WINDOW); fg=GetSysColor(COLOR_WINDOWTEXT); }
  HBRUSH brush=CreateSolidBrush(bg); FillRect(dc,&r,brush); DeleteObject(brush);
  const wchar_t* glyphs[]={L"\ue740",L"\ue744",L"\ue72c",L"\ue946",L"\ue713",L"\ue890",L"\ue840",L"\ue711"};
  HFONT font=CreateFontW(-MulDiv(19,toolbarDpi(hwnd),96),0,0,0,FW_NORMAL,FALSE,FALSE,FALSE,DEFAULT_CHARSET,OUT_DEFAULT_PRECIS,CLIP_DEFAULT_PRECIS,CLEARTYPE_QUALITY,DEFAULT_PITCH,L"Segoe MDL2 Assets");
  HGDIOBJ prev=SelectObject(dc,font); SetBkMode(dc,TRANSPARENT);
  for (int i=0;i<toolbarCount;++i) {
    RECT cell=toolRect(i,r.right,r.bottom);
    bool selected=(i==0&&t->fit)||(i==1&&t->fullscreen)||(i==5&&t->readonly)||(i==6&&t->policy.pinned);
    bool disabled=(i==2||i==3)&&!t->ready;
    bool hovered = i == t->hover && !disabled;
    COLORREF text = fg;
    if (hovered || selected) {
      COLORREF fill;
      if (high) {
        fill = GetSysColor(COLOR_HIGHLIGHT);
        text = GetSysColor(COLOR_HIGHLIGHTTEXT);
      } else if (hovered) {
        fill = plc::appearanceAccent();
        text = plc::appearanceAccentText(fill);
      } else {
        fill = t->dark ? RGB(25,88,80) : RGB(199,232,225);
      }
      HBRUSH b=CreateSolidBrush(fill); FillRect(dc,&cell,b); DeleteObject(b);
    }
    SetTextColor(dc,disabled?GetSysColor(COLOR_GRAYTEXT):text);
    DrawTextW(dc,glyphs[i],-1,&cell,DT_CENTER|DT_VCENTER|DT_SINGLELINE|DT_NOPREFIX);
  }
  SelectObject(dc,prev); DeleteObject(font); EndPaint(hwnd,&ps);
}
static LRESULT CALLBACK plcToolbarProc(HWND hwnd,UINT msg,WPARAM wp,LPARAM lp) {
  if (msg==WM_NCCREATE) {
    auto* cs=reinterpret_cast<CREATESTRUCTW*>(lp);
    auto* t=new ToolbarState(static_cast<DesktopWindow*>(cs->lpCreateParams));
    SetWindowLongPtrW(hwnd,GWLP_USERDATA,reinterpret_cast<LONG_PTR>(t)); return TRUE;
  }
  auto* t=toolbarState(hwnd); if(!t) return DefWindowProcW(hwnd,msg,wp,lp);
  switch(msg) {
  case WM_CREATE: SetTimer(hwnd,plcToolbarTimer,80,nullptr); return 0;
  case WM_TIMER: if(wp==plcToolbarTimer) toolbarTick(hwnd,t); return 0;
  case WM_MOUSEACTIVATE: return MA_NOACTIVATE;
  case WM_SETCURSOR: SetCursor(LoadCursorW(nullptr,MAKEINTRESOURCEW(32512))); return TRUE;
  case WM_ERASEBKGND: return 1;
  case WM_PAINT: paintToolbar(hwnd,t); return 0;
  case WM_MOUSEMOVE: {
    int hit=toolAt(hwnd,lp); if(hit!=t->hover) { t->hover=hit; InvalidateRect(hwnd,nullptr,FALSE); }
    TRACKMOUSEEVENT tm={sizeof(tm),TME_LEAVE,hwnd,0}; TrackMouseEvent(&tm); return 0;
  }
  case WM_MOUSELEAVE: t->hover=-1; InvalidateRect(hwnd,nullptr,FALSE); return 0;
  case WM_LBUTTONDOWN: t->down=toolAt(hwnd,lp); SetCapture(hwnd); return 0;
  case WM_LBUTTONUP: {
    int hit=toolAt(hwnd,lp), down=t->down; t->down=-1;
    if(GetCapture()==hwnd) ReleaseCapture();
    if(hit>=0&&hit==down) {
      t->policy.interact(GetTickCount64());
      if(hit==6) { t->policy.pinned=!t->policy.pinned; InvalidateRect(hwnd,nullptr,FALSE); }
      else if((hit!=2&&hit!=3)||t->ready) {
        const unsigned commands[]={PlcFit,PlcFullscreen,PlcRefresh,PlcInfo,PlcSettings,PlcViewOnly,0,PlcClose};
        t->owner->ungrabKeyboard(); t->owner->queuePlcMenu(commands[hit]);
      }
    } return 0;
  }
  case WM_CAPTURECHANGED: t->down=-1; return 0;
  // Consume all local pointer events, including wheel and double-click. No forwarding to RFB.
  case WM_LBUTTONDBLCLK: case WM_RBUTTONDOWN: case WM_RBUTTONUP: case WM_RBUTTONDBLCLK:
  case WM_MBUTTONDOWN: case WM_MBUTTONUP: case WM_MBUTTONDBLCLK:
  case WM_XBUTTONDOWN: case WM_XBUTTONUP: case WM_XBUTTONDBLCLK: case WM_MOUSEWHEEL: case WM_MOUSEHWHEEL: return 0;
  case WM_NCDESTROY:
    KillTimer(hwnd,plcToolbarTimer); if(t->tips&&IsWindow(t->tips)) DestroyWindow(t->tips);
    SetWindowLongPtrW(hwnd,GWLP_USERDATA,0); delete t; break;
  }
  return DefWindowProcW(hwnd,msg,wp,lp);
}
static HWND ensureToolbar(HWND parent,DesktopWindow* owner) {
  SetWindowLongPtrW(parent,GWL_STYLE,GetWindowLongPtrW(parent,GWL_STYLE)|WS_CLIPCHILDREN);
  if(HWND existing=toolbarFor(parent)) return existing;
  const wchar_t* name=L"ZeleTech.PlcFloatingToolbar.v1";
  WNDCLASSW wc={}; wc.lpfnWndProc=plcToolbarProc; wc.hInstance=GetModuleHandleW(nullptr); wc.lpszClassName=name;
  wc.hCursor=LoadCursorW(nullptr,MAKEINTRESOURCEW(32512));
  if(!RegisterClassW(&wc)&&GetLastError()!=ERROR_CLASS_ALREADY_EXISTS) return nullptr;
  // Parent paint excludes the child area; the overlay never changes client geometry.
  return CreateWindowExW(WS_EX_NOACTIVATE,name,nullptr,WS_CHILD,0,0,0,0,parent,
                         reinterpret_cast<HMENU>(static_cast<INT_PTR>(plcToolbarId)),wc.hInstance,owner);
}
LRESULT CALLBACK plcWindowSubclass(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp,UINT_PTR id,DWORD_PTR data) {
  auto* window=reinterpret_cast<DesktopWindow*>(data);
  // An installer or Windows session shutdown must end the session, not reconnect.
  static const UINT maintenanceClose=RegisterWindowMessageW(L"ZeleTech.ZPassage.MaintenanceClose.v1");
  if(msg==WM_QUERYENDSESSION) return TRUE;
  if((maintenanceClose && msg==maintenanceClose) || (msg==WM_ENDSESSION && wp)) {
    disconnect(); return 0;
  }
  if(msg==WM_KEYDOWN&&wp==VK_F8) { if(!(lp&(1L<<30))) window->showPlcMenu(); return 0; }
  if(msg==WM_KEYUP&&wp==VK_F8) return 0;
  // Windows may route wheel events to the focused parent rather than the child under the pointer.
  if(msg==WM_MOUSEWHEEL||msg==WM_MOUSEHWHEEL) {
    HWND bar=toolbarFor(hwnd); POINT pt={GET_X_LPARAM(lp),GET_Y_LPARAM(lp)}; RECT bounds={};
    if(bar&&IsWindowVisible(bar)&&GetWindowRect(bar,&bounds)&&PtInRect(&bounds,pt)) return 0;
  }
  if(msg==WM_COMMAND&&lp==0&&HIWORD(wp)==0&&isPlcMenuCommand(LOWORD(wp))) { window->queuePlcMenu(LOWORD(wp)); return 0; }
  if(msg==WM_NCDESTROY) RemoveWindowSubclass(hwnd,plcWindowSubclass,id);
  return DefSubclassProc(hwnd,msg,wp,lp);
}
void applyPlcCaption(HWND hwnd, DesktopWindow* window) {
  if(!hwnd) return;
  BOOL dark=plcDarkTheme(); DwmSetWindowAttribute(hwnd,20,&dark,sizeof(dark));
  if(SetWindowSubclass(hwnd,plcWindowSubclass,plcMenuSubclass,reinterpret_cast<DWORD_PTR>(window))) ensureToolbar(hwnd,window);
}
}
void DesktopWindow::updatePlcMenu() {
  if(!shown()) return;
  HWND bar=toolbarFor(fl_xid(this)); if(!bar) return;
  auto* t=toolbarState(bar); if(!t) return;
  bool ready=cc&&cc->readyForInput(), full=fullscreen_active(), fit=bool(plcFitWindow), dark=plcDarkTheme();
  bool changed=t->ready!=ready||t->fullscreen!=full||t->fit!=fit||t->dark!=dark||t->readonly!=bool(viewOnly);
  t->ready=ready; t->fullscreen=full; t->fit=fit; t->dark=dark; t->readonly=bool(viewOnly);
  if(changed&&t->policy.visible) InvalidateRect(bar,nullptr,FALSE);
}
void DesktopWindow::prepareViewOnly() {
  if (viewport) viewport->prepareViewOnly();
  ungrabKeyboard();
}
void DesktopWindow::applyLiveOptions() {
  if (viewport) {
    viewport->applyLiveOptions();
    if (!plcFitWindow) viewport->resize(0,0,viewport->nativeWidth(),viewport->nativeHeight());
  }
  if (cc && cc->readyForInput()) cc->applyLiveOptions();
  repositionWidgets(); redraw(); updatePlcMenu();
}
static bool persistViewOnly(bool value) {
  const auto id=plcProfileId.getValueStr();
  if (id.size()!=32 || id.find_first_not_of("0123456789abcdef")!=std::string::npos) return false;
  wchar_t path[32768]; DWORD n=GetModuleFileNameW(nullptr,path,32768);
  if (!n || n>=32768) return false;
  std::wstring exe(path,n);
  auto slash=exe.find_last_of(L"\\/"); if(slash==std::wstring::npos) return false;
  exe.resize(slash); slash=exe.find_last_of(L"\\/"); if(slash==std::wstring::npos) return false;
  exe=exe.substr(0,slash+1)+L"Z-Passage.exe";
  std::wstring args=L"\""+exe+L"\" --set-view-only "+std::wstring(id.begin(),id.end())+(value?L" 1":L" 0");
  STARTUPINFOW si={}; si.cb=sizeof(si); PROCESS_INFORMATION pi={};
  if(!CreateProcessW(exe.c_str(),&args[0],nullptr,nullptr,FALSE,CREATE_NO_WINDOW,nullptr,nullptr,&si,&pi)) return false;
  CloseHandle(pi.hThread); DWORD code=1;
  bool ok=WaitForSingleObject(pi.hProcess,5000)==WAIT_OBJECT_0 && GetExitCodeProcess(pi.hProcess,&code) && code==0;
  CloseHandle(pi.hProcess); return ok;
}
void DesktopWindow::showPlcMenu() {
  if(!shown()) return;
  HWND bar=ensureToolbar(fl_xid(this),this); if(!bar) return;
  auto* t=toolbarState(bar); if(!t) return;
  if(mouseButtonsDown()) return; // Do not intercept an ongoing remote drag.
  ungrabKeyboard(); t->policy.toggle(GetTickCount64());
  placeToolbar(bar,t); updatePlcMenu();
  if(!t->policy.visible) InvalidateRect(fl_xid(this),nullptr,FALSE);
}
void DesktopWindow::queuePlcMenu(unsigned action) {
  if (!isPlcMenuCommand(action)) return;
  plcMenuAction=action;
  Fl::remove_timeout(handlePlcMenu,this);
  Fl::add_timeout(0,handlePlcMenu,this);
}
void DesktopWindow::handlePlcMenu(void* data) {
  auto* self=static_cast<DesktopWindow*>(data);
  const auto action=self->plcMenuAction;
  self->plcMenuAction=0;
  const auto& text=plc::menuText(plcLanguage.getValueStr());
  switch (action) {
  case PlcFit:
    plcFitWindow.setParam(!bool(plcFitWindow));
    if (self->viewport && !plcFitWindow)
      self->viewport->resize(0,0,self->viewport->nativeWidth(),self->viewport->nativeHeight());
    self->repositionWidgets(); self->redraw(); break;
  case PlcFullscreen:
    if (self->fullscreen_active()) self->fullscreen_off(); else self->fullscreen_on(); break;
  case PlcRefresh:
    if (self->cc && self->cc->readyForInput()) {
      try { self->cc->refreshFramebuffer(); }
      catch (const std::exception& e) { vlog.error("%s",e.what()); abort_connection("%s",e.what()); }
    }
    break;
  case PlcInfo:
    if (self->cc && self->cc->readyForInput()) {
      const auto lang=plcLanguage.getValueStr();
      using CT=plc::ConnectionText;
      auto label=[&](CT key){ return plc::connectionText(lang,key); };
      std::string info=plcProfileName.getValueStr()+"\n\n"+self->cc->connectionInfo();
      info += "\n" + std::string(plcFitWindow ? label(CT::Fit) : "1:1 (100%)") + "\n";
      info += std::string(label(autoSelect ? CT::Auto : CT::Manual)) + "\n";
      info += std::string(label(viewOnly ? CT::ViewOnly : CT::Control)) + "\n";
      info += std::string(label(CT::Updates)) + ": " + std::to_string(self->cc->getUpdateCount()) + "\n";
      info += std::string(label(CT::Retry)) + ": ";
      if (plcAutoReconnect) {
        info += std::to_string(int(plcRetrySeconds)) + " s / " +
          (int(plcRetryLimit) ? std::to_string(int(plcRetryLimit)) : "∞");
      } else info += plc::retryText(lang,plc::RetryText::Disabled);
      const int n=MultiByteToWideChar(CP_UTF8,0,info.c_str(),-1,nullptr,0);
      if (n>0) {
        std::wstring wide(n,L'\0');
        MultiByteToWideChar(CP_UTF8,0,info.c_str(),-1,&wide[0],n);
        MessageBoxW(fl_xid(self),wide.c_str(),text.info,MB_OK|MB_ICONINFORMATION);
      }
    }
    break;
  case PlcSettings: {
    // Launch the editor for this exact saved profile, never the main manager or a new HMI.
    wchar_t path[32768];
    DWORD n=GetModuleFileNameW(nullptr,path,32768);
    std::wstring exe;
    if (n>0 && n<32768) {
      exe.assign(path,n);
      const auto last=exe.find_last_of(L"\\/");
      if (last!=std::wstring::npos) {
        exe.resize(last);
        const auto parent=exe.find_last_of(L"\\/");
        if (parent!=std::wstring::npos) exe=exe.substr(0,parent+1)+L"Z-Passage.exe";
        else exe.clear();
      } else exe.clear();
    }
    const auto id=plcProfileId.getValueStr();
    if (exe.empty() || id.size()!=32 || id.find_first_not_of("0123456789abcdef")!=std::string::npos) {
      MessageBoxW(fl_xid(self),text.error,L"Z-Passage",MB_OK|MB_ICONERROR);
      break;
    }
    const std::wstring args=L"--hmi-settings "+std::wstring(id.begin(),id.end());
    SHELLEXECUTEINFOW launch={};
    launch.cbSize=sizeof(launch);
    launch.fMask=SEE_MASK_NOCLOSEPROCESS;
    launch.hwnd=fl_xid(self);
    launch.lpVerb=L"open";
    launch.lpFile=exe.c_str();
    launch.lpParameters=args.c_str();
    launch.nShow=SW_SHOWNORMAL;
    if (!ShellExecuteExW(&launch))
      MessageBoxW(fl_xid(self),text.error,L"Z-Passage",MB_OK|MB_ICONERROR);
    else if (launch.hProcess) {
      // Transfer foreground permission to the requested editor, not to an unrelated manager.
      const DWORD pid=GetProcessId(launch.hProcess);
      if (pid) AllowSetForegroundWindow(pid);
      CloseHandle(launch.hProcess);
    }
    break;
  }
  case PlcViewOnly: {
    const bool next=!bool(viewOnly);
    if (next) { self->prepareViewOnly(); viewOnly.setParam(true); }
    if (persistViewOnly(next)) { viewOnly.setParam(next); self->applyLiveOptions(); }
    else plc::nativeMessage(fl_xid(self),"Z-Passage",plc::connectionText(plcLanguage.getValueStr(),plc::ConnectionText::SaveFailed),MB_OK|MB_ICONWARNING);
    break;
  }
  case PlcClose: disconnect(); return;
  default: return;
  }
  self->updatePlcMenu();
}

#endif

void DesktopWindow::show()
{
  Fl_Window::show();
#ifdef WIN32
  if (plcPersistentWindow) applyPlcCaption(fl_xid(this),this);
#endif

#if !defined(WIN32) && !defined(__APPLE__)
  XEvent e;

  // Request ability to grab keyboard under Xwayland
  e.xany.type = ClientMessage;
  e.xany.window = fl_xid(this);
  e.xclient.message_type = XInternAtom (fl_display, "_XWAYLAND_MAY_GRAB_KEYBOARD", 0);
  e.xclient.format = 32;
  e.xclient.data.l[0] = 1;
  e.xclient.data.l[1] = 0;
  e.xclient.data.l[2] = 0;
  e.xclient.data.l[3] = 0;
  e.xclient.data.l[4] = 0;
  XSendEvent(fl_display, RootWindow(fl_display, fl_screen), 0, SubstructureNotifyMask | SubstructureRedirectMask, &e);
#endif
}


void DesktopWindow::drawDisconnected()
{
  const auto colors=reconnectColors();
  fl_color(retryFlColor(colors.background));
  fl_rectf(0, 0, w(), h());
  const auto foreground=retryFlColor(colors.foreground);
  fl_color(foreground);
  fl_font(FL_HELVETICA, 16);
  if (retryView) {
    using RT=plc::RetryText;
    const auto lang=plcLanguage.getValueStr();
    auto text=[&](RT key) { return plc::retryText(lang,key); };
    const int cy=h()/2, scale=std::max(1,std::min(100,(h()-80)/3));
    const int diameter=std::max(12,std::min(scale,std::max(12,w()/4)));
    const bool waiting=retryView==2 || retryView==3;
    const bool hasReason=retryView>=2 && lossReason!=plc::LossReason::None;
    const int titleY=std::max(2,cy-(waiting ? diameter+78+(hasReason && h()>=320 ? 28 : 0) : 112));
    const int countY=std::max(22,titleY+44);
    auto line=[&](const std::string& s,int y,int height,int size,Fl_Color color,bool bold=false) {
      fl_color(color); fl_font(bold ? FL_HELVETICA_BOLD : FL_HELVETICA,size);
      fl_draw(s.c_str(),8,y,std::max(1,w()-16),height,FL_ALIGN_CENTER|FL_ALIGN_WRAP);
    };
    const auto muted=retryFlColor(colors.muted);
    if (titleY>=40 && retryView>=2) {
      const int x=w()/2, y=titleY-22;
      fl_line_style(FL_SOLID,2);
      if (retryView==4) {
        fl_color(fl_rgb_color(217,173,102)); fl_arc(x-14,y-14,28,28,0,360);
        fl_line(x,y-7,x,y+2); fl_pie(x-1,y+6,3,3,0,360);
      } else {
        fl_color(muted);
        fl_arc(x-17,y-9,34,34,45,135); fl_arc(x-11,y-3,22,22,45,135);
        fl_pie(x-2,y+9,4,4,0,360); fl_line(x-15,y-13,x+14,y+13);
      }
      fl_line_style(0);
    }
    line(text(retryView==4 ? RT::Stopped : retryView==3 ? RT::Paused : retryView==2 ? RT::Lost : RT::Connecting),titleY,44,w()<400?18:26,foreground,true);
    if (retryView==1) {
      std::string target=plcProfileName.getValueStr();
      if(!target.empty()) target += "  ·  ";
      target += plcTargetName;
      line(target,countY,28,14,muted);
      line(plc::connectionText(lang,plc::stageText(connectionStage)),cy-32,32,15,foreground);
      const int width=std::min(240,std::max(12,w()-32)), gap=4;
      const int seg=std::max(1,(width-2*gap)/3), start=(w()-(3*seg+2*gap))/2;
      for(int n=1;n<=3;++n) {
        fl_color(retryFlColor(n<=connectionStage ? colors.accent : colors.track));
        fl_rectf(start+(n-1)*(seg+gap),cy+8,seg,6);
      }
    } else if (retryAttempt>0 || retryView==4) {
      std::string counter=text(retryView==4 ? RT::Used : RT::Attempt);
      counter += " " + std::to_string(retryAttempt) + " / " + (retryMaximum ? std::to_string(retryMaximum) : "∞");
      line(counter,countY,28,15,muted);
    }
    if (hasReason && h()>=320)
      line(plc::lossText(lang,lossReason),countY+26,32,13,muted);
    if (waiting) {
      const int x=(w()-diameter)/2, y=cy-diameter/2-4;
      // Subpixel coverage keeps the 10% ring width and removes GDI pie jaggies.
      const int ringWidth=std::max(2,diameter/10);
      auto pixels=plc::retryRing(diameter,ringWidth,retryFraction,
                                 colors.background,colors.track,colors.accent);
      if(!pixels.empty()) fl_draw_image(pixels.data(),x,y,diameter,diameter,3);
      line(std::to_string(retrySecondsLeft),y+diameter/4,diameter/2,std::max(12,diameter/3),foreground,true);
      line(text(RT::Seconds),y+diameter*2/3,diameter/4,13,muted);
      line(text(RT::Next),cy+diameter/2+4,30,14,muted);
    } else if (retryView==4) {
      line(text(retryAutomatic ? RT::Unavailable : RT::Disabled),hasReason && h()>=320 ? cy-6 : cy-20,36,15,muted);
    }
    if (retryButton->visible()) draw_child(*retryButton);
    if (retryNowButton->visible()) draw_child(*retryNowButton);
    return;
  }
  const bool hasButton = retryButton && retryButton->visible();
  fl_draw(connectionStatus.c_str(), 12, 12, std::max(1, w()-24),
          std::max(1, hasButton ? retryButton->y()-24 : h()-24),
          FL_ALIGN_CENTER | FL_ALIGN_WRAP);
  if (hasButton) draw_child(*retryButton);
  return;
}

void DesktopWindow::draw()
{
  bool redraw;
  int X, Y, W, H;

  // No stale machine image or remote controls while disconnected/initialising.
  if (!viewport || (plcPersistentWindow && !connectionStatus.empty())) {
#ifdef WIN32
    if (plcPersistentWindow && w() > 0 && h() > 0) {
      if (!reconnectBuffer || reconnectBuffer->width != w() || reconnectBuffer->height != h()) {
        releaseReconnectBuffer();
        reconnectBuffer = new ReconnectBuffer(w(), h());
      }
      if (reconnectBuffer->bitmap) {
        // FLTK 1.3 macros must be paired in the same local scope.
        // All background, labels, ring and buttons are painted off-screen.
        {
          fl_begin_offscreen(reconnectBuffer->bitmap);
          drawDisconnected();
          fl_end_offscreen();
        }
        // One visible copy; never show a partially cleared frame.
        fl_copy_offscreen(0, 0, w(), h(), reconnectBuffer->bitmap, 0, 0);
        return;
      }
      // Allocation failure: preserve a usable reconnect UI and retry later.
      releaseReconnectBuffer();
    }
#endif
    drawDisconnected();
    return;
  }

  // X11 needs an off screen buffer for compositing to avoid flicker,
  // and alpha blending doesn't work for windows on Win32
#if !defined(__APPLE__)

  // Adjust offscreen surface dimensions
  if ((offscreen == nullptr) ||
      (offscreen->width() != w()) || (offscreen->height() != h())) {
    delete offscreen;
    offscreen = new Surface(w(), h());
  }

#endif

  // Active area inside scrollbars
  W = w() - (vscroll->visible() ? vscroll->w() : 0);
  H = h() - (hscroll->visible() ? hscroll->h() : 0);

  // Full redraw?
  redraw = (damage() & ~FL_DAMAGE_CHILD);

  // Simplify the clip region to a simple rectangle in order to
  // properly draw all the layers even if they only partially overlap
  if (redraw)
    X = Y = 0;
  else
    fl_clip_box(0, 0, W, H, X, Y, W, H);
  fl_push_no_clip();
  fl_push_clip(X, Y, W, H);

  // Redraw background only on full redraws
  if (redraw) {
    if (offscreen)
      offscreen->clear(40, 40, 40);
    else
      fl_rectf(0, 0, W, H, 40, 40, 40);
  }

  if (offscreen) {
    viewport->draw(offscreen);
    viewport->clear_damage();
  } else {
    if (redraw)
      draw_child(*viewport);
    else
      update_child(*viewport);
  }

  // Debug graph (if active)
  if (statsGraph) {
    int ox, oy, ow, oh;

    ox = X = w() - statsGraph->width() - 30;
    oy = Y = h() - statsGraph->height() - 30;
    ow = statsGraph->width();
    oh = statsGraph->height();

    fl_clip_box(ox, oy, ow, oh, ox, oy, ow, oh);

    if ((ow != 0) && (oh != 0)) {
      if (offscreen)
        statsGraph->blend(offscreen, ox - X, oy - Y, ox, oy, ow, oh, 204);
      else
        statsGraph->blend(ox - X, oy - Y, ox, oy, ow, oh, 204);
    }
  }

  // Overlay (if active)
  if (!overlays.empty()) {
    int ox, oy, ow, oh;
    int sx, sy, sw, sh;
    struct Overlay overlay;

    overlay = overlays.front();

    // Make sure it's properly seen by adjusting it relative to the
    // primary screen rather than the entire window
    if (fullscreen_active()) {
      assert(Fl::screen_count() >= 1);

      core::Rect windowRect, screenRect;
      windowRect.setXYWH(x(), y(), w(), h());

      bool foundEnclosedScreen = false;
      for (int idx = 0; idx < Fl::screen_count(); idx++) {
        Fl::screen_xywh(sx, sy, sw, sh, idx);

        // The screen with the smallest index that are enclosed by
        // the viewport will be used for showing the overlay.
        screenRect.setXYWH(sx, sy, sw, sh);
        if (screenRect.enclosed_by(windowRect)) {
          foundEnclosedScreen = true;
          break;
        }
      }

      // If no monitor inside the viewport was found,
      // use the one primary instead.
      if (!foundEnclosedScreen)
        Fl::screen_xywh(sx, sy, sw, sh, 0);

      // Adjust the coordinates so they are relative to the viewport.
      sx -= x();
      sy -= y();

    } else {
      sx = 0;
      sy = 0;
      sw = w();
    }

    ox = X = sx + (sw - overlay.surface->width()) / 2;
    oy = Y = sy + 50;
    ow = overlay.surface->width();
    oh = overlay.surface->height();

    fl_clip_box(ox, oy, ow, oh, ox, oy, ow, oh);

    if ((ow != 0) && (oh != 0)) {
      if (offscreen)
        overlay.surface->blend(offscreen, ox - X, oy - Y,
                               ox, oy, ow, oh, overlay.alpha);
      else
        overlay.surface->blend(ox - X, oy - Y,
                               ox, oy, ow, oh, overlay.alpha);
    }
  }

  // Flush offscreen surface to screen
  if (offscreen) {
    fl_clip_box(0, 0, w(), h(), X, Y, W, H);
    offscreen->draw(X, Y, X, Y, W, H);
  }

  fl_pop_clip();
  fl_pop_clip();

  // Finally the scrollbars

  if (redraw) {
    draw_child(*hscroll);
    draw_child(*vscroll);
  } else {
    update_child(*hscroll);
    update_child(*vscroll);
  }
}


void DesktopWindow::setLEDState(unsigned int state)
{
  viewport->setLEDState(state);
}


void DesktopWindow::handleClipboardRequest()
{
  viewport->handleClipboardRequest();
}

void DesktopWindow::handleClipboardAnnounce(bool available)
{
  viewport->handleClipboardAnnounce(available);
}

void DesktopWindow::handleClipboardData(const char* data)
{
  viewport->handleClipboardData(data);
}


void DesktopWindow::resize(int x, int y, int w, int h)
{
  bool resizing;

#if ! (defined(WIN32) || defined(__APPLE__))
  // X11 window managers will treat a resize to cover the entire
  // monitor as a request to go full screen. Make sure we avoid this.
  if (!fullscreen_active()) {
    bool resize_req;

    // If there is no X11 window, then this must be a resize request,
    // not a notification from the X server.
    if (!shown())
      resize_req = true;
    else {
      // Otherwise we need to get the real window coordinates to tell
      // the difference
      XWindowAttributes actual;
      Window cr;
      int wx, wy;

      XGetWindowAttributes(fl_display, fl_xid(this), &actual);
      XTranslateCoordinates(fl_display, fl_xid(this), actual.root,
                            0, 0, &wx, &wy, &cr);

      // Actual resize request?
      if ((wx != x) || (wy != y) ||
          (actual.width != w) || (actual.height != h))
        resize_req = true;
      else
        resize_req = false;
    }

    if (resize_req) {
      for (int idx = 0;idx < Fl::screen_count();idx++) {
        int sx, sy, sw, sh;

        Fl::screen_xywh(sx, sy, sw, sh, idx);

        // We can't trust x and y if the window isn't mapped as the
        // window manager might adjust those numbers
        if (shown() && ((sx != x) || (sy != y)))
            continue;

        if ((sw != w) || (sh != h))
            continue;

        vlog.info(_("Adjusting window size to avoid accidental full-screen request"));
        // Assume a panel of some form and adjust the height
        h -= 40;
      }
    }
  }
#endif

  if ((this->w() != w) || (this->h() != h))
    resizing = true;
  else
    resizing = false;

  Fl_Window::resize(x, y, w, h);

  if (resizing) {
    remoteResize();

    repositionWidgets();
  }
}

void DesktopWindow::addOverlayTip(const char* text, ...)
{
  va_list ap;
  char textbuf[1024];

  std::map<std::string, time_t>::iterator iter;

  va_start(ap, text);
  vsnprintf(textbuf, sizeof(textbuf), text, ap);
  textbuf[sizeof(textbuf)-1] = '\0';
  va_end(ap);

  // Purge all old entries
  for (iter = overlayTimes.begin(); iter != overlayTimes.end(); ) {
    if ((time(nullptr) - iter->second) >= OVERLAY_REPEAT_TIMEOUT)
      overlayTimes.erase(iter++);
    else
      iter++;
  }

  // Recently shown?
  if (overlayTimes.count(textbuf) > 0)
    return;

  overlayTimes[textbuf] = time(nullptr);

  addOverlay(textbuf);
}

void DesktopWindow::addOverlayError(const char* text, ...)
{
  va_list ap;
  char textbuf[1024];

  va_start(ap, text);
  vsnprintf(textbuf, sizeof(textbuf), text, ap);
  textbuf[sizeof(textbuf)-1] = '\0';
  va_end(ap);

  addOverlay(textbuf);
}

void DesktopWindow::addOverlay(const char *text)
{
  const Fl_Fontsize fontsize = 16;
  const int margin = 10;

  Fl_Image_Surface *surface;

  Fl_RGB_Image* imageText;
  Fl_RGB_Image* image;

  unsigned char* buffer;

  int x, y;
  int w, h;

  unsigned char* a;
  const unsigned char* b;

  struct Overlay overlay;

#if !defined(WIN32) && !defined(__APPLE__)
  // FLTK < 1.3.5 crashes if fl_gc is unset
  if (!fl_gc)
    fl_gc = XDefaultGC(fl_display, 0);
#endif

  fl_font(FL_HELVETICA, fontsize);
  w = 0;
  fl_measure(text, w, h);

  // Margins
  w += margin * 2 * 2;
  h += margin * 2;

  surface = new Fl_Image_Surface(w, h);
  surface->set_current();

  fl_rectf(0, 0, w, h, 0, 0, 0);

  fl_font(FL_HELVETICA, fontsize);
  fl_color(FL_WHITE);
  fl_draw(text, 0, 0, w, h, FL_ALIGN_CENTER);

  imageText = surface->image();
  delete surface;

  Fl_Display_Device::display_device()->set_current();

  buffer = new unsigned char[w * h * 4];
  image = new Fl_RGB_Image(buffer, w, h, 4);

  a = buffer;
  for (x = 0;x < image->w() * image->h();x++) {
    a[0] = a[1] = a[2] = 0x40;
    a[3] = 0xcc;
    a += 4;
  }

  a = buffer;
  b = (const unsigned char*)imageText->data()[0];
  for (y = 0;y < h;y++) {
    for (x = 0;x < w;x++) {
      unsigned char alpha;
      alpha = *b;
      a[0] = (unsigned)a[0] * (255 - alpha) / 255 + alpha;
      a[1] = (unsigned)a[1] * (255 - alpha) / 255 + alpha;
      a[2] = (unsigned)a[2] * (255 - alpha) / 255 + alpha;
      a[3] = 255 - (255 - a[3]) * (255 - alpha) / 255;
      a += 4;
      b += imageText->d();
    }
    if (imageText->ld() != 0)
      b += imageText->ld() - w * imageText->d();
  }

  delete imageText;

  overlay.surface = new Surface(image);
  overlay.alpha = 0;
  memset(&overlay.start, 0, sizeof(overlay.start));
  overlays.push_back(overlay);

  delete image;
  delete [] buffer;

  if (overlays.size() == 1)
    Fl::add_timeout(0.5, updateOverlay, this);
}

void DesktopWindow::updateOverlay(void *data)
{
  DesktopWindow *self;
  struct Overlay* overlay;
  unsigned elapsed;

  self = (DesktopWindow*)data;

  if (self->overlays.empty())
    return;

  overlay = &self->overlays.front();

  if (overlay->start.tv_sec == 0)
    gettimeofday(&overlay->start, nullptr);

  elapsed = core::msSince(&overlay->start);

  if (elapsed < 500) {
    overlay->alpha = (unsigned)255 * elapsed / 500;
    Fl::add_timeout(1.0/60, updateOverlay, self);
  } else if (elapsed < 3500) {
    overlay->alpha = 255;
    Fl::add_timeout(3.0, updateOverlay, self);
  } else if (elapsed < 4000) {
    overlay->alpha = (unsigned)255 * (4000 - elapsed) / 500;
    Fl::add_timeout(1.0/60, updateOverlay, self);
  } else {
    delete overlay->surface;
    self->overlays.pop_front();
    if (!self->overlays.empty())
      Fl::add_timeout(0.5, updateOverlay, self);
  }

  // FIXME: Only damage relevant area
  self->damage(FL_DAMAGE_USER1);
}


int DesktopWindow::handle(int event)
{
  if (plcPersistentWindow && (event == FL_KEYDOWN || event == FL_SHORTCUT) &&
      Fl::event_key() == FL_F + 8) {
#ifdef WIN32
    showPlcMenu();
#else
    OptionsDialog::showDialog();
#endif
    return 1;
  }
  if (plcPersistentWindow && (event == FL_KEYDOWN || event == FL_SHORTCUT) &&
      Fl::event_key() == FL_F + 11) {
    if (fullscreen_active())
      fullscreen_off();
    else
      fullscreen_on();
    return 1;
  }
  switch (event) {
  case FL_FULLSCREEN:
    fullScreen.setParam(fullscreen_active());

    // Update scroll bars
    repositionWidgets();

    // Show how to get out of full screen
    if (fullscreen_active() && !plcPersistentWindow) {
      unsigned modifierMask;

      modifierMask = 0;
      for (core::EnumListEntry key : shortcutModifiers)
        modifierMask |= ShortcutHandler::parseModifier(key.getValueStr().c_str());

      if (modifierMask)
        addOverlayTip(_("Press %sEnter to leave full-screen mode"),
                      ShortcutHandler::modifierPrefix(modifierMask));
    }

#ifdef __APPLE__
    // Complain to the user if we won't have permission to grab keyboard
    if (fullscreenSystemKeys && fullscreen_active()) {
      // FIXME: There is some race during initial full screen where we
      //        fail to give focus to the popup, but we can work around
      //        it using a timer
      Fl::add_timeout(0, [](void*) { cocoa_is_trusted(true); }, nullptr);
    }
#endif

    // Automatically toggle keyboard grab?
    if (fullscreenSystemKeys) {
      if (fullscreen_active())
        grabKeyboard();
      else
        ungrabKeyboard();
    }

    // The window manager respected our full screen request, so stop
    // waiting and delaying the session resize
    if (delayedFullscreen && fullscreen_active()) {
      Fl::remove_timeout(handleFullscreenTimeout, this);
      delayedFullscreen = false;
      remoteResize();
    }

    break;

  case FL_ENTER:
      if (keyboardGrabbed)
          grabPointer();
      /* fall through */
  case FL_LEAVE:
  case FL_DRAG:
  case FL_MOVE:
    if (mouseGrabbed) {
      // We don't get FL_LEAVE with a grabbed pointer, so check manually
      if ((Fl::event_x() < 0) || (Fl::event_x() >= w()) ||
          (Fl::event_y() < 0) || (Fl::event_y() >= h())) {
        ungrabPointer();
      }
#if !defined(WIN32) && !defined(__APPLE__)
      Window root, child;
      int x, y, wx, wy;
      unsigned int mask;

      // We also don't get sensible coordinates on zaphod setups
      if (XQueryPointer(fl_display, fl_xid(this), &root, &child,
                        &x, &y, &wx, &wy, &mask) &&
          (root != XRootWindow(fl_display, fl_screen))) {
        ungrabPointer();
      }
#endif
    }
    if (viewport && fullscreen_active()
#ifdef WIN32
        && !(plcPersistentWindow && plcFitWindow)
#endif
    ) {
      // calculate width of "edge" regions
      edge_scroll_size_x = w() / EDGE_SCROLL_SIZE;
      edge_scroll_size_y = h() / EDGE_SCROLL_SIZE;
      // if cursor is near the edge of the window, scroll
      if (((viewport->x() < 0) && (Fl::event_x() < edge_scroll_size_x)) ||
          ((viewport->x() + viewport->w() >= w()) && (Fl::event_x() >= w() - edge_scroll_size_x)) ||
          ((viewport->y() < 0) && (Fl::event_y() < edge_scroll_size_y)) ||
          ((viewport->y() + viewport->h() >= h()) && (Fl::event_y() >= h() - edge_scroll_size_y))) {
        if (!Fl::has_timeout(handleEdgeScroll, this))
          Fl::add_timeout(EDGE_SCROLL_SECONDS_PER_FRAME, handleEdgeScroll, this);
      }
    }
    // Continue processing so that the viewport also gets mouse events
    break;
  }

  return Fl_Window::handle(event);
}


int DesktopWindow::fltkDispatch(int event, Fl_Window *win, void *)
{
  // FLTK keeps spamming bogus FL_MOVE events if _any_ X event is
  // received with the mouse pointer outside our windows
  // https://github.com/fltk/fltk/issues/76
  if ((event == FL_MOVE) && (win == nullptr))
    return 0;

#if !defined(WIN32) && !defined(__APPLE__)
  // FLTK passes through the fake grab focus events that can cause us
  // to end up in an infinite loop
  // https://github.com/fltk/fltk/issues/295
  if ((event == FL_FOCUS) || (event == FL_UNFOCUS)) {
    const XFocusChangeEvent* xfocus = &fl_xevent->xfocus;
    if ((xfocus->mode == NotifyGrab) || (xfocus->mode == NotifyUngrab))
      return 0;
  }
#endif

  DesktopWindow *dw = dynamic_cast<DesktopWindow*>(win);

  if (dw) {
    switch (event) {
    // This is hackish and the result of the dodgy focus handling in FLTK.
    // The basic problem is that FLTK's view of focus and the system's tend
    // to differ, and as a result we do not see all the FL_FOCUS events we
    // need. Fortunately we can grab them here...
    case FL_FOCUS:
    case FL_UNFOCUS:
      Fl::add_idle(checkFocus, dw);
      break;

    case FL_SHOW:
      // In this particular place, FL_SHOW means an actual MapNotify,
      // which means we can continue enabling initial fullscreen.
      if (dw->delayedFullscreen) {
        // Hack: Fullscreen requests may be ignored, so we need a
        // timeout for when we should stop waiting. We also really need
        // to wait for the resize, which can come after the fullscreen
        // event.
        Fl::add_timeout(0.5, handleFullscreenTimeout, dw);
        dw->fullscreen_on();
      }
      break;

    case FL_RELEASE:
      // We usually fail to grab the mouse if a mouse button was
      // pressed when we gained focus (e.g. clicking on our window),
      // so we may need to try again when the button is released.
      // (We do it here rather than handle() because a window does not
      // see FL_RELEASE events if a child widget grabs it first)
      if (dw->keyboardGrabbed && !dw->mouseGrabbed)
        dw->grabPointer();
      break;
    }
  }

  return 0;
}

int DesktopWindow::fltkHandle(int event)
{
  switch (event) {
  case FL_SCREEN_CONFIGURATION_CHANGED:
    // Screens removed or added. Recreate fullscreen window if
    // necessary. On Windows, adding a second screen only works
    // reliable if we are using a timer. Otherwise, the window will
    // not be resized to cover the new screen. A timer makes sense
    // also on other systems, to make sure that whatever desktop
    // environment has a chance to deal with things before we do.
    Fl::remove_timeout(reconfigureFullscreen);
    Fl::add_timeout(0.5, reconfigureFullscreen);
  }

  return 0;
}

void DesktopWindow::fullscreen_on()
{
  bool allMonitors = !plcPersistentWindow && fullScreenMode == "all";
  bool selectedMonitors = !plcPersistentWindow && fullScreenMode == "selected";
#ifdef WIN32
  if (plcPersistentWindow && !fullscreen_active()) {
    if (shown()) savePlcPlacement();
    HMONITOR monitor = nullptr;
    if (shown())
      monitor = MonitorFromWindow(fl_xid(this), MONITOR_DEFAULTTONEAREST);
    else {
      POINT point = {0, 0};
      GetCursorPos(&point);
      monitor = MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST);
    }
    plcFullscreenMonitor = plcMonitorId(monitor);
  }
#endif
  int top, bottom, left, right;

  if (not selectedMonitors and not allMonitors) {
    top = bottom = left = right = Fl::screen_num(x(), y(), w(), h());
  } else {
    int top_y, bottom_y, left_x, right_x;

    int sx, sy, sw, sh;

    std::set<int> monitors;

    if (selectedMonitors and not allMonitors) {
      std::set<int> selected = fullScreenSelectedMonitors.getMonitors();
      monitors.insert(selected.begin(), selected.end());
    } else {
      for (int idx = 0; idx < Fl::screen_count(); idx++)
        monitors.insert(idx);
    }

    // If no monitors were found in the selected monitors case, we want
    // to explicitly use the window's current monitor.
    if (monitors.size() == 0) {
      monitors.insert(Fl::screen_num(x(), y(), w(), h()));
    }

    // If there are monitors selected, calculate the dimensions
    // of the frame buffer, expressed in the monitor indices that
    // limits it.
    std::set<int>::iterator it = monitors.begin();

    // Get first monitor dimensions.
    Fl::screen_xywh(sx, sy, sw, sh, *it);
    top = bottom = left = right = *it;
    top_y = sy;
    bottom_y = sy + sh;
    left_x = sx;
    right_x = sx + sw;

    // Keep going through the rest of the monitors.
    for (; it != monitors.end(); it++) {
      Fl::screen_xywh(sx, sy, sw, sh, *it);

      if (sy < top_y) {
        top = *it;
        top_y = sy;
      }

      if ((sy + sh) > bottom_y) {
        bottom = *it;
        bottom_y = sy + sh;
      }

      if (sx < left_x) {
        left = *it;
        left_x = sx;
      }

      if ((sx + sw) > right_x) {
        right = *it;
        right_x = sx + sw;
      }
    }

  }

  fullscreen_screens(top, bottom, left, right);

  if (!fullscreen_active())
    fullscreen();
}

bool DesktopWindow::hasFocus()
{
  Fl_Widget* focus;

  focus = Fl::grab();
  if (!focus)
    focus = Fl::focus();

  if (!focus)
    return false;

  return focus->window() == this;
}

void DesktopWindow::checkFocus(void *data)
{
  Fl::remove_idle(checkFocus, data);

  DesktopWindow *dw = (DesktopWindow*)data;
  // Focus might not stay with us just because we have grabbed the
  // keyboard. E.g. we might have sub windows, or the user clicked on
  // another application. Make sure we update our grabs with the focus
  // changes.
  if (!dw->hasFocus()) {
    // If the grab is active when we lose focus, the user likely wants
    // the grab to remain once we regain focus
    if (dw->keyboardGrabbed)
      dw->regrabOnFocus = true;
    dw->ungrabKeyboard();
  } else {
    if (dw->regrabOnFocus ||
        (fullscreenSystemKeys && dw->fullscreen_active()))
      dw->grabKeyboard();
    dw->regrabOnFocus = false;
  }
}

void DesktopWindow::grabKeyboard()
{
  unsigned modifierMask;

  // Grabbing the keyboard is fairly safe as FLTK reroutes events to the
  // correct widget regardless of which low level window got the system
  // event.

  // FIXME: Push this stuff into FLTK.

  if (viewOnly || keyboardGrabbed || !cc || !cc->readyForInput())
    return;

  if (!hasFocus())
    return;

#if defined(WIN32)
  int ret;
  
  ret = win32_enable_lowlevel_keyboard(fl_xid(this));
  if (ret != 0) {
    vlog.error(_("Failure grabbing control of the keyboard"));
    addOverlayError(_("Failure grabbing control of the keyboard"));
    return;
  }
#elif defined(__APPLE__)
  bool ret;

  ret = cocoa_tap_keyboard();
  if (!ret) {
    vlog.error(_("Failure grabbing control of the keyboard"));
    addOverlayError(_("Failure grabbing control of the keyboard"));
    return;
  }
#else
  int ret;

  ret = XGrabKeyboard(fl_display, fl_xid(this), True,
                      GrabModeAsync, GrabModeAsync, CurrentTime);
  if (ret) {
    if (ret == AlreadyGrabbed) {
      // It seems like we can race with the WM in some cases, e.g. when
      // the WM holds the keyboard as part of handling Alt+Tab.
      // Repeat the request a few times and see if we get it...
      for (int attempt = 0; attempt < 5; attempt++) {
        usleep(100000);
        // Also throttle based on how busy the X server is
        XSync(fl_display, False);
        ret = XGrabKeyboard(fl_display, fl_xid(this), True,
                            GrabModeAsync, GrabModeAsync, CurrentTime);
        if (ret != AlreadyGrabbed)
          break;
      }
    }

    if (ret) {
      vlog.error(_("Failure grabbing control of the keyboard"));
      addOverlayError(_("Failure grabbing control of the keyboard"));
      return;
    }
  }
#endif

  keyboardGrabbed = true;

  if (contains(Fl::belowmouse()))
    grabPointer();

  updateCaption();

  modifierMask = 0;
  for (core::EnumListEntry key : shortcutModifiers)
    modifierMask |= ShortcutHandler::parseModifier(key.getValueStr().c_str());

  if (modifierMask)
    addOverlayTip(_("Press %s to release keyboard control from the session"),
                  ShortcutHandler::modifierPrefix(modifierMask, true));
}


void DesktopWindow::ungrabKeyboard()
{
  keyboardGrabbed = false;

  ungrabPointer();

  updateCaption();

#if defined(WIN32)
  win32_disable_lowlevel_keyboard(fl_xid(this));
#elif defined(__APPLE__)
  cocoa_untap_keyboard();
#else
  // FLTK has a grab so lets not mess with it
  if (Fl::grab())
    return;

  XUngrabKeyboard(fl_display, CurrentTime);
#endif
}


void DesktopWindow::grabPointer()
{
#if !defined(WIN32) && !defined(__APPLE__)
  // We also need to grab the pointer as some WMs like to grab buttons
  // combined with modifies (e.g. Alt+Button0 in metacity).

  // Having a button pressed prevents us from grabbing, we make
  // a new attempt in fltkHandle()
  if (!x11_grab_pointer(fl_xid(this)))
    return;
#endif

  mouseGrabbed = true;
}


void DesktopWindow::ungrabPointer()
{
  mouseGrabbed = false;

#if !defined(WIN32) && !defined(__APPLE__)
  x11_ungrab_pointer(fl_xid(this));
#endif
}


#define _NET_WM_STATE_ADD           1  /* add/set property */
void DesktopWindow::maximizeWindow()
{
#if defined(WIN32)
  // We cannot use ShowWindow() in full screen mode as it will
  // resize things implicitly. Fortunately modifying the style
  // directly results in a maximized state once we leave full screen.
  if (fullscreen_active()) {
    WINDOWINFO wi;
    wi.cbSize = sizeof(WINDOWINFO);
    GetWindowInfo(fl_xid(this), &wi);
    SetWindowLongPtr(fl_xid(this), GWL_STYLE, wi.dwStyle | WS_MAXIMIZE);
  } else
    ShowWindow(fl_xid(this), SW_MAXIMIZE);
#elif defined(__APPLE__)
  if (fullscreen_active())
    return;
  cocoa_win_zoom(this);
#else
  // X11
  fl_open_display();
  Atom net_wm_state = XInternAtom (fl_display, "_NET_WM_STATE", 0);
  Atom net_wm_state_maximized_vert = XInternAtom (fl_display, "_NET_WM_STATE_MAXIMIZED_VERT", 0);
  Atom net_wm_state_maximized_horz = XInternAtom (fl_display, "_NET_WM_STATE_MAXIMIZED_HORZ", 0);

  XEvent e;
  e.xany.type = ClientMessage;
  e.xany.window = fl_xid(this);
  e.xclient.message_type = net_wm_state;
  e.xclient.format = 32;
  e.xclient.data.l[0] = _NET_WM_STATE_ADD;
  e.xclient.data.l[1] = net_wm_state_maximized_vert;
  e.xclient.data.l[2] = net_wm_state_maximized_horz;
  e.xclient.data.l[3] = 0;
  e.xclient.data.l[4] = 0;
  XSendEvent(fl_display, RootWindow(fl_display, fl_screen), 0, SubstructureNotifyMask | SubstructureRedirectMask, &e);
#endif
}


void DesktopWindow::handleResizeTimeout(void *data)
{
  DesktopWindow *self = (DesktopWindow *)data;

  assert(self);

  self->remoteResize();
}


void DesktopWindow::reconfigureFullscreen(void* /*data*/)
{
  std::set<DesktopWindow *>::iterator iter;

  for (iter = instances.begin(); iter != instances.end(); ++iter) {
    DesktopWindow* window = *iter;
    if (!window->fullscreen_active())
      continue;
#ifdef WIN32
    if (plcPersistentWindow && !window->plcFullscreenMonitor.empty()) {
      PLCMonitorSearch search = {&window->plcFullscreenMonitor, false, nullptr};
      BOOL enumerated = EnumDisplayMonitors(nullptr, nullptr, plcFindMonitor,
                                           reinterpret_cast<LPARAM>(&search));
      // A false return is expected if our callback found the monitor.
      if (!search.found && enumerated) {
        window->fullscreen_off();
        fullScreen.setParam(false);
        int x, y, w, h;
        Fl::screen_work_area(x, y, w, h, 0);
        int nw = std::min(window->w(), std::max(1, w - 40));
        int nh = std::min(window->h(), std::max(1, h - 60));
        window->resize(x + (w-nw)/2, y + (h-nh)/2, nw, nh);
        window->plcFullscreenMonitor.clear();
        continue;
      }
    }
#endif
    window->fullscreen_on();
  }
}


void DesktopWindow::remoteResize()
{
  int width, height;
  rfb::ScreenSet layout;
  rfb::ScreenSet::const_iterator iter;

  if (plcPersistentWindow || !cc || !viewport || !cc->readyForInput() || viewOnly)
    return;

  if (!::remoteResize)
    return;
  if (!cc->server.supportsSetDesktopSize)
    return;

  // Don't pester the server with a resize until we have our final size
  if (delayedFullscreen)
    return;

  // Rate limit to one pending resize at a time
  if (pendingRemoteResize)
    return;

  // And no more than once every 100ms
  if (core::msSince(&lastResize) < 100) {
    Fl::remove_timeout(handleResizeTimeout, this);
    Fl::add_timeout((100.0 - core::msSince(&lastResize)) / 1000.0,
                    handleResizeTimeout, this);
    return;
  }

  width = w();
  height = h();

  if (!sentDesktopSize && (strcmp(desktopSize, "") != 0)) {
    // An explicit size has been requested

    if (sscanf(desktopSize, "%dx%d", &width, &height) != 2)
      return;

    sentDesktopSize = true;
  }

  if (!fullscreen_active() || (width > w()) || (height > h())) {
    // In windowed mode (or the framebuffer is so large that we need
    // to scroll) we just report a single virtual screen that covers
    // the entire framebuffer.

    layout = cc->server.screenLayout();

    // Not sure why we have no screens, but adding a new one should be
    // safe as there is nothing to conflict with...
    if (layout.num_screens() == 0)
      layout.add_screen(rfb::Screen());
    else if (layout.num_screens() != 1) {
      // More than one screen. Remove all but the first (which we
      // assume is the "primary").

      while (true) {
        iter = layout.begin();
        ++iter;

        if (iter == layout.end())
          break;

        layout.remove_screen(iter->id);
      }
    }

    // Resize the remaining single screen to the complete framebuffer
    layout.begin()->dimensions.tl.x = 0;
    layout.begin()->dimensions.tl.y = 0;
    layout.begin()->dimensions.br.x = width;
    layout.begin()->dimensions.br.y = height;
  } else {
    uint32_t id;
    int sx, sy, sw, sh;
    core::Rect viewport_rect, screen_rect;

    // In full screen we report all screens that are fully covered.

    viewport_rect.setXYWH(x() + (w() - width)/2, y() + (h() - height)/2,
                          width, height);

    // If we can find a matching screen in the existing set, we use
    // that, otherwise we create a brand new screen.
    //
    // FIXME: We should really track screens better so we can handle
    //        a resized one.
    //
    for (int idx = 0;idx < Fl::screen_count();idx++) {
      Fl::screen_xywh(sx, sy, sw, sh, idx);

      // Check that the screen is fully inside the framebuffer
      screen_rect.setXYWH(sx, sy, sw, sh);
      if (!screen_rect.enclosed_by(viewport_rect))
        continue;

      // Adjust the coordinates so they are relative to our viewport
      sx -= viewport_rect.tl.x;
      sy -= viewport_rect.tl.y;

      // Look for perfectly matching existing screen that is not yet present in
      // in the screen layout...
      for (iter = cc->server.screenLayout().begin();
           iter != cc->server.screenLayout().end(); ++iter) {
        if ((iter->dimensions.tl.x == sx) &&
            (iter->dimensions.tl.y == sy) &&
            (iter->dimensions.width() == sw) &&
            (iter->dimensions.height() == sh) &&
            (std::find(layout.begin(), layout.end(), *iter) == layout.end()))
          break;
      }

      // Found it?
      if (iter != cc->server.screenLayout().end()) {
        layout.add_screen(*iter);
        continue;
      }

      // Need to add a new one, which means we need to find an unused id
      while (true) {
        id = rand();
        for (iter = cc->server.screenLayout().begin();
             iter != cc->server.screenLayout().end(); ++iter) {
          if (iter->id == id)
            break;
        }

        if (iter == cc->server.screenLayout().end())
          break;
      }

      layout.add_screen(rfb::Screen(id, sx, sy, sw, sh, 0));
    }

    // If the viewport doesn't match a physical screen, then we might
    // end up with no screens in the layout. Add a fake one...
    if (layout.num_screens() == 0)
      layout.add_screen(rfb::Screen(0, 0, 0, width, height, 0));
  }

  // Do we actually change anything?
  if ((width == cc->server.width()) &&
      (height == cc->server.height()) &&
      (layout == cc->server.screenLayout()))
    return;

  vlog.debug("Requesting framebuffer resize from %dx%d to %dx%d",
             cc->server.width(), cc->server.height(), width, height);

  char buffer[2048];
  layout.print(buffer, sizeof(buffer));
  if (!layout.validate(width, height)) {
    vlog.error(_("Invalid screen layout computed for resize request!"));
    vlog.error("%s", buffer);
    return;
  } else {
    vlog.debug("%s", buffer);
  }

  pendingRemoteResize = true;
  gettimeofday(&lastResize, nullptr);
  cc->writer()->writeSetDesktopSize(width, height, layout);
}


void DesktopWindow::repositionWidgets()
{
  int new_x, new_y;
  if (retryButton) {
    const int width=std::max(1,w()-24);
    const int diameter=std::max(12,std::min(std::max(1,std::min(100,(h()-80)/3)),std::max(12,w()/4)));
    const int y=std::max(0,std::min(h()-44,h()/2+(retryView==2 || retryView==3 ? diameter/2+42 : 40)));
    const bool both=retryButton->visible() && retryNowButton && retryNowButton->visible();
    const int gap=std::min(8,width/4), bw=std::max(1,std::min(both ? 200 : 340,both ? (width-gap)/2 : width));
    const int x=(w()-(both ? 2*bw+gap : bw))/2;
    retryButton->resize(x,y,bw,40);
    if (retryNowButton) retryNowButton->resize(both ? x+bw+gap : x,y,bw,40);
  }
  if (!viewport) {
    hscroll->hide();
    vscroll->hide();
    return;
  }

#ifdef WIN32
  if (plcPersistentWindow && plcFitWindow) {
    const auto rect=plc::fitRect(viewport->nativeWidth(),viewport->nativeHeight(),w(),h());
    viewport->resize(rect.x,rect.y,rect.w,rect.h);
    hscroll->hide(); vscroll->hide();
    Fl::remove_timeout(handleEdgeScroll,this);
    redraw();
    return;
  }
#endif
  // Viewport position

  new_x = viewport->x();
  new_y = viewport->y();

  if (w() > viewport->w())
    new_x = (w() - viewport->w()) / 2;
  else {
    if (viewport->x() > 0)
      new_x = 0;
    else if (w() > (viewport->x() + viewport->w()))
      new_x = w() - viewport->w();
  }

  // Same thing for y axis
  if (h() > viewport->h())
    new_y = (h() - viewport->h()) / 2;
  else {
    if (viewport->y() > 0)
      new_y = 0;
    else if (h() > (viewport->y() + viewport->h()))
      new_y = h() - viewport->h();
  }

  if ((new_x != viewport->x()) || (new_y != viewport->y())) {
    viewport->position(new_x, new_y);
    damage(FL_DAMAGE_SCROLL);
  }

  // Scrollbars visbility

  if (fullscreen_active()) {
    hscroll->hide();
    vscroll->hide();
  } else {
    // Decide whether to show a scrollbar by checking if the window
    // size (possibly minus scrollbar_size) is less than the viewport
    // (remote framebuffer) size.
    //
    // We decide whether to subtract scrollbar_size on an axis by
    // checking if the other axis *definitely* needs a scrollbar.  You
    // might be tempted to think that this becomes a weird recursive
    // problem, but it isn't: If the window size is less than the
    // viewport size (without subtracting the scrollbar_size), then
    // that axis *definitely* needs a scrollbar; if the check changes
    // when we subtract scrollbar_size, then that axis only *maybe*
    // needs a scrollbar.  If both axes only "maybe" need a scrollbar,
    // then neither does; so we don't need to recurse on the "maybe"
    // cases.

    if (w() - (h() < viewport->h() ? Fl::scrollbar_size() : 0) < viewport->w())
      hscroll->show();
    else
      hscroll->hide();

    if (h() - (w() < viewport->w() ? Fl::scrollbar_size() : 0) < viewport->h())
      vscroll->show();
    else
      vscroll->hide();
  }

  // Scrollbars positions

  hscroll->resize(0, h() - Fl::scrollbar_size(),
                  w() - (vscroll->visible() ? Fl::scrollbar_size() : 0),
                  Fl::scrollbar_size());
  vscroll->resize(w() - Fl::scrollbar_size(), 0,
                  Fl::scrollbar_size(),
                  h() - (hscroll->visible() ? Fl::scrollbar_size() : 0));

  // Scrollbars range

  hscroll->value(-viewport->x(),
                 w() - (vscroll->visible() ? vscroll->w() : 0),
                 0, viewport->w());
  vscroll->value(-viewport->y(),
                 h() - (hscroll->visible() ? hscroll->h() : 0),
                 0, viewport->h());
  hscroll->value(hscroll->clamp(hscroll->value()));
  vscroll->value(vscroll->clamp(vscroll->value()));
}

void DesktopWindow::handleClose(Fl_Widget* /*wnd*/, void* /*data*/)
{
  disconnect();
}


void DesktopWindow::handleOptions(void *data)
{
  DesktopWindow *self = (DesktopWindow*)data;

  // Call fullscreen_on even if active since it handles
  // fullScreenMode
  if (fullScreen)
    self->fullscreen_on();
  else if (!fullScreen && self->fullscreen_active())
    self->fullscreen_off();
}

void DesktopWindow::handleFullscreenTimeout(void *data)
{
  DesktopWindow *self = (DesktopWindow *)data;

  assert(self);

  self->delayedFullscreen = false;
  self->remoteResize();
}

void DesktopWindow::scrollTo(int x, int y)
{
  if (!viewport)
    return;
  x = hscroll->clamp(x);
  y = vscroll->clamp(y);

  hscroll->value(x);
  vscroll->value(y);

  // Scrollbar position results in inverse movement of
  // the viewport widget
  x = -x;
  y = -y;

  if ((viewport->x() == x) && (viewport->y() == y))
    return;

  viewport->position(x, y);
  damage(FL_DAMAGE_SCROLL);
}

void DesktopWindow::handleScroll(Fl_Widget* /*widget*/, void *data)
{
  DesktopWindow *self = (DesktopWindow *)data;

  self->scrollTo(self->hscroll->value(), self->vscroll->value());
}

void DesktopWindow::handleEdgeScroll(void *data)
{
  DesktopWindow *self = (DesktopWindow *)data;

  int mx, my;
  int dx, dy;

  assert(self);

  if (!self->viewport || !self->fullscreen_active())
    return;

  mx = Fl::event_x();
  my = Fl::event_y();

  dx = dy = 0;

  // Clamp mouse position in case it is outside the window
  if (mx < 0)
    mx = 0;
  if (mx > self->w())
    mx = self->w();
  if (my < 0)
    my = 0;
  if (my > self->h())
    my = self->h();

  if ((self->viewport->x() < 0) && (mx < edge_scroll_size_x))
    dx = EDGE_SCROLL_SPEED -
         EDGE_SCROLL_SPEED * mx / edge_scroll_size_x;
  if ((self->viewport->x() + self->viewport->w() >= self->w()) &&
      (mx >= self->w() - edge_scroll_size_x))
    dx = EDGE_SCROLL_SPEED * (self->w() - mx) / edge_scroll_size_x -
         EDGE_SCROLL_SPEED - 1;
  if ((self->viewport->y() < 0) && (my < edge_scroll_size_y))
    dy = EDGE_SCROLL_SPEED -
         EDGE_SCROLL_SPEED * my / edge_scroll_size_y;
  if ((self->viewport->y() + self->viewport->h() >= self->h()) &&
      (my >= self->h() - edge_scroll_size_y))
    dy = EDGE_SCROLL_SPEED * (self->h() - my) / edge_scroll_size_y -
         EDGE_SCROLL_SPEED - 1;

  if ((dx == 0) && (dy == 0))
    return;

  self->scrollTo(self->hscroll->value() - dx, self->vscroll->value() - dy);

  Fl::repeat_timeout(EDGE_SCROLL_SECONDS_PER_FRAME, handleEdgeScroll, data);
}

void DesktopWindow::handleStatsTimeout(void *data)
{
  DesktopWindow *self = (DesktopWindow*)data;

  const size_t statsCount = sizeof(self->stats)/sizeof(self->stats[0]);

  unsigned updates, pixels, pos;
  unsigned elapsed;

  const unsigned statsWidth = 200;
  const unsigned statsHeight = 100;
  const unsigned graphWidth = statsWidth - 10;
  const unsigned graphHeight = statsHeight - 25;

  Fl_Image_Surface *surface;
  Fl_RGB_Image *image;

  unsigned maxUPS, maxPPS, maxBPS;
  size_t i;

  char buffer[256];

  updates = self->cc->getUpdateCount();
  pixels = self->cc->getPixelCount();
  pos = self->cc->getPosition();
  elapsed = core::msSince(&self->statsLastTime);
  if (elapsed < 1)
    elapsed = 1;

  memmove(&self->stats[0], &self->stats[1], sizeof(self->stats[0])*(statsCount-1));

  self->stats[statsCount-1].ups = (updates - self->statsLastUpdates) * 1000 / elapsed;
  self->stats[statsCount-1].pps = (pixels - self->statsLastPixels) * 1000 / elapsed;
  self->stats[statsCount-1].bps = (pos - self->statsLastPosition) * 1000 / elapsed;

  gettimeofday(&self->statsLastTime, nullptr);
  self->statsLastUpdates = updates;
  self->statsLastPixels = pixels;
  self->statsLastPosition = pos;

#if !defined(WIN32) && !defined(__APPLE__)
  // FLTK < 1.3.5 crashes if fl_gc is unset
  if (!fl_gc)
    fl_gc = XDefaultGC(fl_display, 0);
#endif

  surface = new Fl_Image_Surface(statsWidth, statsHeight);
  surface->set_current();

  fl_rectf(0, 0, statsWidth, statsHeight, FL_BLACK);

  fl_rect(5, 5, graphWidth, graphHeight, FL_WHITE);

  maxUPS = maxPPS = maxBPS = 0;
  for (i = 0;i < statsCount;i++) {
    if (self->stats[i].ups > maxUPS)
      maxUPS = self->stats[i].ups;
    if (self->stats[i].pps > maxPPS)
      maxPPS = self->stats[i].pps;
    if (self->stats[i].bps > maxBPS)
      maxBPS = self->stats[i].bps;
  }

  if (maxUPS != 0) {
    fl_color(FL_GREEN);
    for (i = 0;i < statsCount-1;i++) {
      fl_line(5 + i * graphWidth / statsCount,
              5 + graphHeight - graphHeight * self->stats[i].ups / maxUPS,
              5 + (i+1) * graphWidth / statsCount,
              5 + graphHeight - graphHeight * self->stats[i+1].ups / maxUPS);
    }
  }

  if (maxPPS != 0) {
    fl_color(FL_YELLOW);
    for (i = 0;i < statsCount-1;i++) {
      fl_line(5 + i * graphWidth / statsCount,
              5 + graphHeight - graphHeight * self->stats[i].pps / maxPPS,
              5 + (i+1) * graphWidth / statsCount,
              5 + graphHeight - graphHeight * self->stats[i+1].pps / maxPPS);
    }
  }

  if (maxBPS != 0) {
    fl_color(FL_RED);
    for (i = 0;i < statsCount-1;i++) {
      fl_line(5 + i * graphWidth / statsCount,
              5 + graphHeight - graphHeight * self->stats[i].bps / maxBPS,
              5 + (i+1) * graphWidth / statsCount,
              5 + graphHeight - graphHeight * self->stats[i+1].bps / maxBPS);
    }
  }

  fl_font(FL_HELVETICA, 10);

  fl_color(FL_GREEN);
  snprintf(buffer, sizeof(buffer), "%u upd/s", self->stats[statsCount-1].ups);
  fl_draw(buffer, 5, statsHeight - 5);

  fl_color(FL_YELLOW);
  fl_draw(core::siPrefix(self->stats[statsCount-1].pps, "pix/s").c_str(),
          5 + (statsWidth-10)/3, statsHeight - 5);

  fl_color(FL_RED);
  fl_draw(core::siPrefix(self->stats[statsCount-1].bps * 8, "bps").c_str(),
          5 + (statsWidth-10)*2/3, statsHeight - 5);

  image = surface->image();
  delete surface;

  Fl_Display_Device::display_device()->set_current();

  delete self->statsGraph;
  self->statsGraph = new Surface(image);
  delete image;

  self->damage(FL_DAMAGE_CHILD, self->w() - statsWidth - 30,
               self->h() - statsHeight - 30,
               statsWidth, statsHeight);

  Fl::repeat_timeout(0.5, handleStatsTimeout, data);
}
