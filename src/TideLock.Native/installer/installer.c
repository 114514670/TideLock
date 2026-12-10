/* ============================================================
   TideLock Installer —— 原生安装程序（纯 Win32 GDI）
   UI：Material Design 3（Material You）浅色规范
     - 左侧 NavigationRail（品牌 + 版本）
     - 右侧内容区：h1 标题 / tonal 卡片 / filled 路径框 / pill 按钮 / MD3 进度
   - payload（ZIP）附加在自身尾部: payload/net6/… payload/net10/… payload/stub_template.exe
   - 自动检测系统：Win7/8/8.1 → net6；Win10/11 → net10
   - 用户级安装（HKCU，无需管理员）；--uninstall 卸载
   ============================================================ */
#define UNICODE
#define _UNICODE
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shlobj.h>
#include <shellapi.h>
#include <stdio.h>

#include "miniz.h"
#include "miniz_zip.h"

/* ---------------- MD3 色板 ---------------- */
#define COL_SURFACE    RGB(0xFE,0xF7,0xFF)
#define COL_RAIL       RGB(0xF3,0xED,0xF7)
#define COL_CARD       RGB(0xFF,0xFF,0xFF)
#define COL_PRIMARY    RGB(0x67,0x50,0xA4)
#define COL_ONPRIMARY  RGB(0xFF,0xFF,0xFF)
#define COL_PRI_CONT   RGB(0xEA,0xDD,0xFF)
#define COL_ON_PRI_CONT RGB(0x21,0x00,0x5D)
#define COL_SEC_CONT   RGB(0xE8,0xDE,0xF8)
#define COL_ON_SEC_CONT RGB(0x1D,0x19,0x2B)
#define COL_SURF_VAR   RGB(0xE7,0xE0,0xEC)
#define COL_ON_SURF    RGB(0x1C,0x1B,0x1F)
#define COL_ON_SURF_VAR RGB(0x49,0x45,0x4F)
#define COL_OUTLINE    RGB(0x79,0x74,0x7E)
#define COL_OUTLINE_VAR RGB(0xCA,0xC4,0xD0)
#define COL_ERROR      RGB(0xB3,0x26,0x1E)
#define COL_ERR_CONT   RGB(0xF9,0xDE,0xDC)
#define COL_ON_ERR_CONT RGB(0x41,0x0E,0x0B)
#define COL_SUCCESS    RGB(0x14,0x6C,0x2E)

#define W_MAIN 820
#define H_MAIN 560
#define RAIL_W 88
#define CX (RAIL_W + 40)
#define RX (W_MAIN - 40)
#define TRAILER_MAGIC "TLPK1"
#define TRAILER_SIZE 13
#define VER_TEXT "v3.2.0"

enum { PAGE_WELCOME, PAGE_PROGRESS, PAGE_DONE,
       PAGE_U_CONFIRM, PAGE_U_DONE };
enum { BTN_NONE, BTN_BROWSE, BTN_INSTALL, BTN_CANCEL, BTN_DONE_RUN, BTN_CLOSE,
       BTN_U_YES, BTN_U_NO, CHK_DESKTOP, CHK_FORCE6, CHK_AUTOSTART };
enum { PILL_FILLED, PILL_TONAL, PILL_TEXT, PILL_ERROR };

typedef struct { RECT r; int id; const wchar_t *text; } Ctl;

/* ---------------- 全局状态 ---------------- */
static HWND g_hwnd;
static HFONT g_fH1, g_fH2, g_fTitle, g_fBody, g_fSmall, g_fLabel, g_fBtn, g_fPct;
static int g_page = PAGE_WELCOME;
static Ctl g_ctls[16]; static int g_ctlCount;
static int g_hover = BTN_NONE;
static int g_checkDesktop = 1, g_force6 = 0, g_checkAuto = 1;   /* 开机自启默认开 */
static wchar_t g_dir[MAX_PATH] = L"";
static wchar_t g_installingFile[MAX_PATH] = L"";
static volatile LONG g_progress = 0;
static volatile LONG g_installDone = 0;
static wchar_t g_errorMsg[512] = L"";
static wchar_t g_log[6][160]; static int g_logCount;
static int g_isWin7Class = 0;
static wchar_t g_osName[64] = L"";
static CRITICAL_SECTION g_lock;
static unsigned char *g_zipBuf = NULL;
static unsigned long long g_zipLen = 0;
static unsigned long long g_totalBytes = 0, g_doneBytes = 0;
static int g_uninstMode = 0;
static wchar_t g_uninstDir[MAX_PATH * 2] = L"";
static int g_runAfter = 0;

/* ---------------- 小工具 ---------------- */
static void logw(const wchar_t *s)
{
    EnterCriticalSection(&g_lock);
    if (g_logCount < 6) { wcsncpy(g_log[g_logCount++], s, 159); }
    else { for (int i = 0; i < 5; i++) wcsncpy(g_log[i], g_log[i+1], 159); wcsncpy(g_log[5], s, 159); }
    LeaveCriticalSection(&g_lock);
    InvalidateRect(g_hwnd, NULL, FALSE);
}

typedef LONG (WINAPI *RtlGetVersion_t)(PRTL_OSVERSIONINFOW);
static void DetectOS()
{
    RTL_OSVERSIONINFOW vi; memset(&vi, 0, sizeof(vi)); vi.dwOSVersionInfoSize = sizeof(vi);
    HMODULE nt = GetModuleHandleW(L"ntdll.dll");
    RtlGetVersion_t f = (RtlGetVersion_t)(nt ? GetProcAddress(nt, "RtlGetVersion") : NULL);
    if (!f || f(&vi) != 0)
    {
        OSVERSIONINFOW ov; memset(&ov, 0, sizeof(ov)); ov.dwOSVersionInfoSize = sizeof(ov);
        GetVersionExW(&ov);
        vi.dwMajorVersion = ov.dwMajorVersion; vi.dwMinorVersion = ov.dwMinorVersion;
    }
    if (vi.dwMajorVersion == 10) _snwprintf(g_osName, 64, L"Windows 10 / 11");
    else if (vi.dwMajorVersion == 6 && vi.dwMinorVersion == 3) wcscpy(g_osName, L"Windows 8.1");
    else if (vi.dwMajorVersion == 6 && vi.dwMinorVersion == 2) wcscpy(g_osName, L"Windows 8");
    else if (vi.dwMajorVersion == 6 && vi.dwMinorVersion == 1) wcscpy(g_osName, L"Windows 7");
    else _snwprintf(g_osName, 64, L"Windows %lu.%lu", vi.dwMajorVersion, vi.dwMinorVersion);
    g_isWin7Class = (vi.dwMajorVersion < 10);
}

