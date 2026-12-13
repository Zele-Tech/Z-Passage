#include "PlcToolbarPolicy.h"
#include <cassert>
#include <cstdio>
int main() {
  plc::ToolbarPolicy p;
  assert(!p.visible&&!p.pinned);
  p.tick(10,true,true,false,true); assert(!p.visible); // remote drag cannot reveal
  p.tick(20,true,true,false,false); assert(p.visible);
  p.tick(100,true,false,true,false); assert(p.visible);
  p.tick(1299,true,false,false,false); assert(p.visible);
  p.tick(1300,true,false,false,true); assert(p.visible); // local click cannot hide
  p.tick(1301,true,false,false,false); assert(!p.visible);
  p.toggle(2000); assert(p.visible);
  p.tick(3799,true,false,false,false); assert(p.visible);
  p.tick(3800,true,false,false,false); assert(!p.visible);
  p.toggle(4000); p.pinned=true;
  p.tick(9999,true,false,false,false); assert(p.visible);
  p.tick(10000,false,false,false,false); assert(!p.visible&&p.pinned);
  p.tick(10001,true,false,false,false); assert(p.visible);
  p.toggle(11000); assert(!p.visible&&!p.pinned&&p.suppressHover);
  p.tick(11001,true,true,false,false); assert(!p.visible);
  p.tick(11002,true,false,false,false); assert(!p.suppressHover);
  p.tick(11003,true,true,false,false); assert(p.visible);
  for(int dpi : {96,120,144,192}) {
    const auto wide=plc::toolbarGeometry(1920,1080,dpi);
    assert(wide.w==(336*dpi+48)/96 && wide.h==(40*dpi+48)/96);
    assert(wide.x==(1920-wide.w)/2);
    const auto narrow=plc::toolbarGeometry(160,30,dpi);
    assert(narrow.x==0 && narrow.w==160 && narrow.h==30);
    const auto empty=plc::toolbarGeometry(0,0,dpi);
    assert(empty.w==0 && empty.h==0);
  }
  std::puts("Floating toolbar policy: hidden default, hover, hold, F8, pin, focus and drag protection PASS");
}
