// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// GPL-2.0-or-later. Conservative, per-session encoding preference only.
#pragma once
#include <chrono>
#include <cstdint>
namespace plc {
class CodecPolicy {
public:
  using Clock=std::chrono::steady_clock;
  // Server chooses an encoding from the advertised list, not a capability handshake.
  // Probe after 3 large, closely spaced updates; abandon after 3 non-H264
  // non-empty updates. A server already sending H264 is direct evidence of support.
  void update(Clock::time_point now, uint64_t pixels, uint64_t area, bool usedH264) {
    if(usedH264) { observed=true; probing=false; return; }
    if(observed || exhausted || !pixels || !area) return;
    if(probing) {
      if(++probeUpdates>=3) { probing=false; exhausted=true; }
      return;
    }
    if(pixels >= (area+1)/2) {
      streak = havePrevious && now-last <= std::chrono::milliseconds(500) ? streak+1 : 1;
      last=now;havePrevious=true;
      if(streak>=3) probing=true;
    } else { streak=0;havePrevious=false; }
  }
  bool preferH264() const { return observed || probing; }
  bool seenH264() const { return observed; }
private:
  bool observed=false, probing=false, exhausted=false, havePrevious=false;
  unsigned streak=0, probeUpdates=0;
  Clock::time_point last{};
};
}
