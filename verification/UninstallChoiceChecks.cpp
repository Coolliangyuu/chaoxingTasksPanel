#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#include <windows.h>
#include <msi.h>
#include <msiquery.h>
#include <string>
#include <iostream>
#include <stdexcept>
int firstAnswer=IDNO,secondAnswer=IDYES,calls=0;
int CALLBACK Message(void*,UINT type,MSIHANDLE) {
    if((type&0xff000000)==INSTALLMESSAGE_USER)return calls++==0?firstAnswer:secondAnswer;
    return IDOK;
}
std::wstring Property(MSIHANDLE session,const wchar_t* name) {
    DWORD length=0;wchar_t empty=0;MsiGetPropertyW(session,name,&empty,&length);
    std::wstring value(length+1,L'\0');DWORD count=length+1;
    MsiGetPropertyW(session,name,value.data(),&count);value.resize(count);return value;
}
void Check(bool ok,const char* label){if(!ok)throw std::runtime_error(label);std::cout<<"PASS: "<<label<<"\n";}
int wmain(int argc,wchar_t** argv) {
    if(argc!=2)return 2;
    MSIHANDLE session=0;
    try {
        INSTALLUI_HANDLER_RECORD old=nullptr;
        MsiSetExternalUIRecord(Message,INSTALLLOGMODE_USER|INSTALLLOGMODE_ERROR|INSTALLLOGMODE_WARNING,nullptr,&old);
        for(auto level:{INSTALLUILEVEL_FULL,INSTALLUILEVEL_BASIC,INSTALLUILEVEL_NONE}) {
            MsiSetInternalUI(level,nullptr);
            Check(MsiOpenPackageExW(argv[1],0,&session)==ERROR_SUCCESS,"Open test session without running INSTALL");
            MsiSetPropertyW(session,L"REMOVE",L"ALL");MsiSetPropertyW(session,L"UPGRADINGPRODUCTCODE",L"");
            struct Scenario {int choice,confirmation,expectedCalls;bool cancel;};
            const Scenario scenarios[]={
                {IDNO,IDYES,2,false},{IDYES,IDYES,2,false},{IDCANCEL,0,1,true},
                {IDYES,IDNO,2,true},{IDNO,IDNO,2,true}
            };
            for(auto scenario:scenarios) {
                firstAnswer=scenario.choice;secondAnswer=scenario.confirmation;calls=0;
                MsiSetPropertyW(session,L"DELETEUSERDATA",L"");MsiSetPropertyW(session,L"DATACHOICE_MADE",L"");
                UINT result=MsiDoActionW(session,L"PromptUninstallData");
                if(level==INSTALLUILEVEL_NONE) {
                    Check(result==ERROR_SUCCESS&&calls==0&&Property(session,L"DELETEUSERDATA").empty(),"Silent removal leaves the default keep choice");continue;
                }
                if(scenario.cancel) {
                    Check(result==ERROR_INSTALL_USEREXIT&&calls==scenario.expectedCalls&&Property(session,L"DELETEUSERDATA").empty()
                        &&Property(session,L"DATACHOICE_MADE").empty(),"Cancel at either step leaves the uninstall unconfirmed");
                }else {
                    Check(result==ERROR_SUCCESS&&calls==2&&Property(session,L"DELETEUSERDATA")== (scenario.choice==IDYES?L"1":L"0"),"Full/basic removal stores the choice only after two answers");
                    Check(MsiDoActionW(session,L"PromptUninstallData")==ERROR_SUCCESS&&calls==2,"Confirmed choice is not prompted again");
                }
            }
            MsiSetPropertyW(session,L"DATACHOICE_MADE",L"");MsiSetPropertyW(session,L"UPGRADINGPRODUCTCODE",L"{TEST-UPGRADE}");calls=0;
            Check(MsiDoActionW(session,L"PromptUninstallData")==ERROR_SUCCESS&&calls==0,"Upgrade removal skips the data question");
            MsiSetPropertyW(session,L"UPGRADINGPRODUCTCODE",L"");MsiSetPropertyW(session,L"DELETEUSERDATA",L"1");
            auto sid=Property(session,L"UserSID");
            Check(sid.rfind(L"S-1-",0)==0&&MsiDoActionW(session,L"PrepareUninstallCleanup")==ERROR_SUCCESS
                &&Property(session,L"CleanupStartup")==L"1|"+sid,"MSI formats the cleanup choice and user SID without reading a profile");
            MsiSetPropertyW(session,L"DELETEUSERDATA",L"");
            Check(MsiDoActionW(session,L"PrepareUninstallCleanup")==ERROR_SUCCESS
                &&Property(session,L"CleanupStartup")==L"|"+sid,"Missing deletion choice is passed through as the default keep mode");
            MsiCloseHandle(session);session=0;
        }
        // Never call CleanupStartup / CommitUninstallCleanup: real user data
        // must not be touched by these MSI protocol tests.
        MsiSetExternalUIRecord(nullptr,0,nullptr,&old);
    }catch(const std::exception& e){if(session)MsiCloseHandle(session);std::cerr<<"FAIL: "<<e.what()<<"\n";return 1;}
    return 0;
}