/* ---------------- payload 加载（尾部 ZIP）---------------- */
static BOOL LoadPayload()
{
    wchar_t self[MAX_PATH * 2];
    GetModuleFileNameW(NULL, self, MAX_PATH * 2);
    HANDLE f = CreateFileW(self, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                           NULL, OPEN_EXISTING, 0, NULL);
    if (f == INVALID_HANDLE_VALUE) return FALSE;

    LARGE_INTEGER sz; if (!GetFileSizeEx(f, &sz)) { CloseHandle(f); return FALSE; }
    if (sz.QuadPart < 64) { CloseHandle(f); return FALSE; }

    LARGE_INTEGER tl; tl.QuadPart = sz.QuadPart - TRAILER_SIZE;
    SetFilePointerEx(f, tl, NULL, FILE_BEGIN);
    unsigned char trailer[TRAILER_SIZE]; DWORD rd = 0;
    if (!ReadFile(f, trailer, TRAILER_SIZE, &rd, NULL) || rd != TRAILER_SIZE ||
        memcmp(trailer + 8, TRAILER_MAGIC, 5) != 0)
    { CloseHandle(f); return FALSE; }

    unsigned long long ziplen = 0;
    for (int i = 7; i >= 0; i--) ziplen = (ziplen << 8) | trailer[i];
    if (ziplen <= 0 || ziplen > (unsigned long long)(sz.QuadPart - 32))
    { CloseHandle(f); return FALSE; }

    g_zipBuf = (unsigned char *)HeapAlloc(GetProcessHeap(), 0, (SIZE_T)ziplen);
    if (!g_zipBuf) { CloseHandle(f); return FALSE; }
    g_zipLen = ziplen;

    LARGE_INTEGER zp; zp.QuadPart = sz.QuadPart - (LONGLONG)ziplen - TRAILER_SIZE;
    SetFilePointerEx(f, zp, NULL, FILE_BEGIN);
    DWORD want = (DWORD)ziplen, total = 0, got = 0;
    while (total < want && ReadFile(f, g_zipBuf + total, want - total, &got, NULL) && got)
        total += got;
    CloseHandle(f);
    return total == want;
}

/* mkdir -p */
static void EnsureDir(const wchar_t *dir)
{
    wchar_t tmp[MAX_PATH * 2]; wcsncpy(tmp, dir, 2 * MAX_PATH - 1);
    for (wchar_t *p = tmp; *p; p++)
        if (*p == L'\\' && p > tmp + 3) { *p = 0; CreateDirectoryW(tmp, NULL); *p = L'\\'; }
    CreateDirectoryW(tmp, NULL);
}

static void U8ToW(const char *s, wchar_t *out, int cap)
{
    int n = 0;
    while (*s && n < cap - 1) out[n++] = (unsigned char)*s++;
    out[n] = 0;
}

/* 计入安装的文件：选中的运行时组 + payload 根直属文件（stub 模板） */
static int Wanted(const char *name, size_t glen, const char *group)
{
    if (strncmp(name, group, glen) == 0) return 1;
    if (strncmp(name, "payload/", 8) == 0 && strchr(name + 8, '/') == NULL) return 1;
    return 0;
}

static BOOL ExtractOne(mz_zip_archive *z, int idx, const wchar_t *destRoot,
                       const char *group, int *count, int *failed)
{
    mz_zip_archive_file_stat st;
    if (!mz_zip_reader_file_stat(z, idx, &st)) return FALSE;

    size_t glen = strlen(group);
    if (!Wanted(st.m_filename, glen, group)) return TRUE;
    if (st.m_is_directory) return TRUE;

    const char *rel8 = st.m_filename + (strncmp(st.m_filename, group, glen) == 0 ? glen : 8);
    wchar_t wname[MAX_PATH * 2];
    U8ToW(rel8, wname, MAX_PATH * 2);

    wchar_t out[MAX_PATH * 2];
    _snwprintf(out, 2 * MAX_PATH, L"%s\\%s", destRoot, wname);

    wchar_t *slash = wcsrchr(out, L'\\');
    if (slash) { *slash = 0; EnsureDir(out); *slash = L'\\'; }

    wcsncpy(g_installingFile, wname, MAX_PATH - 1);
    InvalidateRect(g_hwnd, NULL, FALSE);

    HANDLE f = CreateFileW(out, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, 0, NULL);
    if (f == INVALID_HANDLE_VALUE) { (*failed)++; return FALSE; }

    size_t total = (size_t)st.m_uncomp_size;
    static unsigned char chunk[1 << 18];
    mz_zip_reader_extract_iter_state *it = mz_zip_reader_extract_iter_new(z, idx, 0);
    if (!it) { CloseHandle(f); (*failed)++; return FALSE; }
    size_t done = 0;
    while (done < total)
    {
        size_t take = (total - done < (size_t)(1 << 18)) ? (total - done) : (size_t)(1 << 18);
        if (mz_zip_reader_extract_iter_read(it, chunk, take) != take) { (*failed)++; break; }
        DWORD w = 0;
        if (!WriteFile(f, chunk, (DWORD)take, &w, NULL) || w != (DWORD)take) { (*failed)++; break; }
        done += take;
        g_doneBytes += take;
        if (g_totalBytes)
            InterlockedExchange(&g_progress, (LONG)(20 + g_doneBytes * 760 / g_totalBytes));
    }
    mz_zip_reader_extract_iter_free(it);
    CloseHandle(f);

    if (!*failed)
    {
        (*count)++;
        if ((*count % 8) == 0) logw(wname);
    }
    return *failed == 0;
}

/* ---------------- 快捷方式（COM）---------------- */
static const CLSID CLSID_ShellLinkW_ = {0x00021401,0x0000,0x0000,{0xC0,0x00,0x00,0x00,0x00,0x00,0x00,0x46}};
static const IID   IID_IShellLinkW_  = {0x000214EE,0x0000,0x0000,{0xC0,0x00,0x00,0x00,0x00,0x00,0x00,0x46}};
static const IID   IID_IPersistFile_= {0x0000010B,0x0000,0x0000,{0xC0,0x00,0x00,0x00,0x00,0x00,0x00,0x46}};

static BOOL CreateShortcut(const wchar_t *lnkPath, const wchar_t *target, const wchar_t *desc)
{
    BOOL ok = FALSE;
    IShellLinkW *psl = NULL;
    IPersistFile *ppf = NULL;
    if (SUCCEEDED(CoInitializeEx(NULL, COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE)))
    {
        if (SUCCEEDED(CoCreateInstance(&CLSID_ShellLinkW_, NULL, CLSCTX_INPROC_SERVER, &IID_IShellLinkW_, (void **)&psl)) && psl)
        {
            psl->lpVtbl->SetPath(psl, target);
            psl->lpVtbl->SetDescription(psl, desc);
            if (SUCCEEDED(psl->lpVtbl->QueryInterface(psl, &IID_IPersistFile_, (void **)&ppf)) && ppf)
            {
                if (SUCCEEDED(ppf->lpVtbl->Save(ppf, lnkPath, TRUE))) ok = TRUE;
                ppf->lpVtbl->Release(ppf);
            }
            psl->lpVtbl->Release(psl);
        }
        CoUninitialize();
    }
    return ok;
}

