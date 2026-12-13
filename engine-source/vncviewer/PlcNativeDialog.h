// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// GPL-2.0-or-later. Windows-native dialogs for the dedicated PLC engine.
#pragma once
#include <windows.h>
#include <commctrl.h>
#include "PlcAuthText.h"
#include "PlcSecurityText.h"
#include <string>
namespace plc {
inline std::wstring dialogWide(const char* value) {
  if (!value) return {};
  int n=MultiByteToWideChar(CP_UTF8,0,value,-1,nullptr,0);
  if(n<=0) return {};
  std::wstring out(static_cast<size_t>(n),L'\0');
  if(!MultiByteToWideChar(CP_UTF8,0,value,-1,&out[0],n)) return {};
  out.resize(static_cast<size_t>(n-1));
  return out;
}
inline int nativeMessage(HWND owner,const char* title,const char* body,UINT flags) {
  std::wstring text=dialogWide(body), caption=dialogWide(title);
  if(caption.empty()) caption=L"Z-Passage HMI";
  if(text.empty()) return 0; // fail closed rather than show a blank trust prompt
  return MessageBoxW(owner,text.c_str(),caption.c_str(),flags);
}
// Return -1 only if the native task dialog is unavailable. No implicit acceptance.
inline int nativeSecurityConsent(HWND owner,const std::string& lang,const SecurityPrompt& prompt) {
  using S=SecurityText;
  using DialogProc=HRESULT (WINAPI*)(const TASKDIALOGCONFIG*,int*,int*,BOOL*);
  HMODULE module=GetModuleHandleW(L"comctl32.dll");
  auto proc=module?reinterpret_cast<DialogProc>(GetProcAddress(module,"TaskDialogIndirect")):nullptr;
  if(!proc || !prompt.recognized || prompt.original.empty())return -1;
  const auto heading=dialogWide(securityText(lang,S::Title));
  const auto content=dialogWide(prompt.summary.c_str());
  const auto details=dialogWide((std::string(securityText(lang,S::Details))+"\n\n"+prompt.original).c_str());
  const auto accept=dialogWide(securityText(lang,S::Accept));
  const auto reject=dialogWide(securityText(lang,S::Reject));
  if(heading.empty()||content.empty()||details.empty()||accept.empty()||reject.empty())return -1;
  const TASKDIALOG_BUTTON buttons[]={{100,reject.c_str()},{101,accept.c_str()}};
  TASKDIALOGCONFIG cfg={};cfg.cbSize=sizeof(cfg);cfg.hwndParent=owner;
  cfg.dwFlags=static_cast<TASKDIALOG_FLAGS>(TDF_ALLOW_DIALOG_CANCELLATION|TDF_EXPANDED_BY_DEFAULT);
  if(lang=="he"||lang=="ar")cfg.dwFlags=static_cast<TASKDIALOG_FLAGS>(cfg.dwFlags|TDF_RTL_LAYOUT);
  cfg.pszWindowTitle=L"Z-Passage HMI";cfg.pszMainInstruction=heading.c_str();cfg.pszContent=content.c_str();
  cfg.pszExpandedInformation=details.c_str();cfg.pszMainIcon=TD_WARNING_ICON;
  cfg.cButtons=2;cfg.pButtons=buttons;cfg.nDefaultButton=100;
  int selected=0;
  if(FAILED(proc(&cfg,&selected,nullptr,nullptr)))return -1;
  return selected==101?1:0;
}
// Return 0=cancel, 1=retry, 2=edit; -1 means native dialog unavailable.
// No server-controlled text or credential is passed to the dialog.
inline int nativeAuthFailure(HWND owner,const std::string& lang) {
  using A=AuthText;
  using DialogProc=HRESULT (WINAPI*)(const TASKDIALOGCONFIG*,int*,int*,BOOL*);
  HMODULE module=GetModuleHandleW(L"comctl32.dll");
  auto proc=module?reinterpret_cast<DialogProc>(GetProcAddress(module,"TaskDialogIndirect")):nullptr;
  if(!proc)return -1;
  const auto title=dialogWide(authText(lang,A::FailedTitle));
  const auto body=dialogWide(authText(lang,A::Failed));
  const auto cancel=dialogWide(authText(lang,A::Cancel));
  const auto retry=dialogWide(authText(lang,A::Retry));
  const auto edit=dialogWide(authText(lang,A::Edit));
  if(title.empty()||body.empty()||cancel.empty()||retry.empty()||edit.empty())return -1;
  const TASKDIALOG_BUTTON buttons[]={{100,cancel.c_str()},{101,retry.c_str()},{102,edit.c_str()}};
  TASKDIALOGCONFIG cfg={};cfg.cbSize=sizeof(cfg);cfg.hwndParent=owner;
  cfg.dwFlags=static_cast<TASKDIALOG_FLAGS>(TDF_ALLOW_DIALOG_CANCELLATION|TDF_POSITION_RELATIVE_TO_WINDOW);
  if(lang=="he"||lang=="ar")cfg.dwFlags=static_cast<TASKDIALOG_FLAGS>(cfg.dwFlags|TDF_RTL_LAYOUT);
  cfg.pszWindowTitle=L"Z-Passage HMI";cfg.pszMainInstruction=title.c_str();cfg.pszContent=body.c_str();
  cfg.pszMainIcon=TD_WARNING_ICON;cfg.cButtons=3;cfg.pButtons=buttons;cfg.nDefaultButton=100;
  int selected=0;
  if(FAILED(proc(&cfg,&selected,nullptr,nullptr)))return -1;
  return selected==101?1:selected==102?2:0;
}
}
