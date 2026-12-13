// SPDX-License-Identifier: GPL-2.0-or-later
#include "PlcScaling.h"
#include <cassert>
#include <iostream>
#include <vector>
#include <random>
#include <chrono>
struct Pixel { unsigned char rgbBlue,rgbGreen,rgbRed,rgbReserved; };
static bool operator==(Pixel a,Pixel b) {
  return a.rgbBlue==b.rgbBlue && a.rgbGreen==b.rgbGreen && a.rgbRed==b.rgbRed && a.rgbReserved==b.rgbReserved;
}
static Pixel gray(int value) { auto v=static_cast<unsigned char>(value); return {v,v,v,255}; }
static Pixel sample(std::mt19937& rng) {
  return {static_cast<unsigned char>(rng()),static_cast<unsigned char>(rng()),static_cast<unsigned char>(rng()),static_cast<unsigned char>(rng())};
}
int main() {
  using namespace plc;
  auto a=fitRect(800,480,1920,1080);
  assert(a.x==60 && a.y==0 && a.w==1800 && a.h==1080);
  auto b=fitRect(800,480,400,400);
  assert(b.x==0 && b.y==80 && b.w==400 && b.h==240);
  auto c=fitRect(800,480,800,480);
  assert(c.x==0 && c.y==0 && c.w==800 && c.h==480);
  assert(fitRect(0,480,800,480).w==0 && fitRect(800,480,0,0).w==0);
  assert(sourcePixel(-10,1600,800)==0 && sourcePixel(1605,1600,800)==799);
  assert(sourcePixel(0,800,800)==0 && sourcePixel(799,800,800)==799);
  for(int src: {1,3,17,800}) for(int dst: {1,2,5,19,400,600,800,1000,1200,1600}) {
    int previous=-1;
    for(int i=0;i<dst;++i) {
      const int p=sourcePixel(i,dst,src);
      assert(p>=previous && p>=0 && p<src);
      assert(p==std::min(src-1,int((int64_t(2)*i+1)*src/(2*int64_t(dst)))));
      previous=p;
    }
  }
  // Every pixel and every channel is kept at 1:1 (including the reserved byte).
  std::mt19937 rng(91);
  std::vector<Pixel> identity(17*21), copy(identity.size());
  for(auto& p:identity) p=sample(rng);
  scalePixels(identity.data(),17,21,copy.data(),17,17,21);
  assert(identity==copy);
  // Checkerboard cannot disappear or turn into black/white when reduced.
  Pixel checker[]={gray(0),gray(255),gray(255),gray(0)};
  Pixel one=gray(0); scalePixels(checker,2,2,&one,1,1,1);
  assert(one.rgbRed==128 && one.rgbGreen==128 && one.rgbBlue==128);
  // A thin line between sampled centres survives downsampling; true coverage.
  Pixel line[]={gray(0),gray(255),gray(0),gray(0)};
  Pixel half[2]; scalePixels(line,4,1,half,2,2,1);
  assert(half[0]==gray(128) && half[1]==gray(0));
  Pixel fraction[]={gray(0),gray(255),gray(0)};
  scalePixels(fraction,3,1,half,2,2,1);
  assert(half[0]==gray(85) && half[1]==gray(85));
  // Cubic edge is smooth, strictly monotone, no halos in flat regions.
  Pixel edge[]={gray(0),gray(0),gray(255),gray(255)};
  Pixel up[16]; scalePixels(edge,4,1,up,16,16,1);
  assert(up[0]==gray(0) && up[15]==gray(255));
  bool intermediate=false;
  for(int i=1;i<16;++i) { assert(up[i].rgbRed>=up[i-1].rgbRed); intermediate|=up[i].rgbRed>0 && up[i].rgbRed<255; }
  assert(intermediate && up[2]==gray(0) && up[13]==gray(255));
  int cases=0,damageCases=0;
  const Pixel sentinel={1,2,3,4};
  for(int sw: {1,3,17,80}) for(int sh: {1,7,21}) for(int dw: {1,2,5,19,160}) for(int dh: {1,4,13,42}) {
    const int stride=dw+4;
    std::vector<Pixel> in(sw*sh), full(dw*dh), out(stride*(dh+2),sentinel);
    const Pixel constant={31,75,159,217};
    std::fill(in.begin(),in.end(),constant);
    scalePixels(in.data(),sw,sh,full.data(),dw,dw,dh);
    for(const auto& p:full) assert(p==constant);
    for(auto& p:in) p=sample(rng);
    scalePixels(in.data(),sw,sh,full.data(),dw,dw,dh);
    // Independently recompute a subrectangle without writing to padding.
    const int x=dw/3,y=dh/3,rw=std::max(1,dw-x-1),rh=std::max(1,dh-y-1);
    scalePixels(in.data(),sw,sh,out.data()+stride+2,stride,dw,dh,x,y,rw,rh);
    for(int yy=0;yy<dh+2;++yy) for(int xx=0;xx<stride;++xx) {
      if(yy>=1 && yy<=rh && xx>=2 && xx<rw+2) assert(out[yy*stride+xx]==full[(y+yy-1)*dw+x+xx-2]);
      else assert(out[yy*stride+xx]==sentinel);
    }
    // For every edge and a middle point, damage bounds must cover every
    // affected output pixel. Repaint only that rectangle and compare full image.
    for(int sx: {0,sw/2,sw-1}) for(int sy: {0,sh/2,sh-1}) {
      auto changed=in; changed[sy*sw+sx]=sample(rng);
      auto patched=full; std::vector<Pixel> expected(dw*dh);
      auto r=scaledDamage(sx,sy,sx+1,sy+1,sw,sh,dw,dh);
      assert(r.x>=0 && r.y>=0 && r.w>0 && r.h>0 && r.x+r.w<=dw && r.y+r.h<=dh);
      scalePixels(changed.data(),sw,sh,patched.data()+r.y*dw+r.x,dw,dw,dh,r.x,r.y,r.w,r.h);
      scalePixels(changed.data(),sw,sh,expected.data(),dw,dw,dh);
      assert(patched==expected); ++damageCases;
    }
    ++cases;
  }
  Pixel untouched=sentinel;
  scalePixels(&one,1,1,&untouched,1,1,1,1,0,1,1);
  assert(untouched==sentinel);
  assert(scaledDamage(0,0,1,1,0,1,1,1).w==0);
  std::cout << "Local scaling: pixel identity, area coverage, clamped cubic, pointer geometry, " << cases
            << " clip/stride cases and " << damageCases << " incremental damage cases PASS\n";
  // Informational timings only; no hardware-dependent test threshold.
  std::vector<Pixel> src(800*480), dst(1600*960);
  for(auto& p:src) p=sample(rng);
  for(int percent: {50,75,100,125,150,200}) {
    const int w=800*percent/100,h=480*percent/100;
    auto begin=std::chrono::steady_clock::now();
    for(int i=0;i<5;++i) scalePixels(src.data(),800,480,dst.data(),w,w,h);
    auto elapsed=std::chrono::duration<double,std::milli>(std::chrono::steady_clock::now()-begin).count()/5;
    std::cout<<percent<<"% full frame: "<<elapsed<<" ms (informational)\n";
  }
}
