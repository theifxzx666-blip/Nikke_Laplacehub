// acehook2.dll - inline-hook KernelBase!LoadLibraryExW.
// The original on-disk ACE-Base64.dll stays untouched (its hash/signature checks pass).
// When the game loads it, we let the real LoadLibraryExW map it, then patch its
// InitAceClient* exports in memory to no-op stubs.
#include <windows.h>
#include <stdint.h>
#include <string.h>

static const char* kLogPath = "C:\\Users\\Administrator\\AppData\\Local\\Temp\\ace_hook2.log";
static void LogA(const char* s) {
    HANDLE h = CreateFileA(kLogPath, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (h == INVALID_HANDLE_VALUE) return;
    DWORD w = 0;
    SetFilePointer(h, 0, NULL, FILE_END);
    WriteFile(h, s, (DWORD)strlen(s), &w, NULL);
    CloseHandle(h);
}

struct AcePacket { uint8_t* buffer_; uint32_t len_; };
struct AceLightPacket { uint8_t* buffer_; uint32_t len_; };
struct AceLightFeature { const char* name_; const void* data_; uint32_t data_len_; uint32_t crc_; };
typedef uint32_t (*fn_log_out)(void*);
typedef uint32_t (*fn_deinit)(void*);
typedef uint32_t (*fn_get_packet)(void*, AcePacket*);
typedef uint32_t (*fn_on_packet)(void*, const uint8_t*, uint32_t);
typedef uint32_t (*fn_log_in)(void*, const char*, uint32_t, uint32_t, const char*);
typedef uint32_t (*fn_get_light)(void*, AceLightPacket*);
typedef uint32_t (*fn_on_light)(void*, AceLightFeature*);
struct AceObject {
    void* handle_; void* deprecated1_;
    fn_log_out log_out_; fn_deinit deinit_; fn_get_packet get_packet_; fn_on_packet on_packet_received_;
    fn_log_in log_in_; fn_get_light get_light_feature_packet_; fn_on_light on_light_feature_packet_received_;
};
static uint32_t cb_log_out(void*) { LogA("cb_log_out\n"); return 0; }
static uint32_t cb_deinit(void*) { LogA("cb_deinit\n"); return 0; }
static uint32_t cb_get_packet(void*, AcePacket*) { static int n = 0; if (n < 5) { LogA("cb_get_packet\n"); n++; } return 100; }
static uint32_t cb_on_packet(void*, const uint8_t*, uint32_t) { LogA("cb_on_packet\n"); return 0; }
static uint32_t cb_log_in(void*, const char* a, uint32_t t, uint32_t w, const char*) {
    char buf[160]; wsprintfA(buf, "cb_log_in acct=%s type=%u world=%u\n", a ? a : "(null)", (unsigned)t, (unsigned)w); LogA(buf); return 0;
}
static uint32_t cb_get_light(void*, AceLightPacket*) { LogA("cb_get_light\n"); return 100; }
static uint32_t cb_on_light(void*, AceLightFeature*) { LogA("cb_on_light\n"); return 0; }
static AceObject g_ace = { nullptr, nullptr, &cb_log_out, &cb_deinit, &cb_get_packet, &cb_on_packet, &cb_log_in, &cb_get_light, &cb_on_light };
static uint32_t __cdecl StubInit(uint32_t ver, void* opt, void** out_obj) {
    (void)opt;
    char vbuf[80]; wsprintfA(vbuf, "StubInit called ver=%u out=%p\n", (unsigned)ver, (void*)out_obj); LogA(vbuf);
    if (!out_obj) return 2;
    g_ace.handle_ = &g_ace;
    *out_obj = &g_ace;
    return 0;
}

static int ContainsAceW(const wchar_t* s) {
    if (!s) return 0;
    wchar_t low[1024];
    size_t n = wcslen(s);
    if (n >= 1024) n = 1023;
    for (size_t i = 0; i < n; i++) low[i] = (s[i] >= 'A' && s[i] <= 'Z') ? (wchar_t)(s[i] + 32) : s[i];
    low[n] = 0;
    return wcsstr(low, L"ace-base64.dll") != nullptr;
}

static void PatchExport(HMODULE h, const char* name, void* target) {
    void* p = (void*)GetProcAddress(h, name);
    if (!p) return;
    DWORD old = 0;
    if (!VirtualProtect(p, 12, PAGE_EXECUTE_READWRITE, &old)) return;
    unsigned char* q = (unsigned char*)p;
    q[0] = 0x48; q[1] = 0xB8; *(uint64_t*)(q + 2) = (uint64_t)target; q[10] = 0xFF; q[11] = 0xE0;
    VirtualProtect(p, 12, old, &old);
    FlushInstructionCache(GetCurrentProcess(), p, 12);
}
static uint64_t __cdecl StubLog(const char* name, uint64_t a, uint64_t b, uint64_t c, uint64_t d) {
    char buf[320];
    wsprintfA(buf, "%s a=%p b=%p c=%p d=%p\n", name, (void*)a, (void*)b, (void*)c, (void*)d);
    LogA(buf);
    return 0;
}
static uint64_t __cdecl S_Init(uint64_t a, uint64_t b, uint64_t c, uint64_t d) { return StubLog("InitAceClient", a, b, c, d); }
static uint64_t __cdecl S_0(uint64_t a, uint64_t b, uint64_t c, uint64_t d) {
    StubLog("InitAceClient0", a, b, c, d);
    return 1; // native loader treats non-zero as success
}
static uint64_t __cdecl S_5(uint64_t a, uint64_t b, uint64_t c, uint64_t d) {
    StubLog("InitAceClient5", a, b, c, d);
    if (c) {
        g_ace.handle_ = &g_ace;
        *(void**)c = &g_ace;
        return 0; // ACE_SDK_RESULT_OK, string a is version? ignored
    }
    return 2;
}

static void PatchAceExports(HMODULE hAce) {
    PatchExport(hAce, "InitAceClient0", (void*)&S_0);
    PatchExport(hAce, "InitAceClient5", (void*)&S_5);
}

typedef HMODULE (WINAPI* fn_LLExW)(LPCWSTR, HANDLE, DWORD);
static fn_LLExW RealLLExW = nullptr;

static HMODULE WINAPI HookLLExW(LPCWSTR path, HANDLE file, DWORD flags) {
    if (ContainsAceW(path)) {
        LogA("HookLLExW: ACE path\n");
        HMODULE h = RealLLExW(path, file, flags);
        char buf[80];
        wsprintfA(buf, "HookLLExW: h=%p flags=0x%x\n", (void*)h, (unsigned)flags);
        LogA(buf);
        if (h && !(flags & 0x22)) { // not LOAD_LIBRARY_AS_DATAFILE (2) / IMAGE_RESOURCE (0x20)
            PatchAceExports(h);
            LogA("HookLLExW: exports patched\n");
        }
        return h;
    }
    return RealLLExW(path, file, flags);
}

static void InstallHook() {
    HMODULE kb = GetModuleHandleW(L"kernelbase.dll");
    if (!kb) { LogA("no kernelbase\n"); return; }
    BYTE* target = (BYTE*)GetProcAddress(kb, "LoadLibraryExW");
    if (!target) { LogA("no LoadLibraryExW\n"); return; }
    // Verify expected prologue: 40 55 53 57 48 8b ec 48 83 ec 50 44 8b c3 (14 bytes)
    static const unsigned char expect[14] = {0x40,0x55,0x53,0x57,0x48,0x8B,0xEC,0x48,0x83,0xEC,0x50,0x41,0x8B,0xD8};
    if (memcmp(target, expect, 14) != 0) { LogA("prologue mismatch\n"); return; }
    BYTE* tramp = (BYTE*)VirtualAlloc(NULL, 64, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
    if (!tramp) { LogA("VirtualAlloc failed\n"); return; }
    memcpy(tramp, target, 14);
    tramp[14] = 0xFF; tramp[15] = 0x25; tramp[16] = 0; tramp[17] = 0; tramp[18] = 0; tramp[19] = 0;
    *(uint64_t*)(tramp + 20) = (uint64_t)(target + 14);
    RealLLExW = (fn_LLExW)tramp;
    DWORD old = 0;
    if (!VirtualProtect(target, 14, PAGE_EXECUTE_READWRITE, &old)) { LogA("VirtualProtect failed\n"); return; }
    target[0] = 0xFF; target[1] = 0x25; target[2] = 0; target[3] = 0; target[4] = 0; target[5] = 0;
    *(uint64_t*)(target + 6) = (uint64_t)&HookLLExW;
    VirtualProtect(target, 14, old, &old);
    FlushInstructionCache(GetCurrentProcess(), target, 14);
    LogA("LoadLibraryExW hook installed\n");
}

BOOL WINAPI DllMain(HINSTANCE hinst, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(hinst);
        LogA("acehook2 DLL_PROCESS_ATTACH\n");
        InstallHook();
    }
    return TRUE;
}