/* ---------------- 安装线程 ---------------- */
/* 目录安全：拒绝盘根 / 系统目录（卸载 rmdir /s /q 的护栏，也防误装） */
static BOOL IsDangerousDir(const wchar_t *d)
{
    size_t n = wcslen(d);
    while (n > 0 && d[n - 1] == L'\\') n--;           // 去尾斜杠
    if (n <= 3) return TRUE;                              // 盘根（如 C:/）
    wchar_t sys[MAX_PATH * 2];
    UINT l = GetWindowsDirectoryW(sys, MAX_PATH * 2);
    if (l > 0 && _wcsnicmp(d, sys, l) == 0 && (d[l] == 0 || d[l] == L'\\')) return TRUE;
    if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_PROGRAM_FILES, NULL, 0, sys)) && _wcsnicmp(d, sys, wcslen(sys)) == 0) return TRUE;
    if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_PROGRAM_FILESX86, NULL, 0, sys)) && _wcsnicmp(d, sys, wcslen(sys)) == 0) return TRUE;
    wchar_t prof[MAX_PATH * 2];
    if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_PROFILE, NULL, 0, prof)))
    {
        size_t pl = wcslen(prof);
        if (_wcsnicmp(d, prof, pl) == 0 && (d[pl] == 0 || (d[pl] == L'\\' && wcschr(d + pl + 1, L'\\') == NULL && wcslen(d + pl + 1) == 0))) return TRUE;
    }
    return FALSE;
}

/* 把自身 PE 部分（不含 payload）复制为 uninstall.exe，卸载不依赖安装包原位置 */
static BOOL WriteUninstaller(const wchar_t *dir)
{
    wchar_t self[MAX_PATH * 2];
    if (!GetModuleFileNameW(NULL, self, 2 * MAX_PATH)) return FALSE;
    HANDLE in = CreateFileW(self, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL);
    if (in == INVALID_HANDLE_VALUE) return FALSE;
    LARGE_INTEGER sz; if (!GetFileSizeEx(in, &sz)) { CloseHandle(in); return FALSE; }
    /* InstallThread 已加载 payload，g_zipLen 可用；万一为 0 则整文件复制 */
    LONGLONG peSize = g_zipLen ? (sz.QuadPart - (LONGLONG)g_zipLen - TRAILER_SIZE) : sz.QuadPart;
    wchar_t outPath[MAX_PATH * 2];
    _snwprintf(outPath, 2 * MAX_PATH, L"%s\\uninstall.exe", dir);
    HANDLE out = CreateFileW(outPath, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, 0, NULL);
    if (out == INVALID_HANDLE_VALUE) { CloseHandle(in); return FALSE; }
    unsigned char buf[65536]; DWORD rd = 0, wr = 0; LONGLONG left = peSize; BOOL ok = TRUE;
    while (left > 0)
    {
        DWORD want = (DWORD)(left > (LONGLONG)sizeof(buf) ? sizeof(buf) : left);
        if (!ReadFile(in, buf, want, &rd, NULL) || rd != want) { ok = FALSE; break; }
        if (!WriteFile(out, buf, rd, &wr, NULL) || wr != rd) { ok = FALSE; break; }
        left -= rd;
    }
    CloseHandle(out); CloseHandle(in);
    return ok;
}

/* 升级安装前关闭驻留的 TideLock（否则 TideLock.exe 被占用无法覆盖） */
static void StopRunningTideLock()
{
    STARTUPINFOW si; memset(&si, 0, sizeof(si)); si.cb = sizeof(si);
    PROCESS_INFORMATION pi; memset(&pi, 0, sizeof(pi));
    wchar_t cmd[128]; wcscpy(cmd, L"cmd.exe /C taskkill /F /IM TideLock.exe >NUL 2>&1");
    if (CreateProcessW(NULL, cmd, NULL, NULL, FALSE, CREATE_NO_WINDOW, NULL, NULL, &si, &pi))
    {
        WaitForSingleObject(pi.hProcess, 5000);
        CloseHandle(pi.hProcess); CloseHandle(pi.hThread);
    }
    Sleep(400);
}

