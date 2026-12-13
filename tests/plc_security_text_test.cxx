#include "PlcSecurityText.h"
#include <cassert>
#include <iostream>
#include <string>
int main() {
  using namespace plc;
  using S=SecurityText;
  const char* codes[]={"hr","en","de","fr","es","pt","pl","sl","it","cs","tr","ru","nl","hu","zh-CN","zh-TW","ja","ko","he","ar","hi","vi","th","id"};
  const char* titles[]={"Unknown certificate issuer","Certificate is not yet valid","Expired certificate","Insecure certificate algorithm","Certificate hostname mismatch"};
  const char* changed[]={"the new certificate has been signed by an unknown authority:","the new certificate is not yet valid:","the new certificate has expired:","the new certificate uses an insecure algorithm:","the specified hostname \"plc.example\" does not match the new certificate provided by the server:"};
  for(auto lang:codes) {
    for(unsigned i=0;i<=static_cast<unsigned>(S::Details);++i) assert(*securityText(lang,static_cast<S>(i)));
    for(unsigned i=0;i<5;++i) {
      auto reason=static_cast<S>(static_cast<unsigned>(S::UnknownIssuer)+i);
      std::string original="Original certificate data, hostname and key; Do you want to make an exception for this server?";
      auto first=securityPrompt(lang,titles[i],original.c_str());
      assert(first.recognized && first.original==original && first.summary.find(securityText(lang,reason))!=std::string::npos && first.summary.find(securityText(lang,S::Risk))!=std::string::npos);
      original=std::string("This host is previously known with a different certificate, and ")+changed[i]+"\n\nOriginal certificate data";
      auto second=securityPrompt(lang,"Unexpected server certificate",original.c_str());
      assert(second.recognized && second.original==original && second.summary.find(securityText(lang,S::Changed))!=std::string::npos && second.summary.find(securityText(lang,reason))!=std::string::npos);
    }
    auto fingerprint=securityPrompt(lang,"Server key fingerprint","Fingerprint: 00-11-22-33-44-55-66-77\nOriginal key details");
    assert(fingerprint.recognized && fingerprint.summary==securityText(lang,S::Fingerprint) && fingerprint.original.find("00-11-22-33-44-55-66-77")!=std::string::npos);
    auto unknown=securityPrompt(lang,"Unknown prompt","An original security explanation");
    assert(!unknown.recognized && unknown.original=="An original security explanation");
    assert(!securityPrompt(lang,"Unexpected server certificate","Unknown new format").recognized);
  }
  std::cout<<"Security prompts: 24 languages, 11 known prompt categories, original details retained PASS\n";
}
