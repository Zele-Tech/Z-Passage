// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// 2026-12-09: area/cubic display resampling and conservative damage mapping.
#ifndef PLC_SCALING_H
#define PLC_SCALING_H
#include <algorithm>
#include <cstdint>
#include <cstddef>
#include <vector>
#include <cmath>
namespace plc {
struct FitRect { int x,y,w,h; };
inline FitRect fitRect(int fw,int fh,int ww,int wh) {
  if (fw<=0 || fh<=0 || ww<=0 || wh<=0) return {0,0,0,0};
  int dw,dh;
  if (int64_t(ww)*fh <= int64_t(wh)*fw) {
    dw=ww; dh=std::max(1,int(int64_t(ww)*fh/fw));
  } else {
    dh=wh; dw=std::max(1,int(int64_t(wh)*fw/fh));
  }
  return {(ww-dw)/2,(wh-dh)/2,dw,dh};
}
// The pointer transform is independent of the colour reconstruction filter.
// Both use the same pixel-centre coordinate convention.
inline int sourcePixel(int pos,int display,int source) {
  if (display<=0 || source<=0) return 0;
  pos=std::max(0,std::min(pos,display-1));
  if (display==source) return pos;
  return std::min(source-1,int((int64_t(pos)*2+1)*source/(int64_t(display)*2)));
}
// Map a half-open source damage interval to conservative destination bounds.
// Cubic support reaches two source pixels beyond the changed sample.
inline void damageAxis(int start,int end,int source,int display,int& first,int& last) {
  first=last=0;
  if (source<=0 || display<=0 || end<=start) return;
  start=std::max(0,std::min(source,start)); end=std::max(0,std::min(source,end));
  if (end<=start) return;
  const int halo=display>source ? 2 : 0;
  const int64_t lo=std::max<int64_t>(0,int64_t(start)-halo);
  const int64_t hi=std::min<int64_t>(source,int64_t(end)+halo);
  first=int(lo*display/source);
  last=int((hi*display+source-1)/source);
}
inline FitRect scaledDamage(int x0,int y0,int x1,int y1,int sw,int sh,int dw,int dh) {
  int l,r,t,b;
  damageAxis(x0,x1,sw,dw,l,r); damageAxis(y0,y1,sh,dh,t,b);
  return {l,t,r-l,b-t};
}
namespace scaling {
constexpr int Weight=65536;
struct Tap { int index,weight; };
struct Span { std::size_t begin,end; int lo,hi; };
struct Axis {
  std::vector<Tap> taps;
  std::vector<Span> spans;
  bool cubic;
  Axis(int src,int dst,int first,int count):cubic(dst>src) {
    spans.reserve(count);
    for(int j=first;j<first+count;++j) {
      Span span={taps.size(),0,0,0};
      if(dst==src) {
        taps.push_back({j,Weight});
      } else if(dst<src) {
        // Exact pixel footprint [j*src/dst, (j+1)*src/dst).
        // Quantize cumulative coverage, so integer weights always sum to 1.
        const int64_t left=int64_t(j)*src, right=int64_t(j+1)*src;
        const int begin=int(left/dst), end=int((right-1)/dst);
        int previous=0;
        for(int i=begin;i<=end;++i) {
          const int64_t covered=std::min(right,int64_t(i+1)*dst)-left;
          const int cumulative=int((covered*Weight+src/2)/src);
          if(cumulative!=previous) taps.push_back({i,cumulative-previous});
          previous=cumulative;
        }
      } else {
        // Catmull-Rom cubic at pixel centres. Edge samples are replicated.
        const double p=(double(j)+0.5)*src/dst-0.5;
        const int i=int(std::floor(p));
        const double t=p-i, t2=t*t, t3=t2*t;
        const double weights[4]={-0.5*t+t2-0.5*t3,1.0-2.5*t2+1.5*t3,
                                 0.5*t+2.0*t2-1.5*t3,-0.5*t2+0.5*t3};
        int total=0;
        for(int k=0;k<4;++k) {
          const int q=k==3 ? Weight-total : int(std::lround(weights[k]*Weight));
          taps.push_back({std::max(0,std::min(src-1,i+k-1)),q}); total+=q;
        }
        span.lo=std::max(0,std::min(src-1,i));
        span.hi=std::max(0,std::min(src-1,i+1));
      }
      span.end=taps.size(); spans.push_back(span);
    }
  }
};
struct Sum { int b,g,r,a; };
template<class Pixel> inline void add(Sum& s,const Pixel& p,int q) {
  s.b+=p.rgbBlue*q; s.g+=p.rgbGreen*q; s.r+=p.rgbRed*q; s.a+=p.rgbReserved*q;
}
inline unsigned char channel(int sum,int low=0,int high=255) {
  const int value=(sum+Weight/2)/Weight;
  return static_cast<unsigned char>(std::max(low,std::min(high,value)));
}
template<class Pixel> inline Pixel finish(const Sum& s,const Pixel* p=nullptr,const Pixel* q=nullptr) {
  Pixel out;
  if(p && q) {
    // Clamp the cubic to the two enclosing samples, suppressing halos around
    // high-contrast HMI labels and preserving flat colours.
    out.rgbBlue=channel(s.b,std::min(p->rgbBlue,q->rgbBlue),std::max(p->rgbBlue,q->rgbBlue));
    out.rgbGreen=channel(s.g,std::min(p->rgbGreen,q->rgbGreen),std::max(p->rgbGreen,q->rgbGreen));
    out.rgbRed=channel(s.r,std::min(p->rgbRed,q->rgbRed),std::max(p->rgbRed,q->rgbRed));
    out.rgbReserved=channel(s.a,std::min(p->rgbReserved,q->rgbReserved),std::max(p->rgbReserved,q->rgbReserved));
  } else {
    out.rgbBlue=channel(s.b); out.rgbGreen=channel(s.g); out.rgbRed=channel(s.r); out.rgbReserved=channel(s.a);
  }
  return out;
}
// Four reusable horizontal rows suffice for cubic and for the shared boundary
// between adjacent area footprints. No full-frame intermediate allocation.
template<class Pixel> class Rows {
  const Pixel* input;
  int sw,dw,left,rw;
  const Axis& axis;
  std::vector<Pixel> cache[4];
  int tags[4];
public:
  Rows(const Pixel* in,int sourceWidth,int destWidth,int x,int width,const Axis& ax):
    input(in),sw(sourceWidth),dw(destWidth),left(x),rw(width),axis(ax) {
    for(int k=0;k<4;++k) { tags[k]=-1; if(sw!=dw) cache[k].resize(rw); }
  }
  const Pixel* get(int y) {
    const Pixel* in=input+std::size_t(y)*sw;
    if(sw==dw) return in+left;
    const int k=y%4;
    if(tags[k]==y) return cache[k].data();
    Pixel* out=cache[k].data();
    for(int x=0;x<rw;++x) {
      const Span& span=axis.spans[x]; Sum s={0,0,0,0};
      for(std::size_t i=span.begin;i<span.end;++i) {
        const Tap& t=axis.taps[i]; add(s,in[t.index],t.weight);
      }
      out[x]=axis.cubic ? finish(s,in+span.lo,in+span.hi) : finish<Pixel>(s);
    }
    tags[k]=y; return out;
  }
};
} // namespace scaling
// Output points at the first pixel of a clipped destination rectangle, but
// sampling always uses the full display geometry. RGBQUAD-compatible pixels.
// Mixed axis scaling (including a 1-pixel dimension) is handled separately.
template<class Pixel>
inline void scalePixels(const Pixel* input,int sw,int sh,Pixel* output,int stride,
                        int dw,int dh,int left,int top,int rw,int rh) {
  if(!input || !output || sw<=0 || sh<=0 || dw<=0 || dh<=0 || left<0 || top<0 ||
     rw<=0 || rh<=0 || left>dw || top>dh || rw>dw-left || rh>dh-top || stride<rw) return;
  if(sw==dw && sh==dh) {
    for(int y=0;y<rh;++y) std::copy_n(input+std::size_t(top+y)*sw+left,rw,output+std::size_t(y)*stride);
    return;
  }
  using namespace scaling;
  const Axis horizontal(sw,dw,left,rw), vertical(sh,dh,top,rh);
  Rows<Pixel> rows(input,sw,dw,left,rw,horizontal);
  std::vector<Sum> sums(rw);
  for(int y=0;y<rh;++y) {
    Pixel* out=output+std::size_t(y)*stride;
    if(sh==dh) { std::copy_n(rows.get(top+y),rw,out); continue; }
    const Span& span=vertical.spans[y];
    std::fill(sums.begin(),sums.end(),Sum{0,0,0,0});
    for(std::size_t i=span.begin;i<span.end;++i) {
      const Tap& t=vertical.taps[i];
      const Pixel* in=rows.get(t.index);
      for(int x=0;x<rw;++x) add(sums[x],in[x],t.weight);
    }
    if(vertical.cubic) {
      const Pixel* a=rows.get(span.lo); const Pixel* b=rows.get(span.hi);
      for(int x=0;x<rw;++x) out[x]=finish(sums[x],a+x,b+x);
    } else {
      for(int x=0;x<rw;++x) out[x]=finish<Pixel>(sums[x]);
    }
  }
}
template<class Pixel>
inline void scalePixels(const Pixel* input,int sw,int sh,Pixel* output,int stride,int dw,int dh) {
  scalePixels(input,sw,sh,output,stride,dw,dh,0,0,dw,dh);
}
} // namespace plc
#endif