static DWORD WINAPI InstallThread(LPVOID arg)
{
    (void)arg;
    mz_zip_archive z; memset(&z, 0, sizeof(z));

    if (!LoadPayload())
    {
        wcscpy(g_errorMsg, L"安装数据不完整：请重新下载安装包。");
        InterlockedExchange(&g_installDone, -1);
        InvalidateRect(g_hwnd, NULL, FALSE);
        return 1;
    }
    if (!mz_zip_reader_init_mem(&z, g_zipBuf, (size_t)g_zipLen, 0))
    {
        wcscpy(g_errorMsg, L"安装数据校验失败：请重新下载安装包。");
        InterlockedExchange(&g_installDone, -1);
        InvalidateRect(g_hwnd, NULL, FALSE);
        return 2;
    }

    EnsureDir(g_dir);
    StopRunningTideLock();

    int failed = 0, count = 0;
    const char *group = g_isWin7Class ? "payload/net6/" : "payload/net10/";

    g_doneBytes = 0; g_totalBytes = 0;
    int n = (int)mz_zip_reader_get_num_files(&z);
    for (int i = 0; i < n; i++)
    {
        mz_zip_archive_file_stat st;
        if (mz_zip_reader_file_stat(&z, i, &st) && Wanted(st.m_filename, strlen(group), group))
            g_totalBytes += st.m_uncomp_size;
    }

    InterlockedExchange(&g_progress, 20);
    for (int i = 0; i < n; i++)
        ExtractOne(&z, i, g_dir, group, &count, &failed);

    if (failed || count <= 0)
    {
        _snwprintf(g_errorMsg, 512, L"有 %d 个文件无法写入。请更换安装位置，或关闭杀毒软件后重试。", failed);
        InterlockedExchange(&g_installDone, -1);
        InvalidateRect(g_hwnd, NULL, FALSE);
        mz_zip_reader_end(&z);
        return 3;
    }
    logw(L"程序文件已释放");

    wchar_t exePath[MAX_PATH * 2];
    _snwprintf(exePath, 2 * MAX_PATH, L"%s\\TideLock.exe", g_dir);

    HKEY k;
    if (RegCreateKeyExW(HKEY_CURRENT_USER, L"Software\\TideLock", 0, NULL,
                        REG_OPTION_NON_VOLATILE, KEY_WRITE, NULL, &k, NULL) == ERROR_SUCCESS)
    {
        RegSetValueExW(k, L"InstallDir", 0, REG_SZ, (BYTE *)g_dir, (DWORD)((wcslen(g_dir) + 1) * 2));
        RegSetValueExW(k, L"ExePath", 0, REG_SZ, (BYTE *)exePath, (DWORD)((wcslen(exePath) + 1) * 2));
        RegSetValueExW(k, L"Version", 0, REG_SZ, (BYTE *)L"3.2.0", 12);
        RegCloseKey(k);
    }
    logw(L"注册表已写入");
    InterlockedExchange(&g_progress, 830);

    wchar_t sm[MAX_PATH], desk[MAX_PATH], lnk[MAX_PATH * 2];
    if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_PROGRAMS, NULL, 0, sm)))
    {
        _snwprintf(lnk, 2 * MAX_PATH, L"%s\\TideLock.lnk", sm);
        if (CreateShortcut(lnk, exePath, L"潮汐应用锁 TideLock")) logw(L"开始菜单快捷方式已创建");
    }
    if (g_checkDesktop && SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_DESKTOPDIRECTORY, NULL, 0, desk)))
    {
        _snwprintf(lnk, 2 * MAX_PATH, L"%s\\TideLock.lnk", desk);
        if (CreateShortcut(lnk, exePath, L"潮汐应用锁 TideLock")) logw(L"桌面快捷方式已创建");
    }
    /* 开机自启（用户级 Run 键，/tray 静默驻留） */
    if (g_checkAuto)
    {
        HKEY rk;
        if (RegCreateKeyExW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Run",
                            0, NULL, REG_OPTION_NON_VOLATILE, KEY_WRITE, NULL, &rk, NULL) == ERROR_SUCCESS)
        {
            wchar_t run[MAX_PATH * 2 + 16];
            _snwprintf(run, MAX_PATH * 2 + 16, L"\"%s\" /tray", exePath);
            RegSetValueExW(rk, L"TideLock", 0, REG_SZ, (BYTE *)run, (DWORD)((wcslen(run) + 1) * 2));
            RegCloseKey(rk);
            logw(L"开机自启已开启");
        }
    }
    InterlockedExchange(&g_progress, 900);

    wchar_t uninst[MAX_PATH * 2];
    GetModuleFileNameW(NULL, uninst, 2 * MAX_PATH);
    wchar_t ucmd[MAX_PATH * 2];
    if (WriteUninstaller(g_dir))
        _snwprintf(uninst, 2 * MAX_PATH, L"%s\\uninstall.exe", g_dir);   // 卸载不依赖安装包原位置
    _snwprintf(ucmd, 2 * MAX_PATH, L"\"%s\" --uninstall", uninst);
    if (RegCreateKeyExW(HKEY_CURRENT_USER,
        L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\TideLock", 0, NULL,
        REG_OPTION_NON_VOLATILE, KEY_WRITE, NULL, &k, NULL) == ERROR_SUCCESS)
    {
        RegSetValueExW(k, L"DisplayName", 0, REG_SZ, (BYTE *)L"TideLock 应用锁（潮汐加密）", (DWORD)((wcslen(L"TideLock 应用锁（潮汐加密）") + 1) * 2));
        RegSetValueExW(k, L"UninstallString", 0, REG_SZ, (BYTE *)ucmd, (DWORD)((wcslen(ucmd) + 1) * 2));
        RegSetValueExW(k, L"DisplayVersion", 0, REG_SZ, (BYTE *)L"3.2.0", 12);
        RegSetValueExW(k, L"Publisher", 0, REG_SZ, (BYTE *)L"cyh", 8);
        RegSetValueExW(k, L"InstallLocation", 0, REG_SZ, (BYTE *)g_dir, (DWORD)((wcslen(g_dir) + 1) * 2));
        RegCloseKey(k);
    }
    logw(L"卸载项已注册");

    InterlockedExchange(&g_progress, 1000);
    InterlockedExchange(&g_installDone, 1);
    InvalidateRect(g_hwnd, NULL, FALSE);
    mz_zip_reader_end(&z);
    return 0;
}

/* ---------------- 卸载线程 ---------------- */
static DWORD WINAPI UninstallThread(LPVOID arg)
{
    (void)arg;
    StopRunningTideLock();
    wchar_t path[MAX_PATH * 2];
    if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_PROGRAMS, NULL, 0, path)))
    {
        _snwprintf(path, 2 * MAX_PATH, L"%s\\TideLock.lnk", path);
        DeleteFileW(path);
    }
    if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_DESKTOPDIRECTORY, NULL, 0, path)))
    {
        _snwprintf(path, 2 * MAX_PATH, L"%s\\TideLock.lnk", path);
        DeleteFileW(path);
    }
    /* 同时清掉自启动项 */
    {
        HKEY k;
        if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Run", 0, KEY_WRITE, &k) == ERROR_SUCCESS)
        { RegDeleteValueW(k, L"TideLock"); RegCloseKey(k); }
    }
    logw(L"快捷方式与自启动项已移除");
    InterlockedExchange(&g_progress, 300);

    RegDeleteTreeW(HKEY_CURRENT_USER, L"Software\\TideLock");
    RegDeleteTreeW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\TideLock");
    logw(L"注册表已清理");
    InterlockedExchange(&g_progress, 600);

    /* 只删"确属 TideLock 安装"的目录：非系统目录 + 里面有 uninstall.exe（我们自己刚放进去的） */
    wchar_t marker[MAX_PATH * 2];
    _snwprintf(marker, 2 * MAX_PATH, L"%s\\uninstall.exe", g_uninstDir);
    wchar_t exeMark[MAX_PATH * 2];
    _snwprintf(exeMark, 2 * MAX_PATH, L"%s\\TideLock.exe", g_uninstDir);
    if (!g_uninstDir[0] || IsDangerousDir(g_uninstDir) || (GetFileAttributesW(marker) == INVALID_FILE_ATTRIBUTES && GetFileAttributesW(exeMark) == INVALID_FILE_ATTRIBUTES))
    {
        logw(L"安装目录不含 TideLock 文件，已跳过删除（请手动清理）");
    }
    else
    {
        wchar_t cmd[MAX_PATH * 4];
        _snwprintf(cmd, 4 * MAX_PATH,
            L"cmd.exe /C ping 127.0.0.1 -n 3 > NUL & rmdir /s /q \"%s\"", g_uninstDir);
        STARTUPINFOW si; memset(&si, 0, sizeof(si)); si.cb = sizeof(si);
        PROCESS_INFORMATION pi; memset(&pi, 0, sizeof(pi));
        CreateProcessW(NULL, cmd, NULL, NULL, FALSE, CREATE_NO_WINDOW, NULL, NULL, &si, &pi);
        if (pi.hProcess) CloseHandle(pi.hProcess);
        if (pi.hThread) CloseHandle(pi.hThread);
    }
    InterlockedExchange(&g_progress, 1000);
    InterlockedExchange(&g_installDone, 1);
    InvalidateRect(g_hwnd, NULL, FALSE);
    return 0;
}

/* ==================== MD3 绘制层 ==================== */

static void AddCtl(int id, RECT r, const wchar_t *text)
{
    if (g_ctlCount >= 16) return;
    g_ctls[g_ctlCount].r = r; g_ctls[g_ctlCount].id = id; g_ctls[g_ctlCount].text = text;
    g_ctlCount++;
}

static HFONT MkFont(int px, int weight)
{
    HDC dc = GetDC(NULL);
    int h = MulDiv(px, GetDeviceCaps(dc, LOGPIXELSY), 72);
    ReleaseDC(NULL, dc);
    return CreateFontW(h, 0, 0, 0, weight, 0, 0, 0, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS,
                       CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_DONTCARE, L"Segoe UI");
}

