/* MooseNet NvAPI I2C spy: a pass-through nvapi(64).dll. Put it next to an app's exe; it forwards everything to the real
   NVIDIA driver DLL in System32 and logs every I2C read/write (address, register bytes, data bytes, port, result) to
   C:\ProgramData\MooseNet\nvapispy.log. It never changes what the app sends. */
#include <windows.h>
#include <stdio.h>
typedef struct { unsigned int version, displayMask; unsigned char isDDC, devAddr; unsigned char *reg; unsigned int regSize;
                 unsigned char *data; unsigned int size; unsigned int speed; unsigned int speedKhz; unsigned char portId; unsigned int portIdSet; } I2C3;
typedef void *(__cdecl *QIFn)(unsigned int);
typedef int (__cdecl *I2CExFn)(void *, I2C3 *, unsigned int *);
typedef int (__cdecl *I2CFn)(void *, I2C3 *);
static QIFn realQI; static I2CExFn rWriteEx, rReadEx; static I2CFn rWrite, rRead; static CRITICAL_SECTION cs; static int inited;
static void init(void) {
    if (inited) return; inited = 1; InitializeCriticalSection(&cs);
    char p[MAX_PATH]; GetSystemDirectoryA(p, MAX_PATH);
#ifdef _WIN64
    strcat(p, "\\nvapi64.dll");
#else
    strcat(p, "\\nvapi.dll");
#endif
    HMODULE h = LoadLibraryA(p); if (h) realQI = (QIFn)GetProcAddress(h, "nvapi_QueryInterface");
    CreateDirectoryA("C:\\ProgramData\\MooseNet", NULL);
}
static void logi(const char *op, I2C3 *i, int rc, unsigned int unk) {
    EnterCriticalSection(&cs);
    FILE *f = fopen("C:\\ProgramData\\MooseNet\\nvapispy.log", "a");
    if (f) {
        SYSTEMTIME t; GetLocalTime(&t);
        fprintf(f, "%02d:%02d:%02d.%03d %s ver=%08X addr=%02X ddc=%d port=%d/%d unk=%u rc=%d reg[%u]=", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds,
                op, i->version, i->devAddr >> 1, i->isDDC, (i->version >> 16) >= 3 ? i->portId : -1, (i->version >> 16) >= 3 ? i->portIdSet : 0, unk, rc, i->regSize);
        for (unsigned int k = 0; i->reg && k < i->regSize && k < 8; k++) fprintf(f, "%02X ", i->reg[k]);
        fprintf(f, "data[%u]=", i->size);
        for (unsigned int k = 0; i->data && k < i->size && k < 64; k++) fprintf(f, "%02X ", i->data[k]);
        fprintf(f, "\n"); fclose(f);
    }
    LeaveCriticalSection(&cs);
}
static int __cdecl myWriteEx(void *h, I2C3 *i, unsigned int *u) { int rc = rWriteEx(h, i, u); logi("WRITEEX", i, rc, u ? *u : 0); return rc; }
static int __cdecl myReadEx(void *h, I2C3 *i, unsigned int *u) { int rc = rReadEx(h, i, u); logi("READEX ", i, rc, u ? *u : 0); return rc; }
static int __cdecl myWrite(void *h, I2C3 *i) { int rc = rWrite(h, i); logi("WRITE  ", i, rc, 0); return rc; }
static int __cdecl myRead(void *h, I2C3 *i) { int rc = rRead(h, i); logi("READ   ", i, rc, 0); return rc; }
__declspec(dllexport) void *__cdecl nvapi_QueryInterface(unsigned int id) {
    init(); if (!realQI) return NULL;
    void *r = realQI(id); if (!r) return NULL;
    switch (id) {
        case 0x283AC65A: rWriteEx = (I2CExFn)r; return (void *)myWriteEx;
        case 0x4D7B0709: rReadEx = (I2CExFn)r; return (void *)myReadEx;
        case 0xE812EB07: rWrite = (I2CFn)r; return (void *)myWrite;
        case 0x2FDE12C5: rRead = (I2CFn)r; return (void *)myRead;
    }
    return r;
}
BOOL WINAPI DllMain(HINSTANCE h, DWORD r, LPVOID x) { return TRUE; }
