// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// GPL-2.0-or-later
#include "PlcPreview.h"
#include <zlib.h>
#include <algorithm>
#include <cstdio>
#ifdef _WIN32
#include <windows.h>
#else
#include <unistd.h>
#endif
namespace {
void be32(std::vector<uint8_t>& v, uint32_t n) { for(int i=24;i>=0;i-=8) v.push_back((n>>i)&255); }
void chunk(std::vector<uint8_t>& out,const char* type,const std::vector<uint8_t>& data){
  be32(out,data.size());size_t pos=out.size();out.insert(out.end(),type,type+4);out.insert(out.end(),data.begin(),data.end());be32(out,crc32(0,out.data()+pos,out.size()-pos));
}
#ifdef _WIN32
std::wstring wide(const std::string& s){ int n=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,s.c_str(),-1,nullptr,0); if(n<=0)return {};std::wstring w(n,L'\0');MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,s.c_str(),-1,&w[0],n);w.resize(n-1);return w; }
#endif
}
namespace plc {
std::vector<uint8_t> encodePreview(const std::vector<uint8_t>& rgb,unsigned w,unsigned h){
  if(!w||!h||w>640||h>480||rgb.size()!=size_t(w)*h*3||std::none_of(rgb.begin(),rgb.end(),[](uint8_t n){return n!=0;}))return {};
  std::vector<uint8_t> raw; raw.reserve((w*3+1)*h);
  for(unsigned y=0;y<h;y++){raw.push_back(0);raw.insert(raw.end(),rgb.begin()+y*w*3,rgb.begin()+(y+1)*w*3);}
  uLongf len=compressBound(raw.size());std::vector<uint8_t> zipped(len);
  if(compress2(zipped.data(),&len,raw.data(),raw.size(),Z_BEST_SPEED)!=Z_OK)return {};
  zipped.resize(len);std::vector<uint8_t> out={137,80,78,71,13,10,26,10},header;be32(header,w);be32(header,h);header.insert(header.end(),{8,2,0,0,0});chunk(out,"IHDR",header);chunk(out,"IDAT",zipped);chunk(out,"IEND",{});return out;
}
bool replacePreview(const std::string& path,const std::vector<uint8_t>& png){
  if(path.empty()||png.empty())return false;
#ifdef _WIN32
  auto dest=wide(path); if(dest.empty())return false; auto tmp=dest+L".pending-"+std::to_wstring(GetCurrentProcessId());
  FILE* f=_wfopen(tmp.c_str(),L"wb");if(!f)return false;
#else
  auto tmp=path+".pending-XXXXXX";int fd=mkstemp(&tmp[0]);if(fd<0)return false;FILE* f=fdopen(fd,"wb");if(!f){close(fd);unlink(tmp.c_str());return false;}
#endif
  bool ok=fwrite(png.data(),1,png.size(),f)==png.size();if(fflush(f)!=0)ok=false;
#ifdef _WIN32
  if(fclose(f)!=0)ok=false;
  if(ok)ok=MoveFileExW(tmp.c_str(),dest.c_str(),MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH)!=0;
  if(!ok)DeleteFileW(tmp.c_str());
#else
  if(fsync(fileno(f))!=0)ok=false;
  if(fclose(f)!=0)ok=false;
  if(ok)ok=rename(tmp.c_str(),path.c_str())==0;
  if(!ok)unlink(tmp.c_str());
#endif
  return ok;
}
}