static void InitFonts()
{
    g_fH1    = MkFont(28, FW_NORMAL);
    g_fH2    = MkFont(22, FW_NORMAL);
    g_fTitle = MkFont(16, FW_SEMIBOLD);
    g_fBody  = MkFont(14, FW_NORMAL);
    g_fSmall = MkFont(12, FW_NORMAL);
    g_fLabel = MkFont(12, FW_MEDIUM);
    g_fBtn   = MkFont(14, FW_MEDIUM);
    g_fPct   = MkFont(14, FW_MEDIUM);
}

static COLORREF Lighten(COLORREF c, int amt)
{
    int r = GetRValue(c) + amt, g = GetGValue(c) + amt, b = GetBValue(c) + amt;
    if (r > 255) r = 255; if (g > 255) g = 255; if (b > 255) b = 255;
    if (r < 0) r = 0; if (g < 0) g = 0; if (b < 0) b = 0;
    return RGB(r, g, b);
}

static void Txt(HDC dc, int x, int y, const wchar_t *s, HFONT f, COLORREF c)
{
    SelectObject(dc, f);
    SetTextColor(dc, c); SetBkMode(dc, TRANSPARENT);
    TextOutW(dc, x, y, s, (int)wcslen(s));
}

static void TxtR(HDC dc, RECT *box, const wchar_t *s, HFONT f, COLORREF c)
{
    SelectObject(dc, f); SetTextColor(dc, c); SetBkMode(dc, TRANSPARENT);
    RECT r = *box;
    DrawTextW(dc, s, (int)wcslen(s), &r, DT_RIGHT | DT_SINGLELINE | DT_VCENTER | DT_END_ELLIPSIS);
}

/* 圆角矩形（填充 + 可选描边） */
static void RRect(HDC dc, LONG l, LONG t, LONG rr, LONG b, int rad, COLORREF fill, COLORREF stroke, int strokeW)
{
    HBRUSH fb = CreateSolidBrush(fill);
    HPEN pen = strokeW > 0 ? CreatePen(PS_SOLID, strokeW, stroke) : (HPEN)GetStockObject(NULL_PEN);
    HPEN op = (HPEN)SelectObject(dc, pen);
    HBRUSH ob = (HBRUSH)SelectObject(dc, fb);
    RoundRect(dc, l, t, rr + 1, b + 1, rad * 2, rad * 2);
    SelectObject(dc, ob); SelectObject(dc, op);
    DeleteObject(fb);
    if (strokeW > 0) DeleteObject(pen);
}

