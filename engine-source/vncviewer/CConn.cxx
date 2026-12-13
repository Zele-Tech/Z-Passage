// Modified for Z-Passage by Zele-Tech; this notice added 2026-12-02.
// Prior changes: patches 0001-0024; see FORK_CHANGES.md for archived patch dates.
/* Copyright (C) 2002-2005 RealVNC Ltd.  All Rights Reserved.
 * Copyright (C) 2011 D. R. Commander.  All Rights Reserved.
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

#ifdef HAVE_CONFIG_H
#include <config.h>
#endif

#include <assert.h>
#ifndef _WIN32
#include <unistd.h>
#endif

#include <core/LogWriter.h>
#include <core/Exception.h>
#include <core/Timer.h>
#include <core/string.h>
#include <core/time.h>

#include <rdr/FdInStream.h>
#include <rdr/FdOutStream.h>

#include <rfb/CMsgWriter.h>
#include <rfb/CSecurity.h>
#include <rfb/Exception.h>
#include <rfb/Security.h>
#include <rfb/fenceTypes.h>
#include <rfb/screenTypes.h>

#include <network/TcpSocket.h>
#ifndef WIN32
#include <network/UnixSocket.h>
#endif

#include <FL/Fl.H>
#include <FL/fl_ask.H>

#include "CConn.h"
#include "PlcTcp.h"
#include "PlcPreview.h"
#include "PlcDiagnostics.h"
#include <rfb/Decoder.h>
#include <algorithm>
#include <chrono>
#include <rfb/PixelBuffer.h>
#include "OptionsDialog.h"
#include "DesktopWindow.h"
#include "PlatformPixelBuffer.h"
#include "i18n.h"
#include "parameters.h"
#include "vncviewer.h"

#ifdef WIN32
#include "win32.h"
#endif

static core::LogWriter vlog("CConn");
// One independent HMI process. A failed decoder remains disabled until relaunch.
static bool plcH264Disabled = false;
static void plcEvent(plc::Event event) {
  plc::appendEvent(plcDiagnosticsPath.getValueStr(), event);
}

// 8 colours (1 bit per component)
static const rfb::PixelFormat verylowColourPF(8, 3,false, true,
                                              1, 1, 1, 2, 1, 0);
// 64 colours (2 bits per component)
static const rfb::PixelFormat lowColourPF(8, 6, false, true,
                                          3, 3, 3, 4, 2, 0);
// 256 colours (2-3 bits per component)
static const rfb::PixelFormat mediumColourPF(8, 8, false, true,
                                             7, 7, 3, 5, 2, 0);

// Time new bandwidth estimates are weighted against (in ms)
static const unsigned bpsEstimateWindow = 1000;

CConn::CConn(DesktopWindow* window)
  : serverPort(0), sock(nullptr), desktop(nullptr),
    persistentWindow(window), firstCompleteFrame(false),
    updateCount(0), pixelCount(0),
    lastServerEncoding((unsigned int)-1), bpsEstimate(20000000)
{
  setShared(::shared);
  if (persistentWindow) allowH264 = !plcH264Disabled;

  supportsLocalCursor = true;
  supportsCursorPosition = true;
  supportsDesktopResize = true;
  supportsLEDState = true;

  if (customCompressLevel)
    setCompressLevel(::compressLevel);

  setQualityLevel(::qualityLevel);

  OptionsDialog::addCallback(handleOptions, this);
}

CConn::~CConn()
{
  // Destroy the viewport before CConnection destroys its framebuffer.
  if (desktop && persistentWindow) {
    desktop->detachConnection();
    desktop = nullptr;
  }
  close();

  OptionsDialog::removeCallback(handleOptions);
  Fl::remove_timeout(handleUpdateTimeout, this);
  Fl::remove_timeout(checkStartupTimeout, this);
  Fl::remove_timeout(checkLocalLink, this);
  Fl::remove_timeout(savePreviewTimeout, this);

  if (desktop)
    delete desktop;

  if (sock) {
    struct timeval now;

    sock->shutdown();

    // Do a graceful close by waiting for the peer (up to 250 ms)
    // FIXME: should do this asynchronously
    gettimeofday(&now, nullptr);
    while (core::msSince(&now) < 250) {
      bool done;

      done = false;
      while (true) {
        try {
          sock->inStream().skip(sock->inStream().avail());
          if (!sock->inStream().hasData(1))
            break;
        } catch (std::exception&) {
          done = true;
          break;
        }
      }

      if (done)
        break;

  #ifdef WIN32
      Sleep(10);
  #else
      usleep(10000);
  #endif
    }

    Fl::remove_fd(sock->getFd());

    delete sock;
  }
}

void CConn::connect(const char* vncServerName, network::Socket* socket)
{
  sock = socket;
  if(sock == nullptr) {
    try {
#ifndef WIN32
      if (strchr(vncServerName, '/') != nullptr) {
        sock = new network::UnixSocket(vncServerName);
        serverHost = sock->getPeerAddress();
        vlog.info(_("Connected to socket %s"), serverHost.c_str());
      } else
#endif
      {
        network::getHostAndPort(vncServerName, &serverHost, &serverPort);

        if (persistentWindow) {
          network::initSockets();
          plc::TcpAttempt attempt(serverHost, serverPort);
          const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(5);
          auto status = attempt.poll();
          while (status == plc::TcpAttempt::Pending && !should_disconnect() &&
                 std::chrono::steady_clock::now() < deadline) {
            if (Fl::wait(0.05) < 0.0) { disconnect(); break; }
            core::Timer::checkTimeouts();
            status = attempt.poll();
          }
          if (should_disconnect()) return;
          if (status != plc::TcpAttempt::Connected) {
            plcEvent(plc::Event::TcpFailed);
            connection_lost(status == plc::TcpAttempt::Pending ? "TCP connection timed out" : attempt.error().c_str(),
                            status == plc::TcpAttempt::Pending ? plc::LossReason::TcpTimeout : plc::LossReason::TcpFailed);
            return;
          }
          if (!attempt.enableKeepalive()) plcEvent(plc::Event::KeepaliveUnavailable);
          sock = new network::TcpSocket(attempt.take());
          plcEvent(plc::Event::TcpConnected);
        } else {
          sock = new network::TcpSocket(serverHost.c_str(), serverPort);
        }
        vlog.info(_("Connected to host %s port %d"),
                  serverHost.c_str(), serverPort);
      }
    } catch (std::exception& e) {
      vlog.error("%s", e.what());
      if (persistentWindow && (dynamic_cast<const core::socket_error*>(&e) ||
                               dynamic_cast<const core::getaddrinfo_error*>(&e))) {
        connection_lost(e.what(), plc::LossReason::TcpFailed);
        return;
      }
      if (persistentWindow) {
        abort_connection_with_unexpected_error(e);
        return;
      }
      abort_connection(_("Failed to connect to \"%s\":\n\n%s"),
                       vncServerName, e.what());
      return;
    }
  }

  Fl::add_fd(sock->getFd(), FL_READ | FL_EXCEPT, socketEvent, this);

  setServerName(serverHost.c_str());
  setStreams(&sock->inStream(), &sock->outStream());

  initialiseProtocol();
  if (persistentWindow) {
    persistentWindow->setConnectionStage(2);
    startup.start(plc::StartupDeadline::Phase::Handshake, plc::StartupDeadline::Clock::now());
    Fl::add_timeout(0.25, checkStartupTimeout, this);
#ifdef _WIN32
    linkLoss.observe(plc::localLinkState(sock->getFd()));
    Fl::add_timeout(0.5, checkLocalLink, this);
#endif
  }
}

void CConn::checkLocalLink(void* data)
{
  auto* cc = static_cast<CConn*>(data);
  if (should_disconnect() || !cc->sock) return;
  if (cc->linkLoss.observe(plc::localLinkState(cc->sock->getFd()))) {
    plcEvent(plc::Event::LocalLinkLost);
    connection_lost("Local network interface disconnected", plc::LossReason::LocalLink);
    return;
  }
  Fl::repeat_timeout(0.5, checkLocalLink, data);
}

void CConn::checkStartupTimeout(void* data)
{
  auto* cc = static_cast<CConn*>(data);
  if (should_disconnect() || cc->startup.current() == plc::StartupDeadline::Phase::None) return;
  if (cc->startup.expired(plc::StartupDeadline::Clock::now())) {
    bool handshake = cc->startup.current() == plc::StartupDeadline::Phase::Handshake;
    plcEvent(handshake ? plc::Event::HandshakeTimeout : plc::Event::FrameTimeout);
    connection_lost(handshake ? "RFB handshake timed out" : "First complete HMI frame timed out",
                    handshake ? plc::LossReason::HandshakeTimeout : plc::LossReason::FrameTimeout);
    return;
  }
  Fl::repeat_timeout(0.25, checkStartupTimeout, data);
}

std::string CConn::connectionInfo()
{
  std::string infoText;

  char pfStr[100];

  infoText += core::format(_("Desktop name: %.80s"), server.name());
  infoText += "\n";

  infoText += core::format(_("Host: %.80s port: %d"),
                           serverHost.c_str(), serverPort);
  infoText += "\n";

  infoText += core::format(_("Size: %d x %d"),
                           server.width(), server.height());
  infoText += "\n";

  // TRANSLATORS: Will be filled in with a string describing the
  // protocol pixel format in a fairly language neutral way
  server.pf().print(pfStr, 100);
  infoText += core::format(_("Pixel format: %s"), pfStr);
  infoText += "\n";

  infoText += core::format(_("Requested encoding: %s"),
                           rfb::encodingName(getPreferredEncoding()));
  infoText += "\n";

  infoText += core::format(_("Last used encoding: %s"),
                           rfb::encodingName(lastServerEncoding));
  infoText += "\n";

  infoText += core::format(_("Line speed estimate: %d kbit/s"),
                           (int)(bpsEstimate / 1000));
  infoText += "\n";

  infoText += core::format(_("Protocol version: %d.%d"),
                           server.majorVersion, server.minorVersion);
  infoText += "\n";

  infoText += core::format(_("Security method: %s"),
                           rfb::secTypeName(csecurity->getType()));
  infoText += "\n";

  return infoText;
}

bool CConn::readyForInput() const
{
  return !persistentWindow || (firstCompleteFrame && !should_disconnect());
}

unsigned CConn::getUpdateCount()
{
  return updateCount;
}

unsigned CConn::getPixelCount()
{
  return pixelCount;
}

unsigned CConn::getPosition()
{
  return sock->inStream().pos();
}

void CConn::socketEvent(FL_SOCKET fd, void *data)
{
  CConn *cc;
  static bool recursing = false;
  int when;

  assert(data);
  cc = (CConn*)data;

  // I don't think processMsg() is recursion safe, so add this check
  assert(!recursing);

  recursing = true;
  Fl::remove_fd(fd);

  try {
    // We might have been called to flush unwritten socket data
    cc->sock->outStream().flush();

    cc->getOutStream()->cork(true);

    // processMsg() only processes one message, so we need to loop
    // until the buffers are empty or things will stall.
    while (cc->processMsg()) {

      // Make sure that the FLTK handling and the timers gets some CPU
      // time in case of back to back messages
      Fl::check();
      core::Timer::checkTimeouts();

      // Also check if we need to stop reading and terminate
      if (should_disconnect())
        break;
    }

    cc->getOutStream()->cork(false);
  } catch (rdr::end_of_stream& e) {
    vlog.info("%s", e.what());
    if (cc->persistentWindow) {
      connection_lost(e.what(), plc::LossReason::PeerClosed);
    } else if (!cc->desktop) {
      vlog.error(_("The connection was dropped by the server before "
                   "the session could be established."));
      abort_connection(_("The connection was dropped by the server "
                       "before the session could be established."));
    } else {
      disconnect();
    }
  } catch (const rfb::h264_decode_error& e) {
    if (cc->persistentWindow && cc->allowH264) {
      plcH264Disabled = true;
      plcEvent(plc::Event::H264Disabled);
      connection_lost("H.264 decoder failed; retrying with compatible encodings", plc::LossReason::Codec);
    } else {
      abort_connection_with_unexpected_error(e);
    }
  } catch (rfb::auth_cancelled& e) {
    if (cc->persistentWindow) plcEvent(plc::Event::AuthCancelled);
    vlog.info("%s", e.what());
    disconnect();
  } catch (rfb::auth_error& e) {
    if (cc->persistentWindow) plcEvent(plc::Event::AuthFailed);
    cc->resetPassword();
    vlog.error(_("Authentication failed: %s"), e.what());
#ifdef WIN32
    if (cc->persistentWindow) plc_auth_failed();
    else
#endif
      abort_connection(_("Failed to authenticate with the server. Reason "
                         "given by the server:\n\n%s"), e.what());
  } catch (std::exception& e) {
    vlog.error("%s", e.what());
    abort_connection_with_unexpected_error(e);
  }

  when = FL_READ | FL_EXCEPT;
  if (cc->sock->outStream().hasBufferedData())
    when |= FL_WRITE;

  Fl::add_fd(fd, when, socketEvent, data);
  recursing = false;
}

void CConn::resetPassword()
{
    dlg.resetPassword();
}

////////////////////// CConnection callback methods //////////////////////

bool CConn::showMsgBox(rfb::MsgBoxFlags flags, const char *title,
                       const char *text)
{
    // Do not time out while the user is answering a security prompt.
    startup.pause(plc::StartupDeadline::Clock::now());
    try {
      bool result = dlg.showMsgBox(flags, title, text);
      startup.resume(plc::StartupDeadline::Clock::now());
      return result;
    } catch (...) { startup.resume(plc::StartupDeadline::Clock::now()); throw; }
}

void CConn::getUserPasswd(bool secure, std::string *user,
                          std::string *password)
{
    startup.pause(plc::StartupDeadline::Clock::now());
    try { dlg.getUserPasswd(secure, user, password);
#ifdef _WIN32
      if (persistentWindow) dlg.rememberAttempt(user,*password);
#endif
    }
    catch (...) { startup.resume(plc::StartupDeadline::Clock::now()); throw; }
    startup.resume(plc::StartupDeadline::Clock::now());
}

// initDone() is called when the serverInit message has been received.  At
// this point we create the desktop window and display it.  We also tell the
// server the pixel format and encodings to use and request the first update.
void CConn::initDone()
{
  // If using AutoSelect with old servers, start in FullColor
  // mode. See comment in autoSelectFormatAndEncoding. 
  if (server.beforeVersion(3, 8) && autoSelect)
    fullColour.setParam(true);

  if (persistentWindow) {
    // ServerInit follows successful security negotiation, never a rejected password.
    dlg.authenticationSucceeded();
    startup.start(plc::StartupDeadline::Phase::FirstFrame, plc::StartupDeadline::Clock::now());
    desktop = persistentWindow;
    desktop->attachConnection(server.width(), server.height(), this);
    desktop->setConnectionStage(3);
  } else {
    desktop = new DesktopWindow(server.width(), server.height(), this);
  }
  fullColourPF = desktop->getPreferredPF();

  // Force a switch to the format and encoding we'd like
  updateEncoding();
  updatePixelFormat();
}

void CConn::setExtendedDesktopSize(unsigned reason, unsigned result,
                                   int w, int h,
                                   const rfb::ScreenSet& layout)
{
  CConnection::setExtendedDesktopSize(reason, result, w, h, layout);

  if (reason == rfb::reasonClient)
    desktop->setDesktopSizeDone(result);
}

// setName() is called when the desktop name changes
void CConn::setName(const char* name)
{
  CConnection::setName(name);
  desktop->updateCaption();
}

// framebufferUpdateStart() is called at the beginning of an update.
// Here we try to send out a new framebuffer update request so that the
// next update can be sent out in parallel with us decoding the current
// one.
void CConn::framebufferUpdateStart()
{
  CConnection::framebufferUpdateStart();

  updateUsedH264 = false;
  updatePixels = 0;
  // For bandwidth estimate
  gettimeofday(&updateStartTime, nullptr);
  updateStartPos = sock->inStream().pos();

  // Update the screen prematurely for very slow updates
  Fl::add_timeout(1.0, handleUpdateTimeout, this);
}

// framebufferUpdateEnd() is called at the end of an update.
// For each rectangle, the FdInStream will have timed the speed
// of the connection, allowing us to select format and encoding
// appropriately, and then request another incremental update.
void CConn::framebufferUpdateEnd()
{
  unsigned long long elapsed, bps, weight;
  struct timeval now;

  CConnection::framebufferUpdateEnd();

  updateCount++;
  // Upstream flushes decoder workers before returning from framebufferUpdateEnd.
  // A successfully decoded H.264 rectangle is evidence of server support;
  // a preference list alone is not capability negotiation.
  if (persistentWindow && allowH264) {
    bool seen = codecPolicy.seenH264();
    codecPolicy.update(plc::CodecPolicy::Clock::now(), updatePixels,
                       uint64_t(server.width()) * server.height(), updateUsedH264);
    if (!seen && codecPolicy.seenH264()) plcEvent(plc::Event::H264Observed);
  }

  // Calculate bandwidth everything managed to maintain during this update
  gettimeofday(&now, nullptr);
  elapsed = (now.tv_sec - updateStartTime.tv_sec) * 1000000;
  elapsed += now.tv_usec - updateStartTime.tv_usec;
  if (elapsed == 0)
    elapsed = 1;
  bps = (unsigned long long)(sock->inStream().pos() -
                             updateStartPos) * 8 *
                            1000000 / elapsed;
  // Allow this update to influence things more the longer it took, to a
  // maximum of 20% of the new value.
  weight = elapsed * 1000 / bpsEstimateWindow;
  if (weight > 200000)
    weight = 200000;
  bpsEstimate = ((bpsEstimate * (1000000 - weight)) +
                 (bps * weight)) / 1000000;

  Fl::remove_timeout(handleUpdateTimeout, this);
  if (!firstCompleteFrame && persistentWindow && server.width() > 0 && server.height() > 0 &&
      core::Region(core::Rect(0, 0, server.width(), server.height()))
        .subtract(initialCoverage).is_empty()) {
    firstCompleteFrame = true;
    startup.stop();
    Fl::remove_timeout(checkStartupTimeout, this);
    plcEvent(plc::Event::FrameReady);
    if (persistentWindow)
      desktop->frameReady();
  }
  desktop->updateWindow();
  if (persistentWindow && firstCompleteFrame && !previewSaved && !should_disconnect())
    capturePreview();

  // Compute new settings based on updated bandwidth values
  if (autoSelect) {
    updateEncoding();
    updateQualityLevel();
    updatePixelFormat();
  }
}

void CConn::requestPreview()
{
  if (!readyForInput() || !persistentWindow) return;
  Fl::remove_timeout(savePreviewTimeout, this);
  previewPending = false;
  previewSaved = false;
  previewPNG.clear();
  refreshFramebuffer();
}

// Only sample after decoder.flush() at the end of a complete RFB update.
// The delayed timer writes the last valid captured PNG, never a partially decoded frame.
void CConn::capturePreview()
{
  if (plcPreviewPath.getValueStr().empty()) return;
  const auto now = std::chrono::steady_clock::now();
  if (previewPending && now - previewLastCapture < std::chrono::milliseconds(150)) return;
  auto* fb = getFramebuffer();
  if (!fb || fb->width() < 1 || fb->height() < 1 || fb->width() > 16384 || fb->height() > 16384) return;
  try {
    const int sw = fb->width(), sh = fb->height();
    const double scale = (std::min)(1.0, (std::min)(640.0 / sw, 480.0 / sh));
    const int w = (std::max)(1, static_cast<int>(sw * scale));
    const int h = (std::max)(1, static_cast<int>(sh * scale));
    std::vector<uint8_t> rgb(w*h*3), row(sw*3);
    for (int y=0; y<h; ++y) {
      int sy=y*sh/h, stride;
      const auto* pixels=fb->getBuffer(core::Rect(0,sy,sw,sy+1), &stride);
      fb->getPF().rgbFromBuffer(row.data(),pixels,sw);
      for (int x=0; x<w; ++x)
        std::copy_n(row.data()+(x*sw/w)*3,3,rgb.data()+(y*w+x)*3);
    }
    auto png=plc::encodePreview(rgb,w,h);
    previewLastCapture=now;
    if (png.empty()) return;
    previewPNG.swap(png);
    if (!previewPending) {
      previewPending=true;
      Fl::add_timeout(1.0,savePreviewTimeout,this);
    }
  } catch (const std::exception& e) { vlog.error("PLC preview: %s",e.what()); }
}

void CConn::savePreviewTimeout(void* data)
{
  auto* cc=static_cast<CConn*>(data);
  cc->previewPending=false;
  if (should_disconnect() || cc->previewSaved || cc->previewPNG.empty()) return;
  cc->previewSaved=plc::replacePreview(plcPreviewPath.getValueStr(),cc->previewPNG);
  if (!cc->previewSaved) vlog.error("PLC preview: could not replace PNG");
  cc->previewPNG.clear();
}

// The rest of the callbacks are fairly self-explanatory...

void CConn::bell()
{
  fl_beep();
}

bool CConn::dataRect(const core::Rect& r, int encoding)
{
  bool ret;

  if (encoding != rfb::encodingCopyRect)
    lastServerEncoding = encoding;

  if (persistentWindow && !allowH264 && encoding == rfb::encodingH264)
    throw rfb::protocol_error("Server used disabled H.264 encoding");
  ret = CConnection::dataRect(r, encoding);

  if (ret) {
    pixelCount += r.area();
    if (encoding != rfb::encodingCopyRect) updatePixels += r.area();
    if (encoding == rfb::encodingH264) updateUsedH264 = true;
    if (persistentWindow && !firstCompleteFrame && encoding != rfb::encodingCopyRect)
      initialCoverage.assign_union(core::Region(r));
  }

  return ret;
}

void CConn::setCursor(int width, int height, const core::Point& hotspot,
                      const uint8_t* data)
{
  CConnection::setCursor(width, height, hotspot, data);

  desktop->setCursor();
}

void CConn::setCursorPos(const core::Point& pos)
{
  if (readyForInput())
    desktop->setCursorPos(pos);
}

void CConn::setLEDState(unsigned int state)
{
  CConnection::setLEDState(state);

  desktop->setLEDState(state);
}

void CConn::handleClipboardRequest()
{
  desktop->handleClipboardRequest();
}

void CConn::handleClipboardAnnounce(bool available)
{
  desktop->handleClipboardAnnounce(available);
}

void CConn::handleClipboardData(const char* data)
{
  desktop->handleClipboardData(data);
}


////////////////////// Internal methods //////////////////////

void CConn::resizeFramebuffer()
{
  if (!firstCompleteFrame)
    initialCoverage.clear();
  if (previewPending) {
    Fl::remove_timeout(savePreviewTimeout, this);
    previewPending = false;
    previewPNG.clear();
  }
  desktop->resizeFramebuffer(server.width(), server.height());
}

void CConn::updateEncoding()
{
  int encNum;

  if (autoSelect)
    encNum = persistentWindow && allowH264 && codecPolicy.preferH264() &&
             rfb::Decoder::supported(rfb::encodingH264) ? rfb::encodingH264 : rfb::encodingTight;
  else
    encNum = rfb::encodingNum(::preferredEncoding.getValueStr().c_str());

  if (persistentWindow && !allowH264 && encNum == rfb::encodingH264)
    encNum = rfb::encodingTight;
  if (noJpeg && encNum == rfb::encodingJPEG) encNum=rfb::encodingTight;
  if (encNum != -1)
    setPreferredEncoding(encNum);
}

void CConn::updateCompressLevel()
{
  if (customCompressLevel)
    setCompressLevel(::compressLevel);
  else
    setCompressLevel(-1);
}

void CConn::updateQualityLevel()
{
  int newQualityLevel;

  if (!autoSelect)
    newQualityLevel = ::qualityLevel;
  else {
    // Above 16Mbps (i.e. LAN), we choose the second highest JPEG
    // quality, which should be perceptually lossless. If the bandwidth
    // is below that, we choose a more lossy JPEG quality.

    if (bpsEstimate > 16000000)
      newQualityLevel = 8;
    else
      newQualityLevel = 6;

    if (newQualityLevel != getQualityLevel()) {
      vlog.info(_("Throughput %d kbit/s - changing to quality %d"),
                (int)(bpsEstimate/1000), newQualityLevel);
    }
  }

  setQualityLevel(noJpeg ? -1 : newQualityLevel);
}

void CConn::updatePixelFormat()
{
  bool useFullColour;
  rfb::PixelFormat pf;

  if (server.beforeVersion(3, 8)) {
    // Xvnc from TightVNC 1.2.9 sends out FramebufferUpdates with
    // cursors "asynchronously". If this happens in the middle of a
    // pixel format change, the server will encode the cursor with
    // the old format, but the client will try to decode it
    // according to the new format. This will lead to a
    // crash. Therefore, we do not allow automatic format change for
    // old servers.
    return;
  }

  useFullColour = fullColour;

  // If the bandwidth drops below 256 Kbps, we switch to palette mode.
  if (autoSelect) {
    useFullColour = (persistentWindow && allowH264 && codecPolicy.preferH264() && rfb::Decoder::supported(rfb::encodingH264)) || (bpsEstimate > 256000);
    if (useFullColour != (server.pf() == fullColourPF)) {
      if (useFullColour)
        vlog.info(_("Throughput %d kbit/s - full color is now enabled"),
                  (int)(bpsEstimate/1000));
      else
        vlog.info(_("Throughput %d kbit/s - full color is now disabled"),
                  (int)(bpsEstimate/1000));
    }
  }

  if (useFullColour) {
    pf = fullColourPF;
  } else {
    if (lowColourLevel == 0)
      pf = verylowColourPF;
    else if (lowColourLevel == 1)
      pf = lowColourPF;
    else
      pf = mediumColourPF;
  }

  if (pf != server.pf()) {
    char str[256];
    pf.print(str, 256);
    vlog.info(_("Using pixel format %s"),str);
    setPF(pf);
  }
}

void CConn::handleOptions(void *data)
{
  CConn *self = (CConn*)data;

  self->updateEncoding();
  self->updateCompressLevel();
  self->updateQualityLevel();
  self->updatePixelFormat();
}

void CConn::handleUpdateTimeout(void *data)
{
  CConn *self = (CConn *)data;

  assert(self);

  self->desktop->updateWindow();

  Fl::repeat_timeout(1.0, handleUpdateTimeout, data);
}
