#include <windows.h>
#include <stdio.h>
typedef BOOLEAN (__stdcall *F)(HANDLE, PVOID, ULONG);
static HMODULE real; static CRITICAL_SECTION cs; static int inited;
static void init(void){ if(inited) return; inited=1; InitializeCriticalSection(&cs);
  char p[MAX_PATH]; HMODULE me; GetModuleHandleExA(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,(LPCSTR)init,&me);
  GetModuleFileNameA(me,p,MAX_PATH); char*s=strrchr(p,'\\'); strcpy(s+1,"hid_orig.dll"); real=LoadLibraryA(p); }
static void logit(const char*what, HANDLE h, PVOID b, ULONG n, BOOLEAN r){
  if(n<16) return;
  EnterCriticalSection(&cs);
  CreateDirectoryA("C:\\ProgramData\\MooseNet",NULL);
  FILE*f=fopen("C:\\ProgramData\\MooseNet\\hidspy.log","a");
  if(f){ SYSTEMTIME t; GetLocalTime(&t); char exe[MAX_PATH]; GetModuleFileNameA(NULL,exe,MAX_PATH); char*e=strrchr(exe,'\\');
    fprintf(f,"%02d:%02d:%02d.%03d pid %lu %s %s h %p n %lu r %d |",t.wHour,t.wMinute,t.wSecond,t.wMilliseconds,GetCurrentProcessId(),e?e+1:exe,what,h,n,r);
    unsigned char*c=(unsigned char*)b; for(ULONG i=0;i<n&&i<96;i++) fprintf(f," %02X",c[i]); fprintf(f,"\n"); fclose(f);}
  LeaveCriticalSection(&cs);}
#define W(name,isGet) BOOLEAN __stdcall Spy_##name(HANDLE h, PVOID b, ULONG n){ init(); F fn=(F)GetProcAddress(real,#name); \
  if(!isGet) logit(#name,h,b,n,0); BOOLEAN r=fn?fn(h,b,n):FALSE; if(isGet) logit(#name,h,b,n,r); return r; }
W(HidD_SetFeature,0)
W(HidD_GetFeature,1)
W(HidD_SetOutputReport,0)
W(HidD_GetInputReport,1)
BOOL WINAPI DllMain(HINSTANCE i, DWORD r, LPVOID x){ if(r==DLL_PROCESS_ATTACH) init(); return TRUE; }