/* MD3 pill 按钮 */
static void PillBtn(HDC dc, RECT *r, const wchar_t *text, int kind, int hot)
{
    COLORREF bg, fg;
    switch (kind)
    {
    case PILL_FILLED: bg = Lighten(COL_PRIMARY, hot ? 14 : 0); fg = COL_ONPRIMARY; break;
    case PILL_TONAL:  bg = Lighten(COL_SEC_CONT, hot ? -12 : 0); fg = COL_ON_SEC_CONT; break;
    case PILL_TEXT:   bg = hot ? COL_PRI_CONT : COL_SURFACE; fg = hot ? COL_ON_PRI_CONT : COL_PRIMARY; break;
    default:          bg = Lighten(COL_ERR_CONT, hot ? -12 : 0); fg = COL_ON_ERR_CONT; break;
    }
    int rad = (r->bottom - r->top) / 2;
    RRect(dc, r->left, r->top, r->right, r->bottom, rad, bg, 0, 0);
    SelectObject(dc, g_fBtn); SetBkMode(dc, TRANSPARENT); SetTextColor(dc, fg);
    RECT rr = *r;
    DrawTextW(dc, text, (int)wcslen(text), &rr, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
}

/* MD3 复选框 */
static void CheckMd3(HDC dc, RECT *r, int checked, const wchar_t *label, int hot)
{
    int s = 18, top = r->top + 1;
    if (checked)
    {
        RRect(dc, r->left, top, r->left + s, top + s, 3, COL_PRIMARY, 0, 0);
        HPEN pen = CreatePen(PS_SOLID, 2, COL_ONPRIMARY);
        HPEN old = (HPEN)SelectObject(dc, pen);
        MoveToEx(dc, r->left + 4, top + 9, NULL);
        LineTo(dc, r->left + 8, top + 13);
        LineTo(dc, r->left + 14, top + 5);
        SelectObject(dc, old); DeleteObject(pen);
    }
    else
    {
        RRect(dc, r->left, top, r->left + s, top + s, 3, COL_CARD, hot ? COL_ON_SURF : COL_OUTLINE, 2);
    }
    Txt(dc, r->left + 28, r->top + 2, label, g_fBody, checked ? COL_ON_SURF : COL_ON_SURF_VAR);
}

/* MD3 线性进度 */
static void ProgressMd3(HDC dc, RECT *r, int pct, COLORREF barColor)
{
    int rad = (r->bottom - r->top) / 2;
    RRect(dc, r->left, r->top, r->right, r->bottom, rad, COL_SURF_VAR, 0, 0);
    LONG fw = (LONG)((LONGLONG)(r->right - r->left) * pct / 1000);
    if (fw > rad * 2)
        RRect(dc, r->left, r->top, r->left + fw, r->bottom, rad, barColor, 0, 0);
}

static void Card(HDC dc, LONG l, LONG t, LONG rr, LONG b, COLORREF fill)
{
    RRect(dc, l, t, rr, b, 16, fill, COL_OUTLINE_VAR, 1);
}

/* 左侧 NavigationRail */
static void DrawRail(HDC dc, int H)
{
    RECT rail = { 0, 0, RAIL_W, H };
    HBRUSH br = CreateSolidBrush(COL_RAIL);
    FillRect(dc, &rail, br);
    DeleteObject(br);

    /* 品牌方块 + 锁 */
    RRect(dc, 22, 22, 66, 66, 14, COL_PRIMARY, 0, 0);
    HPEN pen = CreatePen(PS_SOLID | PS_GEOMETRIC, 3, COL_ONPRIMARY);
    HPEN old = (HPEN)SelectObject(dc, pen);
    Arc(dc, 35, 34, 53, 52, 35, 43, 53, 43);
    SelectObject(dc, old); DeleteObject(pen);
    RECT body = { 33, 46, 55, 60 };
    HBRUSH wb = CreateSolidBrush(COL_ONPRIMARY);
    HBRUSH ob = (HBRUSH)SelectObject(dc, wb);
    RoundRect(dc, 33, 46, 56, 61, 6, 6);
    SelectObject(dc, ob); DeleteObject(wb);

    Txt(dc, 22, H - 50, L"TideLock", g_fLabel, COL_ON_SEC_CONT);
    Txt(dc, 22, H - 32, L"" VER_TEXT, g_fSmall, COL_ON_SURF_VAR);
}

static void LayoutCtls()
{
    g_ctlCount = 0;
    int H = H_MAIN;
    int by = H - 92;       /* 底部按钮行 y */
    int bh = 40;

    switch (g_page)
    {
    case PAGE_WELCOME:
        AddCtl(BTN_BROWSE, (RECT){ RX - 112, 250, RX, 294 }, L"浏览");
        AddCtl(CHK_AUTOSTART, (RECT){ CX, 322, CX + 460, 346 }, L"开机自启动（后台驻留，解锁窗秒出）");
        AddCtl(CHK_DESKTOP, (RECT){ CX, 356, CX + 320, 380 }, L"创建桌面快捷方式");
        AddCtl(CHK_FORCE6, (RECT){ CX, 390, CX + 420, 414 }, L"强制安装 Win7 兼容版（.NET 6）");
        AddCtl(BTN_INSTALL, (RECT){ RX - 168, by, RX, by + bh }, L"安装");
        AddCtl(BTN_CANCEL, (RECT){ RX - 292, by, RX - 180, by + bh }, L"取消");
        break;
    case PAGE_PROGRESS:
        AddCtl(BTN_NONE, (RECT){0,0,0,0}, NULL);
        break;
    case PAGE_DONE:
        AddCtl(BTN_DONE_RUN, (RECT){ RX - 196, by, RX, by + bh }, L"打开 TideLock");
        AddCtl(BTN_CLOSE, (RECT){ RX - 304, by, RX - 208, by + bh }, L"完成");
        break;
    case PAGE_U_CONFIRM:
        AddCtl(BTN_U_YES, (RECT){ RX - 168, by, RX, by + bh }, L"卸载");
        AddCtl(BTN_U_NO, (RECT){ RX - 292, by, RX - 180, by + bh }, L"取消");
        break;
    case PAGE_U_DONE:
        AddCtl(BTN_CLOSE, (RECT){ RX - 168, by, RX, by + bh }, L"关闭");
        break;
    }
}

static void Paint(HWND hwnd)
{
    PAINTSTRUCT ps;
    HDC dc = BeginPaint(hwnd, &ps);
    RECT rc; GetClientRect(hwnd, &rc);

    HBRUSH bg = CreateSolidBrush(COL_SURFACE);
    FillRect(dc, &rc, bg);
    DeleteObject(bg);

    DrawRail(dc, rc.bottom);

    int by = H_MAIN - 92;
    switch (g_page)
    {
    case PAGE_WELCOME:
    {
        Txt(dc, CX, 36, L"安装 TideLock", g_fH1, COL_ON_SURF);
        Txt(dc, CX, 80, L"潮汐算法 V3 · 双重 AES-256-GCM · PBKDF2 600,000 轮", g_fBody, COL_ON_SURF_VAR);
        Txt(dc, CX, 102, L"全程离线，自带运行环境，Windows 7 ~ 11 开箱即用。", g_fBody, COL_ON_SURF_VAR);

        /* 系统检测卡 */
        Card(dc, CX, 138, RX, 204, COL_CARD);
        Txt(dc, CX + 18, 150, L"检测到系统", g_fLabel, COL_ON_SURF_VAR);
        wchar_t verline[192];
        const wchar_t *variant = (g_force6 || g_isWin7Class) ? L".NET 6 兼容版" : L".NET 10 现代版";
        _snwprintf(verline, 192, L"%s  →  将安装 %s，全自动适配", g_osName, variant);
        Txt(dc, CX + 18, 170, verline, g_fBody, COL_ON_SURF);

        /* 安装位置（filled 文本框样式） */
        Txt(dc, CX, 228, L"安装位置", g_fLabel, COL_ON_SURF_VAR);
        RRect(dc, CX, 250, RX - 124, 294, 12, COL_SURF_VAR, 0, 0);
        {
            RECT d = { CX + 16, 250, RX - 140, 294 };
            SelectObject(dc, g_fBody); SetTextColor(dc, COL_ON_SURF); SetBkMode(dc, TRANSPARENT);
            DrawTextW(dc, g_dir, (int)wcslen(g_dir), &d, DT_SINGLELINE | DT_END_ELLIPSIS | DT_VCENTER);
        }

        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            int hot = (g_hover == c->id);
            if (c->id == BTN_BROWSE) PillBtn(dc, &c->r, c->text, PILL_TONAL, hot);
            else if (c->id == CHK_DESKTOP) CheckMd3(dc, &c->r, g_checkDesktop, c->text, hot);
            else if (c->id == CHK_FORCE6) CheckMd3(dc, &c->r, g_force6, c->text, hot);
            else if (c->id == CHK_AUTOSTART) CheckMd3(dc, &c->r, g_checkAuto, c->text, hot);
            else if (c->id == BTN_INSTALL) PillBtn(dc, &c->r, c->text, PILL_FILLED, hot);
            else if (c->id == BTN_CANCEL) PillBtn(dc, &c->r, c->text, PILL_TEXT, hot);
        }
        break;
    }
    case PAGE_PROGRESS:
    {
        int done = (int)g_installDone;
        const wchar_t *title = done == -1 ? L"安装失败" : (done == 1 ? L"已安装" : L"正在安装…");
        Txt(dc, CX, 36, title, g_fH1, done == -1 ? COL_ERROR : COL_ON_SURF);

        if (done != -1)
        {
            wchar_t pct[16]; _snwprintf(pct, 16, L"%d%%", (int)(g_progress / 10));
            RECT pr = { RX - 100, 40, RX, 72 };
            TxtR(dc, &pr, pct, g_fPct, COL_ON_SURF_VAR);

            RECT bar = { CX, 96, RX, 104 };
            ProgressMd3(dc, &bar, (int)g_progress, done == 1 ? COL_SUCCESS : COL_PRIMARY);

            RECT fl = { CX, 116, RX, 138 };
            SelectObject(dc, g_fSmall); SetTextColor(dc, COL_ON_SURF_VAR); SetBkMode(dc, TRANSPARENT);
            DrawTextW(dc, g_installingFile, (int)wcslen(g_installingFile), &fl, DT_SINGLELINE | DT_END_ELLIPSIS);
        }

        /* 日志卡 */
        Card(dc, CX, 152, RX, H_MAIN - 112, COL_CARD);
        for (int i = 0; i < g_logCount; i++)
            Txt(dc, CX + 18, 166 + i * 24, g_log[i], g_fSmall, COL_ON_SURF_VAR);

        if (done == 1)
        {
            g_page = PAGE_DONE; LayoutCtls();
            InvalidateRect(hwnd, NULL, FALSE);
        }
        else if (done == -1)
        {
            RRect(dc, CX, 72, RX, 140, 16, COL_ERR_CONT, 0, 0);
            {
                RECT e = { CX + 18, 84, RX - 18, 130 };
                SelectObject(dc, g_fBody); SetTextColor(dc, COL_ON_ERR_CONT); SetBkMode(dc, TRANSPARENT);
                DrawTextW(dc, g_errorMsg, (int)wcslen(g_errorMsg), &e, DT_WORDBREAK | DT_VCENTER);
            }
            RECT rb = { RX - 168, by, RX, by + 40 };
            PillBtn(dc, &rb, L"关闭", PILL_TONAL, g_hover == BTN_CLOSE);
            AddCtl(BTN_CLOSE, rb, L"关闭");
        }
        break;
    }
    case PAGE_DONE:
    {
        Txt(dc, CX, 36, L"安装完成", g_fH1, COL_ON_SURF);
        Txt(dc, CX, 80, L"TideLock 已就绪。首次打开需设置主密码，之后为每个应用单独设密码。", g_fBody, COL_ON_SURF_VAR);

        RRect(dc, CX, 116, RX, 232, 16, COL_SEC_CONT, 0, 0);
        Txt(dc, CX + 18, 130, L"推荐", g_fLabel, COL_ON_SEC_CONT);
        Txt(dc, CX + 18, 150, L"打开后在「设置」里开启开机自启动：后台静默驻留，", g_fBody, COL_ON_SEC_CONT);
        Txt(dc, CX + 18, 172, L"双击被锁应用时解锁窗秒出，不再等待程序启动。", g_fBody, COL_ON_SEC_CONT);
        Txt(dc, CX + 18, 198, L"潮汐算法无后门：密码丢失无法找回，请务必牢记。", g_fSmall, COL_ON_SEC_CONT);

        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            int hot = (g_hover == c->id);
            if (c->id == BTN_DONE_RUN) PillBtn(dc, &c->r, c->text, PILL_FILLED, hot);
            else if (c->id == BTN_CLOSE) PillBtn(dc, &c->r, c->text, PILL_TEXT, hot);
        }
        break;
    }
    case PAGE_U_CONFIRM:
    {
        Txt(dc, CX, 36, L"卸载 TideLock", g_fH1, COL_ON_SURF);
        {
            RECT d = { CX, 80, RX, 102 };
            wchar_t dl[256]; _snwprintf(dl, 256, L"安装位置：%s", g_uninstDir);
            SelectObject(dc, g_fBody); SetTextColor(dc, COL_ON_SURF_VAR); SetBkMode(dc, TRANSPARENT);
            DrawTextW(dc, dl, (int)wcslen(dl), &d, DT_SINGLELINE | DT_END_ELLIPSIS);
        }
        Card(dc, CX, 122, RX, 262, COL_CARD);
        Txt(dc, CX + 18, 136, L"将删除", g_fLabel, COL_ON_SURF_VAR);
        Txt(dc, CX + 18, 158, L"·  TideLock 程序文件、快捷方式、自启动项与注册表", g_fBody, COL_ON_SURF);
        Txt(dc, CX + 18, 182, L"·  已锁定应用保持锁定状态（.tidevault 不会被删除）", g_fBody, COL_ON_SURF);
        RRect(dc, CX + 18, 208, RX - 18, 246, 12, COL_ERR_CONT, 0, 0);
        {
            RECT w = { CX + 32, 208, RX - 32, 246 };
            SelectObject(dc, g_fSmall); SetTextColor(dc, COL_ON_ERR_CONT);
            DrawTextW(dc, L"卸载前请先解锁全部应用，否则没有 TideLock 将无法再打开它们。", -1, &w, DT_WORDBREAK | DT_VCENTER);
        }
        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            int hot = (g_hover == c->id);
            if (c->id == BTN_U_YES) PillBtn(dc, &c->r, c->text, PILL_ERROR, hot);
            else if (c->id == BTN_U_NO) PillBtn(dc, &c->r, c->text, PILL_TEXT, hot);
        }
        break;
    }
    case PAGE_U_DONE:
    {
        Txt(dc, CX, 36, L"已卸载", g_fH1, COL_ON_SURF);
        Txt(dc, CX, 80, L"程序目录将在数秒内自动移除。", g_fBody, COL_ON_SURF_VAR);
        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            if (c->id == BTN_CLOSE) PillBtn(dc, &c->r, c->text, PILL_TONAL, g_hover == BTN_CLOSE);
        }
        break;
    }
    }

    EndPaint(hwnd, &ps);
}

