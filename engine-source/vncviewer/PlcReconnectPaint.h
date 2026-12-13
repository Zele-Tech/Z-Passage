// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// GPL-2.0-or-later. Local reconnect presentation; no FLTK or network dependency.
#pragma once
#include <algorithm>
#include <cmath>
#include <vector>

namespace plc {
struct RetryRgb { unsigned char r,g,b; };
inline RetryRgb retryBlend(RetryRgb a, RetryRgb b, int n, int total)
{
  return {static_cast<unsigned char>((a.r*(total-n)+b.r*n+total/2)/total),
          static_cast<unsigned char>((a.g*(total-n)+b.g*n+total/2)/total),
          static_cast<unsigned char>((a.b*(total-n)+b.b*n+total/2)/total)};
}
inline void retryPixel(std::vector<unsigned char>& pixels, size_t i, RetryRgb c)
{ pixels[i]=c.r; pixels[i+1]=c.g; pixels[i+2]=c.b; }

// 4x4 subpixel coverage, rendered at the actual FLTK drawing size. The
// countdown starts at 12 o'clock and extends counterclockwise, as before.
inline std::vector<unsigned char> retryRing(int diameter, int thickness, double fraction,
    RetryRgb bg, RetryRgb track, RetryRgb accent)
{
  if (diameter <= 0 || diameter > 1024) return {};
  const double outer=diameter/2.0;
  const double inner=std::max(0.0,outer-std::max(1,thickness));
  fraction=!(fraction>0) ? 0 : std::min(1.0,fraction);
  const double angle=fraction*6.2831853071795864769;
  const double endU=std::sin(angle), endV=std::cos(angle);
  std::vector<unsigned char> pixels(static_cast<size_t>(diameter)*diameter*3);
  for(int y=0;y<diameter;++y) for(int x=0;x<diameter;++x) {
    int ring=0, active=0;
    for(int sy=0;sy<4;++sy) for(int sx=0;sx<4;++sx) {
      const double u=outer-(x+(sx+0.5)/4), v=outer-(y+(sy+0.5)/4);
      const double r2=u*u+v*v;
      if(r2<inner*inner || r2>outer*outer) continue;
      ++ring;
      const bool first=u>=0, last=u*endV-v*endU<=0;
      if(fraction>=1 || (fraction>0 && (fraction<=0.5 ? first&&last : first||last))) ++active;
    }
    RetryRgb color=ring ? retryBlend(bg,retryBlend(track,accent,active,ring),ring,16) : bg;
    retryPixel(pixels,(static_cast<size_t>(y)*diameter+x)*3,color);
  }
  return pixels;
}

inline bool retryInsideRounded(double x,double y,double w,double h,double radius)
{
  if(x<0 || y<0 || x>=w || y>=h) return false;
  radius=std::max(0.0,std::min(radius,std::min(w,h)/2));
  const double dx=std::max(0.0,std::max(radius-x,x-(w-radius)));
  const double dy=std::max(0.0,std::max(radius-y,y-(h-radius)));
  return dx*dx+dy*dy<=radius*radius;
}
inline std::vector<unsigned char> retryButtonFace(int w,int h,RetryRgb bg,RetryRgb fill,RetryRgb border,bool focus)
{
  if(w<=0 || h<=0 || w>1024 || h>256) return {};
  const double radius=6;
  const int inset=focus ? 2 : 1;
  std::vector<unsigned char> pixels(static_cast<size_t>(w)*h*3);
  for(int y=0;y<h;++y) for(int x=0;x<w;++x) {
    int outer=0, inner=0;
    for(int sy=0;sy<4;++sy) for(int sx=0;sx<4;++sx) {
      const double px=x+(sx+0.5)/4, py=y+(sy+0.5)/4;
      if(!retryInsideRounded(px,py,w,h,radius)) continue;
      ++outer;
      if(retryInsideRounded(px-inset,py-inset,w-2*inset,h-2*inset,radius-inset)) ++inner;
    }
    const RetryRgb color=outer ? retryBlend(bg,retryBlend(border,fill,inner,outer),outer,16) : bg;
    retryPixel(pixels,(static_cast<size_t>(y)*w+x)*3,color);
  }
  return pixels;
}
}
