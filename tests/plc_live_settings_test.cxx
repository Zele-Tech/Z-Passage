// SPDX-License-Identifier: GPL-2.0-or-later
#include "PlcLiveSettings.h"
#include "PlcRetryGate.h"
#include <cassert>
#include <iostream>
int main() {
  std::string snapshot="AlwaysCursor=1\nCursorType=System\nViewOnly=0\nAcceptClipboard=1\nSendClipboard=1\nAutoSelect=1\nPLCFitWindow=1\nPreferredEncoding=Tight\nFullColor=1\nLowColorLevel=2\nNoJPEG=0\nQualityLevel=8\nCustomCompressLevel=0\nCompressLevel=2\nEmulateMiddleButton=0\nFullscreenSystemKeys=1\nPointerEventInterval=17\nShortcutModifiers=Ctrl,Alt\nPLCAutoReconnect=1\nPLCRetrySeconds=2\nPLCRetryLimit=0\n";
  plc::LiveOptions original;
  assert(plc::parseLiveOptions(snapshot,original)); assert(original.size()==21);
  auto change=[&](std::string a,std::string b){ auto value=snapshot; value.replace(value.find(a),a.size(),b); return value; };
  for(auto v:{"0","1"}) { plc::LiveOptions out; assert(plc::parseLiveOptions(change("ViewOnly=0",std::string("ViewOnly=")+v),out)); assert(out.at("ViewOnly")==v); }
  for(auto v:{"Tight","JPEG","ZRLE","Hextile","H.264","Raw"}) { plc::LiveOptions out; assert(plc::parseLiveOptions(change("PreferredEncoding=Tight",std::string("PreferredEncoding=")+v),out)); }
  auto invalid=[&](std::string raw){ auto out=original; assert(!plc::parseLiveOptions(raw,out)); assert(out==original); };
  invalid("");invalid(snapshot.substr(0,snapshot.size()-1)); invalid(snapshot+"ViewOnly=1\n");invalid(snapshot+"SecurityTypes=None\n");invalid(snapshot+"PLCLiveSettingsPath=C:/a\n");invalid(change("ViewOnly=0","ViewOnly=2"));invalid(change("PointerEventInterval=17","PointerEventInterval=1001"));invalid(change("PLCRetrySeconds=2","PLCRetrySeconds=3"));invalid(change("PLCRetryLimit=0","PLCRetryLimit=15"));invalid(change("ShortcutModifiers=Ctrl,Alt","ShortcutModifiers=Ctrl,Ctrl"));invalid(change("ShortcutModifiers=Ctrl,Alt","ShortcutModifiers=Ctrl,"));invalid(change("PreferredEncoding=Tight","PreferredEncoding=Other"));invalid(change("QualityLevel=8","QualityLevel=-1"));invalid(change("CursorType=System","CursorType=Other"));invalid(change("ViewOnly=0\n",""));
  auto t=plc::RetryGate::Clock::now(); plc::RetryGate gate;gate.begin();gate.configure(false,5,10,t);assert(!gate.automatic());gate.failed(t);assert(gate.stopped());gate.configure(true,5,10,t);assert(!gate.stopped());assert(!gate.canAttempt(t));assert(gate.canAttempt(t+std::chrono::seconds(5)));
  std::cout<<"Live snapshot validation, atomic rejection and retry reconfiguration PASS\n";
}