/* ---------------- 交互 ---------------- */
static int HitCtl(int x, int y)
{
    for (int i = 0; i < g_ctlCount; i++)
    {
        RECT *r = &g_ctls[i].r;
        if (g_ctls[i].id != BTN_NONE && x >= r->left && x < r->right && y >= r->top && y < r->bottom)
            return g_ctls[i].id;
    }
    return BTN_NONE;
}

static void OnClick(int id)
{
    switch (id)
    {
    case BTN_BROWSE:
    {
        BROWSEINFOW bi; memset(&bi, 0, sizeof(bi));
        bi.hwndOwner = g_hwnd;
        bi.lpszTitle = L"选择安装位置";
        bi.ulFlags = BIF_RETURNONLYFSDIRS | BIF_NEWDIALOGSTYLE | BIF_USENEWUI;
        LPITEMIDLIST pidl = SHBrowseForFolderW(&bi);
        if (pidl)
        {
            wchar_t path[MAX_PATH];
            if (SHGetPathFromIDListW(pidl, path))
                wcsncpy(g_dir, path, MAX_PATH - 1);
            CoTaskMemFree(pidl);
            InvalidateRect(g_hwnd, NULL, FALSE);
        }
        break;
    }
    case CHK_DESKTOP: g_checkDesktop = !g_checkDesktop; InvalidateRect(g_hwnd, NULL, FALSE); break;
    case CHK_FORCE6: g_force6 = !g_force6; InvalidateRect(g_hwnd, NULL, FALSE); break;
    case CHK_AUTOSTART: g_checkAuto = !g_checkAuto; InvalidateRect(g_hwnd, NULL, FALSE); break;
    case BTN_CANCEL: PostQuitMessage(0); break;
    case BTN_CLOSE: PostQuitMessage(0); break;
    case BTN_INSTALL:
        if (!g_dir[0])
        {
            wchar_t base[MAX_PATH];
            if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_LOCAL_APPDATA, NULL, 0, base)))
                _snwprintf(g_dir, MAX_PATH, L"%s\\TideLock", base);
            else wcscpy(g_dir, L"C:\\TideLock");
        }
        if (IsDangerousDir(g_dir))
        {
            MessageBoxW(g_hwnd, L"不能安装到磁盘根目录、系统目录或用户目录根。\n请选择一个专门的文件夹（例如 D:\\TideLock）。",
                        L"TideLock 安装", MB_OK | MB_ICONWARNING);
            break;
        }
        g_page = PAGE_PROGRESS; g_ctlCount = 0;
        g_installDone = 0; g_logCount = 0;
        CreateThread(NULL, 0, InstallThread, NULL, 0, NULL);
        InvalidateRect(g_hwnd, NULL, FALSE);
        break;
    case BTN_DONE_RUN:
    {
        wchar_t exe[MAX_PATH * 2];
        _snwprintf(exe, 2 * MAX_PATH, L"%s\\TideLock.exe", g_dir);
        ShellExecuteW(NULL, L"open", exe, NULL, g_dir, SW_SHOWNORMAL);
        PostQuitMessage(0);
        break;
    }
    case BTN_U_NO: PostQuitMessage(0); break;
    case BTN_U_YES:
        g_page = PAGE_PROGRESS; g_ctlCount = 0;
        g_installDone = 0; g_logCount = 0;
        CreateThread(NULL, 0, UninstallThread, NULL, 0, NULL);
        InvalidateRect(g_hwnd, NULL, FALSE);
        break;
    }
}

