#pragma once
#include <windows.h>
#include <msi.h>
#include <string>
#include <vector>

namespace UserDataCleanup {
struct Context {std::wstring sid,local,temp;};
bool CurrentContext(Context& context);
bool DecodeForUser(const std::wstring& data,const Context& current,bool& purge);
bool OwnCredential(const std::wstring& target);
bool RemoveOwnedDirectory(const std::wstring& parent,const std::wstring& leaf,std::vector<std::wstring>& errors);
HANDLE LockApplicationData(const Context& context);
std::vector<std::wstring> Clean(const Context& context,bool purge);
enum class Choice { Cancel, Keep, Delete };
using ShowQuestion = int (*)(void*,const wchar_t*,const wchar_t*,UINT);
Choice Ask(ShowQuestion show,void* context);
Choice Ask(HWND owner);
std::wstring InstalledExecutable(MSIHANDLE session);
bool ConfirmRunningApplication(const std::wstring& executable,ShowQuestion show,void* context);
bool ConfirmRunningApplication(const std::wstring& executable,HWND owner);
}
