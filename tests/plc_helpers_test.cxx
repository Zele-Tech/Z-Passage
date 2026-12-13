// Standalone tests for PLC helpers; independent of FLTK/Pixman.
#include "PlcTcp.h"
#include "PlcPreview.h"
#include "PlcStartup.h"
#include "PlcRetryGate.h"
#include "PlcCodecPolicy.h"
#include "PlcDiagnostics.h"
#include <cassert>
#include <chrono>
#include <thread>
#include <fstream>
#include <iostream>
#include <iterator>
#include <sys/socket.h>
#include <netinet/in.h>
#include <unistd.h>
using namespace plc;
static TcpAttempt::State await(TcpAttempt& t) {
  auto stop=std::chrono::steady_clock::now()+std::chrono::seconds(2);
  auto state=t.poll();
  while(state==TcpAttempt::Pending && std::chrono::steady_clock::now()<stop){std::this_thread::sleep_for(std::chrono::milliseconds(5));state=t.poll();}
  return state;
}
int main(int argc,char** argv){
  assert(argc==2);
  LinkLossPolicy link;
  assert(!link.observe(LocalLink::Down)); assert(!link.observe(LocalLink::Down));
  assert(!link.observe(LocalLink::Up));
  assert(!link.observe(LocalLink::Down)); assert(!link.observe(LocalLink::Unknown));
  assert(!link.observe(LocalLink::Down)); assert(!link.observe(LocalLink::Up));
  assert(!link.observe(LocalLink::Down)); assert(link.observe(LocalLink::Down));
  assert(!link.observe(LocalLink::Up));
  std::cout<<"Local link policy: unobserved/unknown, transient down, confirmed down PASS\n";
  int listener=socket(AF_INET,SOCK_STREAM,0);assert(listener>=0);
  sockaddr_in a={};a.sin_family=AF_INET;a.sin_addr.s_addr=htonl(INADDR_LOOPBACK);assert(bind(listener,(sockaddr*)&a,sizeof(a))==0);
  socklen_t len=sizeof(a);assert(getsockname(listener,(sockaddr*)&a,&len)==0);int port=ntohs(a.sin_port);assert(listen(listener,8)==0);
  for(int i=0;i<20;i++){
    TcpAttempt t("127.0.0.1",port);assert(await(t)==TcpAttempt::Connected);assert(t.enableKeepalive());int c=t.take();assert(c>=0);int enabled=0; socklen_t optlen=sizeof(enabled); assert(getsockopt(c,SOL_SOCKET,SO_KEEPALIVE,&enabled,&optlen)==0 && enabled==1);assert(t.take()==-1);int s=accept(listener,nullptr,nullptr);assert(s>=0);close(c);close(s);
  }
  close(listener);
  TcpAttempt refused("127.0.0.1",port);assert(await(refused)==TcpAttempt::Failed);assert(refused.take()==-1);
  TcpAttempt invalid("not-an-ip.invalid",5900);assert(invalid.poll()==TcpAttempt::Failed);
  TcpAttempt badport("127.0.0.1",0);assert(badport.poll()==TcpAttempt::Failed);
  std::vector<uint8_t> first={255,0,0,0,255,0},second={0,0,255,255,255,0};
  auto one=encodePreview(first,2,1),two=encodePreview(second,2,1);
  assert(!one.empty()&&!two.empty()&&one!=two);assert(encodePreview({0,0,0},1,1).empty());assert(encodePreview({1},1,1).empty());assert(encodePreview({},641,480).empty());
  std::string path=argv[1];assert(replacePreview(path,one));assert(!replacePreview(path,{}));
  {std::ifstream f(path,std::ios::binary);std::vector<uint8_t> data((std::istreambuf_iterator<char>(f)),{});assert(data==one);}
  assert(replacePreview(path,two));
  {std::ifstream f(path,std::ios::binary);std::vector<uint8_t> data((std::istreambuf_iterator<char>(f)),{});assert(data==two);}
  using Phase=StartupDeadline::Phase; using Sec=std::chrono::seconds;
  StartupDeadline deadline; auto start=StartupDeadline::Clock::time_point{};
  assert(!deadline.expired(start+Sec(1000)));
  deadline.start(Phase::Handshake,start);
  assert(!deadline.expired(start+Sec(14)) && deadline.expired(start+Sec(15)));
  deadline.pause(start+Sec(5)); assert(!deadline.expired(start+Sec(1000)));
  deadline.resume(start+Sec(1000)); assert(!deadline.expired(start+Sec(1009)) && deadline.expired(start+Sec(1010)));
  deadline.start(Phase::FirstFrame,start+Sec(1010));
  assert(!deadline.expired(start+Sec(1039)) && deadline.expired(start+Sec(1040)));
  deadline.stop(); assert(!deadline.expired(start+Sec(2000)));
  RetryGate gate;
  assert(gate.canAttempt(start)); gate.begin();
  gate.failed(start); assert(!gate.canAttempt(start+Sec(1)) && gate.canAttempt(start+Sec(2)));
  assert(gate.toggle(start+Sec(1)) && gate.isPaused());
  assert(!gate.canAttempt(start+Sec(86400)) && gate.secondsLeft(start+Sec(86400))==1);
  assert(!gate.toggle(start+Sec(86400)) && gate.canAttempt(start+Sec(86401)));
  gate.now(start+Sec(86400)); assert(gate.canAttempt(start+Sec(86400)));
  std::cout<<"Retry gate: two seconds, indefinite pause, resume countdown, manual immediate PASS\n";
  CodecPolicy codec; using Ms=std::chrono::milliseconds;
  codec.update(start,100,100,false); codec.update(start+Sec(2),100,100,false);
  assert(!codec.preferH264());
  codec.update(start+Sec(2)+Ms(100),100,100,false);
  codec.update(start+Sec(2)+Ms(200),100,100,false); assert(codec.preferH264());
  for(int i=0;i<3;++i) codec.update(start+Sec(3)+Ms(i*100),100,100,false);
  assert(!codec.preferH264());
  codec.update(start+Sec(4),100,100,true); assert(codec.preferH264() && codec.seenH264());
  CodecPolicy staticHmi; for(int i=0;i<10;++i) staticHmi.update(start+Ms(i*100),1,100,false);
  assert(!staticHmi.preferH264());
  std::cout<<"Encoding policy: static HMI, motion probe, unsupported fallback, H264 observed PASS\n";
  std::string log=path+".log";
  assert(!appendEvent("",Event::Attempt));
  assert(appendEvent(log,Event::Attempt)); assert(appendEvent(log,Event::AuthFailed));
  assert(appendEvent(log,Event::RetryPaused)); assert(appendEvent(log,Event::RetryResumed));
  {std::ifstream f(log); std::string data((std::istreambuf_iterator<char>(f)),{}); assert(data.find(" connect_attempt\n")!=std::string::npos && data.find(" auth_failed\n")!=std::string::npos && data.find(" retry_paused\n")!=std::string::npos && data.find(" retry_resumed\n")!=std::string::npos);}
  {std::ofstream f(log,std::ios::binary|std::ios::trunc); f<<std::string(256*1024,'x');}
  assert(appendEvent(log,Event::FrameReady));
  {std::ifstream f(log,std::ios::binary); std::string data((std::istreambuf_iterator<char>(f)),{}); assert(data.size()<128 && data.find(" frame_ready\n")!=std::string::npos);}
  std::cout<<"Startup timing: handshake, first frame, paused prompt, stopped; bounded event log PASS\n";
  std::cout<<"TCP: 20 loopback connects, refusal, invalid IP, invalid port; PNG: encode, invalid/black reject, replace/preserve PASS\n";
}
