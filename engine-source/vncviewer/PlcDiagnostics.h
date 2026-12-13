// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// Z-Passage extension, GPL-2.0-or-later.
#pragma once
#include <string>
namespace plc {
// Only fixed event codes: never log credentials, raw server text or framebuffer data.
enum class Event { Attempt, TcpConnected, TcpFailed, HandshakeTimeout, FrameTimeout,
                   FrameReady, TransportLost, AuthFailed, AuthCancelled, SessionFailed,
                   H264Observed, H264Disabled, Closed, KeepaliveUnavailable, LocalLinkLost, RetryPaused, RetryResumed, RetryStopped };
bool appendEvent(const std::string& path, Event event);
}
