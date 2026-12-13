// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// GPL-2.0-or-later. Pure retry scheduling, independent of FLTK/RFB.
#pragma once
#include <chrono>
#include <algorithm>
#include <limits>
namespace plc {
class RetryGate {
public:
  using Clock = std::chrono::steady_clock;
  using Duration = Clock::duration;
  RetryGate(bool enabled=true, int seconds=2, int max=0)
    : enabled(enabled), interval(seconds==5 || seconds==10 ? seconds : 2),
      maximum(max==5 || max==10 || max==20 ? max : 0) {}
  void configure(bool automatic,int seconds,int max,Clock::time_point t) {
    enabled=automatic; interval=seconds==5||seconds==10?seconds:2; maximum=max==5||max==10||max==20?max:0;
    if(recovering&&!active) { frozen=std::chrono::seconds(interval); next=t+frozen; if(stopped()) paused=false; }
  }
  void begin() {
    if (recovering && used < (std::numeric_limits<int>::max)()) ++used;
    active=true; forced=false;
  }
  void succeeded() { used=0; recovering=false; active=false; paused=false; forced=false; }
  void failed(Clock::time_point now) {
    active=false; recovering=true; forced=false;
    next=now+std::chrono::seconds(interval);
    frozen=std::chrono::seconds(interval);
    if (stopped()) paused=false;
  }
  bool stopped() const { return recovering && !active && (!enabled || (maximum && used>=maximum)); }
  bool toggle(Clock::time_point now) {
    if (stopped() || !enabled) return false;
    if (paused) { paused=false; next=now+frozen; }
    else { frozen=remaining(now); paused=true; }
    return paused;
  }
  void now(Clock::time_point t) {
    if (active || !recovering) return;
    if (stopped()) used=0;
    paused=false; forced=true; next=t;
  }
  bool isPaused() const { return paused; }
  bool canAttempt(Clock::time_point now) const { return !active && !paused && (forced || !stopped()) && now>=next; }
  int attempts() const { return used; }
  int limit() const { return maximum; }
  int nextAttempt() const { return used==(std::numeric_limits<int>::max)() ? used : used+1; }
  bool automatic() const { return enabled; }
  Duration remaining(Clock::time_point now) const {
    if (paused) return frozen;
    return now>=next ? Duration::zero() : next-now;
  }
  int secondsLeft(Clock::time_point now) const {
    const double s=std::chrono::duration<double>(remaining(now)).count();
    const int whole=static_cast<int>(s); return whole+(s>whole ? 1 : 0);
  }
  double fraction(Clock::time_point now) const {
    return std::min(1.0,std::chrono::duration<double>(remaining(now)).count()/interval);
  }
private:
  bool enabled, recovering=false, active=false, paused=false, forced=false;
  int interval, maximum, used=0;
  Clock::time_point next=Clock::time_point::min();
  Duration frozen=Duration::zero();
};
}
