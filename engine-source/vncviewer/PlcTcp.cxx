// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// GPL-2.0-or-later
#include "PlcTcp.h"
#ifdef _WIN32
#include <winsock2.h>
#include <ws2tcpip.h>
#include <mstcpip.h>
#include <iphlpapi.h>
#include <vector>
#else
#include <sys/socket.h>
#include <sys/select.h>
#include <netdb.h>
#include <netinet/tcp.h>
#include <fcntl.h>
#include <unistd.h>
#include <cerrno>
#endif
#include <climits>
#include <cstring>
namespace {
#ifdef _WIN32
int lastError() { return WSAGetLastError(); }
void closeFd(int fd) { closesocket(fd); }
bool inProgress(int e) { return e == WSAEWOULDBLOCK || e == WSAEINPROGRESS; }
bool nonblock(int fd) { u_long one=1; return ioctlsocket(fd,FIONBIO,&one)==0; }
#else
int lastError() { return errno; }
void closeFd(int fd) { close(fd); }
bool inProgress(int e) { return e == EINPROGRESS || e == EWOULDBLOCK; }
bool nonblock(int fd) { int f=fcntl(fd,F_GETFL); return f>=0 && fcntl(fd,F_SETFL,f|O_NONBLOCK)==0 && fcntl(fd,F_SETFD,FD_CLOEXEC)==0; }
#endif
}
namespace plc {
LocalLink localLinkState(int fd) {
#ifdef _WIN32
  // Inspect the source address of THIS established TCP socket, not the
  // internet status or an unrelated Wi-Fi/Ethernet adapter. No new traffic.
  sockaddr_storage local = {};
  int len = sizeof(local);
  if (getsockname(fd, reinterpret_cast<sockaddr*>(&local), &len) != 0)
    return LocalLink::Unknown;
  if (local.ss_family != AF_INET && local.ss_family != AF_INET6)
    return LocalLink::Unknown;
  ULONG bytes = 15000;
  std::vector<unsigned char> buffer;
  ULONG result = ERROR_BUFFER_OVERFLOW;
  for (int i = 0; i < 3 && result == ERROR_BUFFER_OVERFLOW; ++i) {
    if (bytes == 0 || bytes > 1024 * 1024) return LocalLink::Unknown;
    buffer.resize(bytes);
    result = GetAdaptersAddresses(local.ss_family,
      GAA_FLAG_SKIP_ANYCAST | GAA_FLAG_SKIP_MULTICAST | GAA_FLAG_SKIP_DNS_SERVER,
      nullptr, reinterpret_cast<IP_ADAPTER_ADDRESSES*>(buffer.data()), &bytes);
  }
  if (result == ERROR_NO_DATA) return LocalLink::Down;
  if (result != NO_ERROR) return LocalLink::Unknown;
  for (auto* adapter = reinterpret_cast<IP_ADAPTER_ADDRESSES*>(buffer.data());
       adapter; adapter = adapter->Next) {
    if (adapter->OperStatus != IfOperStatusUp) continue;
    for (auto* addr = adapter->FirstUnicastAddress; addr; addr = addr->Next) {
      const sockaddr* sa = addr->Address.lpSockaddr;
      if (!sa || sa->sa_family != local.ss_family) continue;
      if (sa->sa_family == AF_INET && addr->Address.iSockaddrLength >= sizeof(sockaddr_in)) {
        auto* a = reinterpret_cast<const sockaddr_in*>(sa);
        auto* b = reinterpret_cast<const sockaddr_in*>(&local);
        if (a->sin_addr.s_addr == b->sin_addr.s_addr) return LocalLink::Up;
      } else if (sa->sa_family == AF_INET6 && addr->Address.iSockaddrLength >= sizeof(sockaddr_in6)) {
        auto* a = reinterpret_cast<const sockaddr_in6*>(sa);
        auto* b = reinterpret_cast<const sockaddr_in6*>(&local);
        if (memcmp(&a->sin6_addr, &b->sin6_addr, sizeof(in6_addr)) == 0 &&
            (!b->sin6_scope_id || b->sin6_scope_id == adapter->Ipv6IfIndex))
          return LocalLink::Up;
      }
    }
  }
  // Local source address no longer belongs to an operational interface.
  return LocalLink::Down;
#else
  (void)fd;
  return LocalLink::Unknown;
#endif
}
TcpAttempt::TcpAttempt(const std::string& ip, int port): fd(-1),status(Failed) {
  if(port<1 || port>65535) { message="Invalid PLC port"; return; }
  addrinfo hints={}; hints.ai_family=AF_UNSPEC; hints.ai_socktype=SOCK_STREAM; hints.ai_flags=AI_NUMERICHOST|AI_NUMERICSERV;
  addrinfo* ai=nullptr;
  if(getaddrinfo(ip.c_str(),std::to_string(port).c_str(),&hints,&ai)!=0) { message="Invalid numeric PLC IP"; return; }
#ifdef _WIN32
  SOCKET s=socket(ai->ai_family,ai->ai_socktype,ai->ai_protocol);
  if(s!=INVALID_SOCKET && s<=INT_MAX) fd=static_cast<int>(s);
  else if(s!=INVALID_SOCKET) closesocket(s);
#else
  fd=socket(ai->ai_family,ai->ai_socktype,ai->ai_protocol);
  if(fd>=FD_SETSIZE) {closeFd(fd);fd=-1;}
#endif
  if(fd<0 || !nonblock(fd)) { message="Cannot create nonblocking socket"; freeaddrinfo(ai); return; }
  int r=::connect(fd,ai->ai_addr,static_cast<socklen_t>(ai->ai_addrlen));
  int e=r==0?0:lastError(); freeaddrinfo(ai);
  if(r==0) status=Connected;
  else if(inProgress(e)) status=Pending;
  else message="TCP connect failed ("+std::to_string(e)+")";
}
TcpAttempt::~TcpAttempt(){ if(fd>=0) closeFd(fd); }
TcpAttempt::State TcpAttempt::poll(){
  if(status!=Pending) return status;
  fd_set w,x; FD_ZERO(&w);FD_ZERO(&x);FD_SET(fd,&w);FD_SET(fd,&x); timeval t={};
  int n=select(fd+1,nullptr,&w,&x,&t);
  if(n==0) return status;
  if(n<0) {
#ifndef _WIN32
    if(errno==EINTR) return status;
#endif
    status=Failed;message="TCP select failed";return status;
  }
  int e=0; socklen_t len=sizeof(e);
  if(getsockopt(fd,SOL_SOCKET,SO_ERROR,reinterpret_cast<char*>(&e),&len)!=0) e=lastError();
  if(e==0) status=Connected;
  else {status=Failed;message="TCP connect failed ("+std::to_string(e)+")";}
  return status;
}
bool TcpAttempt::enableKeepalive(){
  if(status!=Connected || fd<0) return false;
  int one=1;
  if(setsockopt(fd,SOL_SOCKET,SO_KEEPALIVE,reinterpret_cast<const char*>(&one),sizeof(one))!=0) return false;
#ifdef _WIN32
  tcp_keepalive values={1,5000,2000}; DWORD bytes=0;
  if (WSAIoctl(fd,SIO_KEEPALIVE_VALS,&values,sizeof(values),nullptr,0,&bytes,nullptr,nullptr)!=0)
    return false;
#ifdef TCP_KEEPCNT
  int count=3;
  if (setsockopt(fd,IPPROTO_TCP,TCP_KEEPCNT,reinterpret_cast<const char*>(&count),sizeof(count))!=0)
    return false; // keepalive still enabled; OS default retry count remains
#endif
  return true;
#elif defined(__linux__)
  int idle=5,interval=2,count=3;
  return setsockopt(fd,IPPROTO_TCP,TCP_KEEPIDLE,&idle,sizeof(idle))==0 &&
         setsockopt(fd,IPPROTO_TCP,TCP_KEEPINTVL,&interval,sizeof(interval))==0 &&
         setsockopt(fd,IPPROTO_TCP,TCP_KEEPCNT,&count,sizeof(count))==0;
#else
  return true;
#endif
}
int TcpAttempt::take(){ if(status!=Connected) return -1; int s=fd;fd=-1;status=Failed;return s; }
}
