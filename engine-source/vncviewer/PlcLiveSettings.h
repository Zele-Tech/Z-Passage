// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026).
#pragma once
#include <map>
#include <string>
#include <sstream>
#include <set>
namespace plc {
using LiveOptions=std::map<std::string,std::string>;
inline bool parseLiveOptions(const std::string& raw,LiveOptions& result) {
  static const std::set<std::string> bools={"AlwaysCursor","ViewOnly","AcceptClipboard","SendClipboard","AutoSelect","PLCFitWindow","FullColor","NoJPEG","CustomCompressLevel","EmulateMiddleButton","FullscreenSystemKeys","PLCAutoReconnect"};
  static const std::map<std::string,std::pair<int,int>> nums={{"LowColorLevel",{0,2}},{"QualityLevel",{0,9}},{"CompressLevel",{0,9}},{"PointerEventInterval",{0,1000}},{"PLCRetrySeconds",{2,10}},{"PLCRetryLimit",{0,20}}};
  if(raw.empty()||raw.size()>4096||raw.back()!='\n') return false;
  LiveOptions parsed; std::istringstream in(raw); std::string line;
  while(std::getline(in,line)) {
    const auto split=line.find('='); if(split==std::string::npos) return false;
    const auto key=line.substr(0,split),v=line.substr(split+1);
    if(parsed.count(key)) return false;
    if(bools.count(key)) { if(v!="0"&&v!="1") return false; }
    else if(nums.count(key)) {
      if(v.empty()||v.size()>4||v.find_first_not_of("0123456789")!=std::string::npos) return false;
      int n=std::stoi(v); auto range=nums.at(key); if(n<range.first||n>range.second) return false;
      if(key=="PLCRetrySeconds"&&n!=2&&n!=5&&n!=10) return false;
      if(key=="PLCRetryLimit"&&n!=0&&n!=5&&n!=10&&n!=20) return false;
    } else if(key=="CursorType") { if(v!="Dot"&&v!="System") return false; }
    else if(key=="PreferredEncoding") { if(v!="Tight"&&v!="JPEG"&&v!="ZRLE"&&v!="Hextile"&&v!="H.264"&&v!="Raw") return false; }
    else if(key=="ShortcutModifiers") {
      std::istringstream items(v); std::string item; std::set<std::string> seen;
      while(std::getline(items,item,',')) if((item!="Ctrl"&&item!="Shift"&&item!="Alt"&&item!="Super")||!seen.insert(item).second) return false;
      if(seen.empty()||v.back()==',') return false;
    } else return false;
    parsed.emplace(key,v);
  }
  if(parsed.size()!=bools.size()+nums.size()+3) return false;
  result.swap(parsed); return true;
}
}
