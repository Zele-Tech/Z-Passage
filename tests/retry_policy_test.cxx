#include "PlcRetryGate.h"
#include "PlcRetryText.h"
#include "PlcRetryPresentation.h"
#include <cassert>
#include <iostream>
#include <cstring>
using plc::RetryGate;
using Sec=std::chrono::seconds;
using Ms=std::chrono::milliseconds;
int main(){
 auto t=RetryGate::Clock::now();
 for(int interval : {2,5,10}) for(int cap : {5,10,20}) {
  RetryGate g(true,interval,cap); assert(g.canAttempt(t)); g.begin(); assert(!g.canAttempt(t)); g.failed(t);
  for(int i=1;i<=cap;++i){
   assert(g.nextAttempt()==i && g.secondsLeft(t)==interval && g.fraction(t)==1.0);
   assert(!g.canAttempt(t+Sec(interval)-Ms(1)) && g.secondsLeft(t+Sec(interval)-Ms(1))==1);
   t+=Sec(interval); assert(g.canAttempt(t)); g.begin(); assert(g.attempts()==i && !g.canAttempt(t)); g.failed(t);
  }
  assert(g.stopped() && !g.canAttempt(t+Sec(86400))); g.now(t); assert(g.canAttempt(t)); g.begin(); assert(g.attempts()==1); g.succeeded(); assert(g.attempts()==0); g.failed(t); assert(g.nextAttempt()==1 && !g.stopped());
 }
 RetryGate pause(true,5,10); pause.begin(); pause.failed(t); assert(pause.toggle(t+Sec(2)));
 assert(pause.secondsLeft(t+Sec(86400))==3 && !pause.canAttempt(t+Sec(86400)));
 t+=Sec(86400); assert(!pause.toggle(t) && !pause.canAttempt(t+Sec(2)) && pause.canAttempt(t+Sec(3)));
 pause.now(t); assert(pause.canAttempt(t)); pause.begin(); pause.now(t); assert(!pause.canAttempt(t)); pause.failed(t); assert(pause.attempts()==1);
 RetryGate disabled(false,2,5); assert(disabled.canAttempt(t)); disabled.begin(); disabled.failed(t); assert(disabled.stopped() && !disabled.canAttempt(t+Sec(60))); disabled.now(t); assert(disabled.canAttempt(t)); disabled.begin(); disabled.failed(t); assert(disabled.stopped());
 RetryGate unlimited; unlimited.begin(); unlimited.failed(t); for(int i=0;i<1000;++i){ unlimited.now(t); assert(unlimited.canAttempt(t)); unlimited.begin(); unlimited.failed(t); } assert(!unlimited.stopped() && unlimited.attempts()==1000);
 RetryGate pausedActive; pausedActive.begin(); assert(pausedActive.toggle(t)); pausedActive.failed(t); assert(!pausedActive.canAttempt(t+Sec(24))); pausedActive.now(t); assert(pausedActive.canAttempt(t));
 // Visual quantization must not affect the scheduler or its exact deadlines.
 for (int interval : {2,5,10}) {
  RetryGate g(true,interval,5); g.begin(); g.failed(t);
  double last=1; int changes=0;
  for(int ms=0;ms<=interval*1000;++ms) {
   const auto now=t+Ms(ms);
   const double actual=g.fraction(now);
   const double painted=plc::retryPaintFraction(actual,interval);
   assert(painted>=0 && painted<=1 && painted<=last);
   assert(actual-painted <= 1.0/(interval*20)+1e-12);
   if(painted!=last) ++changes;
   last=painted;
   assert(g.canAttempt(now)==(ms==interval*1000));
  }
  assert(changes==interval*20 && last==0);
  assert(g.toggle(t+Ms(111)));
  assert(plc::retryPaintFraction(g.fraction(t+Ms(111)),interval)==plc::retryPaintFraction(g.fraction(t+Sec(99)),interval));
 }
 assert(plc::retryPaintFraction(-1,2)==0 && plc::retryPaintFraction(2,2)==1);
 std::cout<<"Retry presentation: bounded steps, monotonic ring, frozen pause, unchanged deadlines PASS\n";
 const char* languages[]={"hr","en","de","fr","es","pt","pl","sl","it","cs","tr","ru","nl","hu"};
 for(auto lang:languages) for(unsigned i=0;i<=static_cast<unsigned>(plc::RetryText::Seconds);++i) assert(std::strlen(plc::retryText(lang,static_cast<plc::RetryText>(i)))>0);
 assert(std::strcmp(plc::retryText("unknown",plc::RetryText::Now),"Connect now")==0);
 std::cout<<"Retry policy: all 9 interval/limit combinations, pause/resume, immediate retry, restart, reset, disabled, unlimited, 14 languages PASS\n";
}
