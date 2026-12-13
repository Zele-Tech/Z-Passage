// SPDX-License-Identifier: GPL-2.0-or-later
#pragma once
#ifdef WIN32
#include <windows.h>
#include <dwmapi.h>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>

namespace plc {
inline std::string appearanceValue(const wchar_t* name) {
  wchar_t local[MAX_PATH];
  DWORD length=GetEnvironmentVariableW(L"LOCALAPPDATA",local,MAX_PATH);
  if(!length || length>=MAX_PATH) return {};
  auto path=std::wstring(local)+L"\\Zele-Tech\\Z-Passage\\"+name;
  FILE* file=_wfopen(path.c_str(),L"rb");
  if(!file) return {};
  char value[8]={};
  const auto count=fread(value,1,sizeof(value)-1,file);
  fclose(file);
  return count<sizeof(value)-1 ? std::string(value,count) : std::string();
}

inline bool darkAppearance(const std::string& fallback) {
  static ULONGLONG lastRead=0;
  static std::string savedTheme;
  const auto now=GetTickCount64();
  if (!lastRead || now-lastRead>=500) {
    lastRead=now;
    savedTheme=appearanceValue(L"theme-v1.txt");
  }
  const auto& theme=(savedTheme=="dark"||savedTheme=="light"||savedTheme=="system") ? savedTheme : fallback;
  DWORD light=1,size=sizeof(light);
  if (theme=="system")
    RegGetValueW(HKEY_CURRENT_USER,L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",L"AppsUseLightTheme",RRF_RT_REG_DWORD,nullptr,&light,&size);
  return theme=="dark" || (theme=="system" && light==0);
}

inline COLORREF appearanceAccent() {
  static ULONGLONG lastRead=0;
  static std::string savedAccent;
  const auto now=GetTickCount64();
  if (!lastRead || now-lastRead>=500) {
    lastRead=now;
    savedAccent=appearanceValue(L"accent-v1.txt");
  }
  if(savedAccent.size()==6 && savedAccent.find_first_not_of("0123456789abcdefABCDEF")==std::string::npos) {
    unsigned long rgb=std::strtoul(savedAccent.c_str(),nullptr,16);
    return RGB((rgb>>16)&255,(rgb>>8)&255,rgb&255);
  }
  DWORD color=0;
  BOOL opaque=FALSE;
  if(SUCCEEDED(DwmGetColorizationColor(&color,&opaque)))
    return RGB((color>>16)&255,(color>>8)&255,color&255);
  return GetSysColor(COLOR_HIGHLIGHT);
}

inline COLORREF appearanceAccentText(COLORREF color) {
  auto linear=[](BYTE component) {
    const double value=component/255.0;
    return value<=0.04045 ? value/12.92 : std::pow((value+0.055)/1.055,2.4);
  };
  const double luminance=0.2126*linear(GetRValue(color))+
                         0.7152*linear(GetGValue(color))+
                         0.0722*linear(GetBValue(color));
  return luminance>=0.1791287847 ? RGB(0,0,0) : RGB(255,255,255);
}
}
#endif
