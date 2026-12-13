// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// GPL-2.0-or-later. DPAPI ciphertext handoff to the WinUI profile store.
#pragma once
#include <windows.h>
#include <wincrypt.h>
#include <string>
#include "parameters.h"
namespace plc {
inline std::wstring authWide(const std::string& value) {
  if(value.empty()) return {};
  const int n=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,value.data(),static_cast<int>(value.size()),nullptr,0);
  if(n<=0) return {};
  std::wstring wide(n,L'\0');
  if(!MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,value.data(),static_cast<int>(value.size()),&wide[0],n)) return {};
  return wide;
}
inline void erasePassword(std::string& value) {
  if(!value.empty()) SecureZeroMemory(&value[0],value.size());
  value.clear();
}
inline bool saveAuthenticatedPassword(const std::string& password,bool replaceExisting=false) {
  const auto id=plcProfileId.getValueStr();
  const auto endpoint=plcCredentialTarget.getValueStr();
  if(id.size()!=32 || id.find_first_not_of("0123456789abcdef")!=std::string::npos ||
      endpoint.empty() || endpoint.find_first_not_of("0123456789abcdefABCDEF:.[]%")!=std::string::npos ||
      password.empty() || password.size()>4096) return false;
  const auto secret=authWide(plcProtectedPasswordPath.getValueStr());
  if(secret.size()<4 || secret.substr(secret.size()-4)!=L".bin") return false;
  wchar_t module[32768]; DWORD n=GetModuleFileNameW(nullptr,module,32768);
  if(!n || n>=32768) return false;
  std::wstring exe(module,n);
  auto slash=exe.find_last_of(L"\\/"); if(slash==std::wstring::npos) return false;
  exe.resize(slash); slash=exe.find_last_of(L"\\/"); if(slash==std::wstring::npos) return false;
  exe=exe.substr(0,slash+1)+L"Z-Passage.exe";
  const auto token=std::to_wstring(GetCurrentProcessId())+L"-"+std::to_wstring(GetTickCount64());
  const auto pending=secret.substr(0,secret.size()-4)+L"."+token+L".pending";
  DATA_BLOB in={static_cast<DWORD>(password.size()),reinterpret_cast<BYTE*>(const_cast<char*>(password.data()))}, out={};
  if(!CryptProtectData(&in,nullptr,nullptr,nullptr,nullptr,CRYPTPROTECT_UI_FORBIDDEN,&out)) return false;
  HANDLE file=CreateFileW(pending.c_str(),GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,nullptr);
  bool written=false;
  if(file!=INVALID_HANDLE_VALUE) {
    DWORD count=0;
    written=WriteFile(file,out.pbData,out.cbData,&count,nullptr) && count==out.cbData && FlushFileBuffers(file);
    CloseHandle(file);
  }
  LocalFree(out.pbData);
  if(file==INVALID_HANDLE_VALUE) return false; // Never delete a file we did not create.
  bool success=false;
  if(written) {
    std::wstring args=L"\""+exe+L"\" --save-hmi-password "+std::wstring(id.begin(),id.end())+L" "+token+L" "+authWide(endpoint)+(replaceExisting?L" --replace-existing":L"");
    STARTUPINFOW startup={}; startup.cb=sizeof(startup);
    PROCESS_INFORMATION process={};
    if(CreateProcessW(exe.c_str(),&args[0],nullptr,nullptr,FALSE,CREATE_NO_WINDOW,nullptr,nullptr,&startup,&process)) {
      CloseHandle(process.hThread);
      DWORD code=1;
      success=WaitForSingleObject(process.hProcess,10000)==WAIT_OBJECT_0 && GetExitCodeProcess(process.hProcess,&code) && code==0;
      CloseHandle(process.hProcess);
    }
  }
  DeleteFileW(pending.c_str()); // Ciphertext only; also cleaned by the manager.
  return success;
}
}