/* ---------------- WndProc ---------------- */
LRESULT CALLBACK WndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg)
    {
    case WM_CREATE:
        SetTimer(hwnd, 1, 250, NULL);
        return 0;
    case WM_ERASEBKGND:
        return 1;
    case WM_PAINT:
        Paint(hwnd);
        return 0;
    case WM_TIMER:
        if (wp == 1) InvalidateRect(hwnd, NULL, FALSE);
        return 0;
    case WM_MOUSEMOVE:
    {
        int x = LOWORD(lp) > 0x7FFF ? LOWORD(lp) - 0x10000 : LOWORD(lp);
        int y = HIWORD(lp) > 0x7FFF ? HIWORD(lp) - 0x10000 : HIWORD(lp);
        int h = HitCtl(x, y);
        if (h != g_hover) { g_hover = h; InvalidateRect(hwnd, NULL, FALSE); }
        return 0;
    }
    case WM_LBUTTONDOWN:
    {
        int x = LOWORD(lp) > 0x7FFF ? LOWORD(lp) - 0x10000 : LOWORD(lp);
        int y = HIWORD(lp) > 0x7FFF ? HIWORD(lp) - 0x10000 : HIWORD(lp);
        int id = HitCtl(x, y);
        if (id != BTN_NONE) OnClick(id);
        return 0;
    }
    case WM_SETCURSOR:
        if (g_hover != BTN_NONE && LOWORD(lp) == HTCLIENT) { SetCursor(LoadCursorW(NULL, IDC_HAND)); return TRUE; }
        break;
    case WM_DESTROY:
        KillTimer(hwnd, 1);
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

/* ---------------- WinMain ---------------- */
int WINAPI wWinMain(HINSTANCE hInst, HINSTANCE hPrev, PWSTR cmd, int show)
{
    (void)hPrev; (void)show;
    InitializeCriticalSection(&g_lock);
    DetectOS();
    InitFonts();

    /* 默认安装位置（启动即解析） */
    {
        wchar_t base[MAX_PATH];
        if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_LOCAL_APPDATA, NULL, 0, base)))
            _snwprintf(g_dir, MAX_PATH, L"%s\\TideLock", base);
        else wcscpy(g_dir, L"C:\\TideLock");
    }

    /* --uninstall 模式 */
    if (cmd && wcsstr(cmd, L"--uninstall"))
    {
        g_uninstMode = 1;
        wchar_t d[MAX_PATH * 2];
        DWORD sz = 2 * MAX_PATH, type = 0;
        HKEY k;
        if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\TideLock", 0, KEY_READ, &k) == ERROR_SUCCESS)
        {
            if (RegQueryValueExW(k, L"InstallDir", NULL, &type, (BYTE *)d, &sz) == ERROR_SUCCESS)
                wcsncpy(g_uninstDir, d, 2 * MAX_PATH - 1);
            RegCloseKey(k);
        }
        if (!g_uninstDir[0])
        {
            MessageBoxW(NULL, L"未找到 TideLock 安装信息。", L"卸载", MB_ICONINFORMATION);
            return 0;
        }
        g_page = PAGE_U_CONFIRM;
    }

    /* --silent：无界面安装（自动化测试 / 高级用户） */
    if (cmd && wcsstr(cmd, L"--silent"))
    {
        if (cmd && wcsstr(cmd, L"--uninstall")) { UninstallThread(NULL); return g_installDone == 1 ? 0 : 1; }
        int rc = InstallThread(NULL);
        /* 静默模式日志：写入 %TEMP%\tidelock_install.log 便于排查 */
        {
            wchar_t lp[MAX_PATH * 2]; GetTempPathW(MAX_PATH * 2, lp);
            wcscat(lp, L"tidelock_install.log");
            FILE *lf = _wfopen(lp, L"w");
            if (lf) { fwprintf(lf, L"rc=%d done=%d dir=%s\nmsg=%s\n", rc, (int)g_installDone, g_dir, g_errorMsg); fclose(lf); }
        }
        return g_installDone == 1 ? 0 : (g_installDone == -1 ? 2 : 1);
    }

    LayoutCtls();

    WNDCLASSEXW wc; memset(&wc, 0, sizeof(wc));
    wc.cbSize = sizeof(wc);
    wc.style = CS_HREDRAW | CS_VREDRAW;
    wc.lpfnWndProc = WndProc;
    wc.hInstance = hInst;
    wc.hCursor = LoadCursorW(NULL, IDC_ARROW);
    wc.hIcon = LoadIconW(hInst, MAKEINTRESOURCEW(101));
    wc.hIconSm = wc.hIcon;
    wc.hbrBackground = (HBRUSH)(COLOR_WINDOW + 1);
    wc.lpszClassName = L"TideLockInstaller";
    RegisterClassExW(&wc);

    SetProcessDPIAware();

    RECT wr = { 0, 0, W_MAIN, H_MAIN };
    AdjustWindowRectEx(&wr, WS_OVERLAPPEDWINDOW & ~(WS_MAXIMIZEBOX | WS_THICKFRAME), FALSE, 0);
    g_hwnd = CreateWindowExW(0, wc.lpszClassName,
        L"安装 TideLock",
        WS_OVERLAPPEDWINDOW & ~(WS_MAXIMIZEBOX | WS_THICKFRAME),
        CW_USEDEFAULT, CW_USEDEFAULT, wr.right - wr.left, wr.bottom - wr.top,
        NULL, NULL, hInst, NULL);

    /* Win11：系统圆角（浅色标题栏与 MD3 浅色一致） */
    {
        HMODULE dwm = LoadLibraryW(L"dwmapi.dll");
        if (dwm)
        {
            typedef HRESULT (WINAPI *DwmSetWindowAttribute_t)(HWND, DWORD, LPCVOID, DWORD);
            DwmSetWindowAttribute_t pA = (DwmSetWindowAttribute_t)GetProcAddress(dwm, "DwmSetWindowAttribute");
            if (pA)
            {
                BOOL dark = FALSE;  pA(g_hwnd, 20, &dark, sizeof(dark));
                int  round = 2;     pA(g_hwnd, 33, &round, sizeof(round));
            }
        }
    }

    ShowWindow(g_hwnd, SW_SHOWNORMAL);
    UpdateWindow(g_hwnd);

    MSG msg;
    while (GetMessageW(&msg, NULL, 0, 0) > 0)
    {
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }

    DeleteCriticalSection(&g_lock);
    return (int)msg.wParam;
}
