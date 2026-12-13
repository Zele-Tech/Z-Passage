#include "PlcMenuText.h"
#include <cassert>
#include <string>
#include <iostream>
int main(){ for(auto lang:{"en","hr","de","fr","es","pt","pl","sl","it","cs","tr","ru","nl","hu","zh-CN","zh-TW","ja","ko","he","ar","hi","vi","th","id"}) { auto t=plc::menuText(lang); assert(std::string(t.lang)==lang); assert(*t.view && *t.connection && *t.settings && *t.fit && *t.fullscreen && *t.refresh && *t.info && *t.close && *t.hmiSettings && *t.local && *t.error && *t.saved && *t.pin); } assert(std::string(plc::menuText("xx").lang)=="en"); std::cout << "24 languages and English fallback PASS\n"; }
