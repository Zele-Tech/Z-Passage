// Isolated raster test; not a Windows/FLTK GUI test.
#include "PlcReconnectPaint.h"
#include <cassert>
#include <cstdio>
using namespace plc;
static int red(const std::vector<unsigned char>& p,int w,int x,int y) { return p[(y*w+x)*3]; }
int main() {
  const RetryRgb bg={0,0,0}, track={64,64,64}, accent={240,240,240};
  for(int d : {12,25,64,100,150,200}) {
    const int t=std::max(2,d/10), c=d/2, r=t/2;
    auto empty=retryRing(d,t,0,bg,track,accent);
    auto quarter=retryRing(d,t,.25,bg,track,accent);
    auto half=retryRing(d,t,.5,bg,track,accent);
    auto full=retryRing(d,t,1,bg,track,accent);
    assert(full.size()==static_cast<size_t>(d*d*3));
    assert(red(full,d,c,c)==0);
    assert(red(empty,d,c,r)==64);
    assert(red(full,d,c,r)==240);
    assert(red(quarter,d,r,c-1)>64);
    assert(red(quarter,d,d-1-r,c)<=64);
    assert(red(half,d,r,c)==240);
    assert(red(half,d,d-1-r,c)==64);
    bool aa=false; for(size_t i=0;i<full.size();i+=3) if(full[i]>0 && full[i]<240) aa=true;
    assert(aa);
    for(double f : {0.0,.01,.25,.5,.75,.99,1.0}) {
      auto p=retryRing(d,t,f,bg,track,accent);
      for(size_t i=0;i<p.size();i+=3) assert(p[i]>=empty[i] && p[i]<=full[i]);
    }
  }
  auto normal=retryButtonFace(200,40,bg,track,accent,false);
  auto focus=retryButtonFace(200,40,bg,track,accent,true);
  assert(red(normal,200,0,0)==0);
  assert(red(normal,200,100,20)==64);
  assert(red(normal,200,100,1)==64);
  assert(red(focus,200,100,1)==240);
  assert(red(focus,200,100,20)==64);
  for(int w : {1,2,6,12,200,340}) assert(retryButtonFace(w,40,bg,track,accent,true).size()==static_cast<size_t>(w*40*3));
  assert(retryRing(0,2,1,bg,track,accent).empty());
  assert(retryButtonFace(0,40,bg,track,accent,true).empty());
  puts("Reconnect raster coverage, sweep, thickness, focus border and small sizes PASS");
}
