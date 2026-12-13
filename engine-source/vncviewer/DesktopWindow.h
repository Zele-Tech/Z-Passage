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

#ifndef __DESKTOPWINDOW_H__
#define __DESKTOPWINDOW_H__

#include <list>
#include <map>
#include <string>
#include "PlcConnectionText.h"

#include <sys/time.h>

#include <FL/Fl_Window.H>

namespace rfb { class ModifiablePixelBuffer; }

class CConn;
class Surface;
class Viewport;

class Fl_Scrollbar;
class Fl_Button;

class DesktopWindow : public Fl_Window {
public:

  DesktopWindow(int w, int h, CConn* cc_,
                const std::string& targetName = std::string());
  ~DesktopWindow();

  // PLC mode: the outer window owns its lifetime independently of the RFB session.
  void attachConnection(int w, int h, CConn* connection);
  void detachConnection();
  void frameReady();
  void setConnectionStatus(const char* status);
  void setConnectionStage(int stage);
  void setLossReason(plc::LossReason reason);
  void setRetryControl(bool available, bool paused);
  void setRetryDisplay(int state, int attempt, int maximum, int seconds, double fraction, bool automatic);

  // Most efficient format (from DesktopWindow's point of view)
  const rfb::PixelFormat &getPreferredPF();

  // Flush updates to screen
  void updateWindow();

  // Updated session title
  void updateCaption();

  // Resize the current framebuffer, but retain the contents
  void resizeFramebuffer(int new_w, int new_h);

  // A previous call to writeSetDesktopSize() has completed
  void setDesktopSizeDone(unsigned result);

  // New image for the locally rendered cursor
  void setCursor();

  // Server-provided cursor position
  void setCursorPos(const core::Point& pos);

  // Change client LED state
  void setLEDState(unsigned int state);

  // Clipboard events
  void handleClipboardRequest();
  void handleClipboardAnnounce(bool available);
  void handleClipboardData(const char* data);

  // Fl_Window callback methods
  void show() override;
  void draw() override;
  void resize(int x, int y, int w, int h) override;

  int handle(int event) override;

  void fullscreen_on();
#ifdef WIN32
  void showPlcMenu();
  void queuePlcMenu(unsigned action);
  void updatePlcMenu();
  void prepareViewOnly();
  void applyLiveOptions();
  void restorePlcPlacement();
  void savePlcPlacement();
#endif

  // Grab keyboard events from desktop environment
  void grabKeyboard();
  void ungrabKeyboard();

private:
  void drawDisconnected();
#ifdef WIN32
  static void handlePlcMenu(void* data);
  unsigned plcMenuAction = 0;
  struct ReconnectBuffer;
  ReconnectBuffer* reconnectBuffer = nullptr;
  void releaseReconnectBuffer();
#endif
  void addOverlayTip(const char *text, ...)
    __attribute__((__format__ (__printf__, 2, 3)));
  void addOverlayError(const char *text, ...)
    __attribute__((__format__ (__printf__, 2, 3)));
  void addOverlay(const char *text);
  static void updateOverlay(void *data);

  static int fltkDispatch(int event, Fl_Window *win, void *);
  static int fltkHandle(int event);

  bool hasFocus();
  static void checkFocus(void *data);

  void grabPointer();
  void ungrabPointer();

  void maximizeWindow();

  static void handleResizeTimeout(void *data);
  static void reconfigureFullscreen(void *data);
  void remoteResize();

  void repositionWidgets();

  static void handleClose(Fl_Widget *wnd, void *data);

  static void handleOptions(void *data);

  static void handleFullscreenTimeout(void *data);

  void scrollTo(int x, int y);
  static void handleScroll(Fl_Widget *wnd, void *data);
  static void handleEdgeScroll(void *data);

  static void handleStatsTimeout(void *data);

private:
  CConn* cc;
  Fl_Group* viewportGroup;
  std::string connectionStatus;
  const std::string plcTargetName;
  Fl_Button* retryButton = nullptr;
  Fl_Button* retryNowButton = nullptr;
  int retryView = 0, retryAttempt = 0, retryMaximum = 0, retrySecondsLeft = 0;
  int connectionStage = 1;
  plc::LossReason lossReason = plc::LossReason::None;
  double retryFraction = 0;
  bool retryAutomatic = true;
#ifdef WIN32
  std::wstring plcFullscreenMonitor;
  std::wstring plcNormalMonitor;
  int plcNormalX = 0, plcNormalY = 0, plcNormalW = 800, plcNormalH = 600;
  bool plcNormalValid = false;
#endif
  Fl_Scrollbar *hscroll, *vscroll;
  Viewport *viewport;
  Surface *offscreen;

  struct Overlay {
    Surface *surface;
    unsigned char alpha;
    struct timeval start;
  };

  std::list<Overlay> overlays;
  std::map<std::string, time_t> overlayTimes;

  bool firstUpdate;
  bool delayedFullscreen;
  bool sentDesktopSize;

  bool pendingRemoteResize;
  struct timeval lastResize;

  bool keyboardGrabbed;
  bool mouseGrabbed;

  bool regrabOnFocus;

  struct statsEntry {
    unsigned ups;
    unsigned pps;
    unsigned bps;
  };
  struct statsEntry stats[100];

  struct timeval statsLastTime;
  unsigned statsLastUpdates;
  unsigned statsLastPixels;
  unsigned statsLastPosition;

  Surface *statsGraph;
};

#endif
