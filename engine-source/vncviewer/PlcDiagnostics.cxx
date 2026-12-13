// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// GPL-2.0-or-later
#include "PlcDiagnostics.h"
#include <cstdio>
#include <ctime>
#ifdef _WIN32
#include <windows.h>
#endif
namespace {
const char* code(plc::Event e) {
  using E = plc::Event;
  switch (e) {
    case E::Attempt: return "connect_attempt";
    case E::TcpConnected: return "tcp_connected";
    case E::TcpFailed: return "tcp_failed";
    case E::HandshakeTimeout: return "rfb_handshake_timeout";
    case E::FrameTimeout: return "first_frame_timeout";
    case E::FrameReady: return "frame_ready";
    case E::TransportLost: return "transport_lost";
    case E::AuthFailed: return "auth_failed";
    case E::AuthCancelled: return "auth_cancelled";
    case E::SessionFailed: return "session_failed";
    case E::H264Observed: return "h264_observed";
    case E::H264Disabled: return "h264_disabled_after_decode_error";
    case E::Closed: return "session_closed";
    case E::KeepaliveUnavailable: return "keepalive_unavailable";
    case E::LocalLinkLost: return "local_link_lost";
    case E::RetryPaused: return "retry_paused";
    case E::RetryResumed: return "retry_resumed";
    case E::RetryStopped: return "retry_stopped";
  }
  return "unknown";
}
FILE* openFile(const std::string& path, bool truncate) {
#ifdef _WIN32
  int n=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,path.c_str(),-1,nullptr,0);
  if(n<=0) return nullptr;
  std::wstring w(n,L'\0');
  if(!MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,path.c_str(),-1,&w[0],n)) return nullptr;
  return _wfopen(w.c_str(),truncate?L"wb":L"ab");
#else
  return fopen(path.c_str(),truncate?"wb":"ab");
#endif
}
}
namespace plc {
bool appendEvent(const std::string& path, Event event) {
  if(path.empty()) return false;
  FILE* f=openFile(path,false);
  if(!f) return false;
  // One writer per profile (session mutex). Bound disk usage to 256 KiB.
  if(fseek(f,0,SEEK_END)!=0) { fclose(f);return false; }
  long size=ftell(f);
  if(size<0) { fclose(f);return false; }
  if(size>=256*1024-128) {
    fclose(f);f=openFile(path,true);if(!f)return false;
  }
  const auto now=std::time(nullptr);
  std::tm utc={};
#ifdef _WIN32
  if(gmtime_s(&utc,&now)!=0) { fclose(f);return false; }
#else
  if(!gmtime_r(&now,&utc)) { fclose(f);return false; }
#endif
  char stamp[32]={};
  if(!std::strftime(stamp,sizeof(stamp),"%Y-%m-%dT%H:%M:%SZ",&utc)) { fclose(f);return false; }
  bool ok=std::fprintf(f,"%s %s\n",stamp,code(event))>0;
  if(fclose(f)!=0)ok=false;
  return ok;
}
}
