#include "PlcRetryText.h"
#include <cassert>
#include <iostream>
int main(){
  using namespace plc;
  for(auto lang : {"hr","en","de","fr","es","pt","pl","sl","it","cs","tr","ru","nl","hu","zh-CN","zh-TW","ja","ko","he","ar","hi","vi","th","id"})
    for(unsigned i=0;i<=static_cast<unsigned>(RetryText::Seconds);++i) assert(*retryText(lang,static_cast<RetryText>(i)));
  for(auto lang : {"zh-CN","zh-TW","ja","ko","he","ar","hi","vi","th","id"}) assert(std::string(retryText(lang,RetryText::Connecting))!=retryText("en",RetryText::Connecting));
  assert(std::string(retryText("unknown",RetryText::Lost))==retryText("en",RetryText::Lost));
  std::cout<<"PASS: 336 retry labels and English fallback\n";
}
