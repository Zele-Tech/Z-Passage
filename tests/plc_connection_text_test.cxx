#include "PlcConnectionText.h"
#include <cassert>
#include <cstring>
#include <iostream>
int main() {
  using namespace plc;
  for (auto lang : {"hr","en","de","fr","es","pt","pl","sl","it","cs","tr","ru","nl","hu","zh-CN","zh-TW","ja","ko","he","ar","hi","vi","th","id"}) {
    assert(!*lossText(lang,LossReason::None));
    for(unsigned i=1;i<=static_cast<unsigned>(LossReason::Paused);++i)
      assert(*lossText(lang,static_cast<LossReason>(i)));
    for(unsigned i=0;i<=static_cast<unsigned>(ConnectionText::OpenSavedPlc);++i)
      assert(*connectionText(lang,static_cast<ConnectionText>(i)));
  }
  for(auto lang : {"zh-CN","zh-TW","ja","ko","he","ar","hi","vi","th","id"}) assert(std::string(connectionText(lang,ConnectionText::TcpTimeout))!=connectionText("en",ConnectionText::TcpTimeout));
  assert(std::string(lossText("hr",LossReason::LocalLink))=="Lokalno mrežno sučelje je nedostupno");
  assert(std::string(lossText("xx",LossReason::TcpTimeout))=="TCP connection timed out");
  assert(stageText(1)==ConnectionText::Tcp && stageText(2)==ConnectionText::Handshake && stageText(3)==ConnectionText::Frame);
  assert(failureTextKey("No matching security types")==ConnectionText::SecurityMismatch);
  assert(failureTextKey("Unknown 3.3 security type")==ConnectionText::SecurityMismatch);
  assert(failureTextKey("arbitrary remote message")==ConnectionText::ProtocolFailed);
  assert(std::string(connectionText("hr",failureTextKey("No matching security types"))).find("Provjerite")!=std::string::npos);
  std::cout<<"Connection labels, 24 languages, reason mapping and stage selection PASS\n";
}
