// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// Z-Passage extension, GPL-2.0-or-later. Kept separate from upstream RFB code.
#pragma once
#include <string>
namespace plc {
// Unknown is not proof of a broken link; TCP remains authoritative then.
enum class LocalLink { Up, Down, Unknown };
LocalLink localLinkState(int fd);
class LinkLossPolicy {
public:
  bool observe(LocalLink state) {
    if (state == LocalLink::Up) seenUp = true;
    if (!seenUp || state != LocalLink::Down) { consecutiveDown = 0; return false; }
    if (consecutiveDown < 2) ++consecutiveDown;
    return consecutiveDown >= 2;
  }
private:
  bool seenUp = false;
  unsigned consecutiveDown = 0;
};
// Numeric IP only; no blocking DNS. Caller polls at intervals from UI event loop.
class TcpAttempt {
public:
  TcpAttempt(const std::string& ip, int port);
  ~TcpAttempt();
  TcpAttempt(const TcpAttempt&) = delete;
  TcpAttempt& operator=(const TcpAttempt&) = delete;
  enum State { Pending, Connected, Failed };
  State poll();
  int take();
  bool enableKeepalive();
  const std::string& error() const { return message; }
private:
  int fd;
  State status;
  std::string message;
};
}
