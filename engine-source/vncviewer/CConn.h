// Modified for Z-Passage by Zele-Tech; this notice added 2026-12-02.
// Prior changes: patches 0001-0024; see FORK_CHANGES.md for archived patch dates.
/* Copyright (C) 2002-2005 RealVNC Ltd.  All Rights Reserved.
 * Copyright 2009-2014 Pierre Ossman for Cendio AB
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

#ifndef __CCONN_H__
#define __CCONN_H__

#include <FL/Fl.H>
#include <vector>
#include <cstdint>
#include <chrono>

#include <rfb/CConnection.h>
#include <core/Region.h>

#include "UserDialog.h"
#include "PlcStartup.h"
#include "PlcTcp.h"
#include "PlcCodecPolicy.h"

namespace network { class Socket; }

class DesktopWindow;

class CConn : public rfb::CConnection
{
public:
  explicit CConn(DesktopWindow* persistentWindow = nullptr);
  ~CConn();

  void connect(const char* vncServerName, network::Socket* sock=nullptr);

  std::string connectionInfo();

  bool readyForInput() const;
  void applyLiveOptions() { handleOptions(this); }
  void requestPreview();
  unsigned getUpdateCount();
  unsigned getPixelCount();
  unsigned getPosition();

  // Forget any saved password
  void resetPassword();

protected:

  // Callback when socket is ready (or broken)
  static void socketEvent(FL_SOCKET fd, void *data);

  // CConnection callback methods

  bool showMsgBox(rfb::MsgBoxFlags flags, const char *title,
                  const char *text) override;
  void getUserPasswd(bool secure, std::string *user,
                     std::string *password) override;

  void initDone() override;

  void setExtendedDesktopSize(unsigned reason, unsigned result,
                              int w, int h,
                              const rfb::ScreenSet& layout) override;

  void setName(const char* name) override;

  void bell() override;

  void framebufferUpdateStart() override;
  void framebufferUpdateEnd() override;
  bool dataRect(const core::Rect& r, int encoding) override;

  void setCursor(int width, int height, const core::Point& hotspot,
                 const uint8_t* data) override;
  void setCursorPos(const core::Point& pos) override;

  void setLEDState(unsigned int state) override;

  void handleClipboardRequest() override;
  void handleClipboardAnnounce(bool available) override;
  void handleClipboardData(const char* data) override;

private:

  void resizeFramebuffer() override;

  void updateEncoding();
  void updateCompressLevel();
  void updateQualityLevel();
  void updatePixelFormat();

  static void handleOptions(void *data);

  static void handleUpdateTimeout(void *data);
  static void savePreviewTimeout(void *data);
  void capturePreview();
  static void checkStartupTimeout(void* data);
  static void checkLocalLink(void* data);
  plc::LinkLossPolicy linkLoss;
  plc::StartupDeadline startup;
  plc::CodecPolicy codecPolicy;
  uint64_t updatePixels = 0;
  bool updateUsedH264 = false;

private:
  std::string serverHost;
  int serverPort;
  network::Socket* sock;

  DesktopWindow *desktop;
  DesktopWindow *persistentWindow;
  bool firstCompleteFrame;
  core::Region initialCoverage;
  bool previewSaved = false;
  bool previewPending = false;
  std::vector<uint8_t> previewPNG;
  std::chrono::steady_clock::time_point previewLastCapture{};

  unsigned updateCount;
  unsigned pixelCount;

  rfb::PixelFormat fullColourPF;

  int lastServerEncoding;

  struct timeval updateStartTime;
  size_t updateStartPos;
  unsigned long long bpsEstimate;

  UserDialog dlg;
};

#endif
