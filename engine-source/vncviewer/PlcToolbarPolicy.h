// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// Local overlay state, independent of RFB. Monotonic time in milliseconds.
#ifndef PLC_TOOLBAR_POLICY_H
#define PLC_TOOLBAR_POLICY_H
#include <cstdint>
#include <algorithm>
namespace plc {
struct ToolbarGeometry { int x,w,h; };
inline ToolbarGeometry toolbarGeometry(int width,int height,int dpi) {
  // DPI math mirrors MulDiv's nearest integer rounding at positive sizes.
  const int w=(std::max)(0,(std::min)(width,(336*dpi+48)/96));
  const int h=(std::max)(0,(std::min)(height,(40*dpi+48)/96));
  return {(std::max)(0,(width-w)/2),w,h};
}
struct ToolbarPolicy {
  bool visible=false,pinned=false,suppressHover=false;
  std::uint64_t deadline=0;
  void interact(std::uint64_t now) { deadline=now+1200; }
  void toggle(std::uint64_t now) {
    if(visible) { visible=false; pinned=false; suppressHover=true; }
    else { visible=true; suppressHover=false; deadline=now+1800; }
  }
  void tick(std::uint64_t now,bool active,bool hot,bool inside,bool buttons) {
    if(buttons) return; // Never show/hide over an active remote drag or local click.
    if(!active) { visible=false; return; }
    if(!hot) suppressHover=false;
    if(pinned) { visible=true; return; }
    if(!visible) { if(hot&&!suppressHover) { visible=true; interact(now); } return; }
    if(inside) interact(now);
    else if(now>=deadline) visible=false;
  }
};
}
#endif
