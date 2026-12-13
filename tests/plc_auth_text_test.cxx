#include "PlcAuthText.h"
#include <cassert>
#include <cstring>
#include <iostream>
int main() {
  for(auto lang : {"hr","en","de","fr","es","pt","pl","sl","it","cs","tr","ru","nl","hu","zh-CN","zh-TW","ja","ko","he","ar","hi","vi","th","id"})
    for(unsigned i=0;i<=static_cast<unsigned>(plc::AuthText::Edit);++i)
      assert(std::strlen(plc::authText(lang,static_cast<plc::AuthText>(i)))>0);
  for(auto lang : {"zh-CN","zh-TW","ja","ko","he","ar","hi","vi","th","id"}) assert(std::strcmp(plc::authText(lang,plc::AuthText::FailedTitle),plc::authText("en",plc::AuthText::FailedTitle))!=0);
  assert(std::strcmp(plc::authText("unknown",plc::AuthText::Save),plc::authText("en",plc::AuthText::Save))==0);
  std::cout << "PASS: 360 authentication labels and English fallback\n";
}
