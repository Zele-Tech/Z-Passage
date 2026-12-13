// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// GPL-2.0-or-later. Pure startup timing policy, independent of FLTK/RFB.
#pragma once
#include <chrono>
namespace plc {
class StartupDeadline {
public:
  using Clock=std::chrono::steady_clock;
  enum class Phase { None, Handshake, FirstFrame };
  void start(Phase p, Clock::time_point now) {
    phase=p; paused=false;
    until=now+std::chrono::seconds(p==Phase::Handshake?15:30);
  }
  void stop() { phase=Phase::None;paused=false; }
  void pause(Clock::time_point now) { if(phase!=Phase::None && !paused) { remaining=until-now;paused=true; } }
  void resume(Clock::time_point now) { if(paused) { until=now+remaining;paused=false; } }
  bool expired(Clock::time_point now) const { return phase!=Phase::None && !paused && now>=until; }
  Phase current() const { return phase; }
private:
  Phase phase=Phase::None;
  bool paused=false;
  Clock::time_point until{};
  Clock::duration remaining{};
};
}
