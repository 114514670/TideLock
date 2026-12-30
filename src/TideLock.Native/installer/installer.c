/* ============================================================
   TideLock Installer —— 原生安装程序（纯 Win32 GDI）
   UI：Material Design 3（Material You）浅色规范
     - 左侧 NavigationRail（品牌 + 版本）
     - 右侧内容区：h1 标题 / tonal 卡片 / filled 路径框 / pill 按钮 / MD3 进度
   - payload（ZIP）附加在自身尾部: payload/net6/… payload/net10/… payload/stub_template.exe
   - 自动检测系统：Win7/8/8.1/Win10 → net6；Win11(build>=22000) → net10
     （.NET 10 不支持普通 Win10 家庭/专业版，避免"不适用于此系统"）
   - 用户级安装（HKCU，无需管理员）；--uninstall 卸载
   ============================================================ */
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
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
#define VER_TEXT "v4.2.2"
#define APP_VER   "4.2.2"

enum { PAGE_WELCOME, PAGE_PROGRESS, PAGE_DONE,
       PAGE_U_CONFIRM, PAGE_U_DONE };
enum { BTN_NONE, BTN_BROWSE, BTN_INSTALL, BTN_CANCEL, BTN_DONE_RUN, BTN_CLOSE,
       BTN_U_YES, BTN_U_NO, BTN_U_OPEN, CHK_DESKTOP, CHK_FORCE6, CHK_AUTOSTART, CHK_REMOVEDATA };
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
static int g_keepData = 1;            /* 卸载时默认保留数据（已锁定文件靠它解锁） */
static int g_prevInstall = 0;         /* 检测到旧版本 */

/* ---------------- DPI 缩放 ----------------
   所有布局/绘制坐标都按 96 DPI 逻辑值写，统一乘 g_scale；
   字体高度同样按逻辑像素算，任何缩放比例下都清晰、不再整窗重绘闪烁。 */
static double g_scale = 1.0;
static int LG(int v) { return (int)(v * g_scale + 0.5); }

static void FillS(HDC dc, int l, int t, int r, int b, COLORREF c)
{
    RECT rc; rc.left = LG(l); rc.top = LG(t); rc.right = LG(r); rc.bottom = LG(b);
    HBRUSH br = CreateSolidBrush(c);
    FillRect(dc, &rc, br);
    DeleteObject(br);
}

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
    /* Win11 的内核主版本仍是 10.0，需以 build >= 22000 区分。
       关键修复：.NET 10 仅支持 Windows 10 LTSC/Enterprise 版，普通 Win10 家庭/专业版
       运行 .NET 10 自包含程序会被系统拒绝（提示"不适用于此系统"）。
       因此 Win7/8/8.1/Win10 统一走 .NET 6 兼容版，只有 Win11 才走 .NET 10 现代版。 */
    if (vi.dwMajorVersion == 10)
    {
        if (vi.dwBuildNumber >= 22000) wcscpy(g_osName, L"Windows 11");
        else _snwprintf(g_osName, 64, L"Windows 10 (build %lu)", vi.dwBuildNumber);
    }
    else if (vi.dwMajorVersion == 6 && vi.dwMinorVersion == 3) wcscpy(g_osName, L"Windows 8.1");
    else if (vi.dwMajorVersion == 6 && vi.dwMinorVersion == 2) wcscpy(g_osName, L"Windows 8");
    else if (vi.dwMajorVersion == 6 && vi.dwMinorVersion == 1) wcscpy(g_osName, L"Windows 7");
    else _snwprintf(g_osName, 64, L"Windows %lu.%lu", vi.dwMajorVersion, vi.dwMinorVersion);
    g_isWin7Class = !(vi.dwMajorVersion == 10 && vi.dwBuildNumber >= 22000);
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
/* IShellLinkW = 000214F9（000214EE 是 IShellLinkA：会把宽字符路径按 ANSI 读成单字母，
   这正是旧版快捷方式指向 "D" 的根因） */
static const IID   IID_IShellLinkW_  = {0x000214F9,0x0000,0x0000,{0xC0,0x00,0x00,0x00,0x00,0x00,0x00,0x46}};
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
            psl->lpVtbl->SetIconLocation(psl, target, 0);
            {
                wchar_t dir[MAX_PATH * 2];
                wcsncpy(dir, target, 2 * MAX_PATH - 1);
                wchar_t *slash = wcsrchr(dir, L'\\');
                if (slash) { *slash = 0; psl->lpVtbl->SetWorkingDirectory(psl, dir); }
            }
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
        RegSetValueExW(k, L"Version", 0, REG_SZ, (BYTE *)L"" APP_VER, (DWORD)((wcslen(L"" APP_VER) + 1) * 2));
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
        const wchar_t *disp = L"TideLock 潮汐应用锁";
        DWORD estKb = 0;
        {
            /* 估算占用：安装目录里所有文件大小 */
            WIN32_FIND_DATAW fd; HANDLE hf;
            wchar_t pat[MAX_PATH * 2];
            _snwprintf(pat, 2 * MAX_PATH, L"%s\\*", g_dir);
            hf = FindFirstFileW(pat, &fd);
            if (hf != INVALID_HANDLE_VALUE)
            {
                do {
                    if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY))
                        estKb += (DWORD)(((unsigned long long)fd.nFileSizeHigh << 32 | fd.nFileSizeLow) / 1024);
                } while (FindNextFileW(hf, &fd));
                FindClose(hf);
            }
        }
        SYSTEMTIME st; GetLocalTime(&st);
        wchar_t date[16]; _snwprintf(date, 16, L"%04d%02d%02d", st.wYear, st.wMonth, st.wDay);
        DWORD noMod = 1;

        RegSetValueExW(k, L"DisplayName", 0, REG_SZ, (BYTE *)disp, (DWORD)((wcslen(disp) + 1) * 2));
        RegSetValueExW(k, L"DisplayVersion", 0, REG_SZ, (BYTE *)L"" APP_VER, (DWORD)((wcslen(L"" APP_VER) + 1) * 2));
        RegSetValueExW(k, L"Publisher", 0, REG_SZ, (BYTE *)L"陈某人", (DWORD)((wcslen(L"陈某人") + 1) * 2));
        RegSetValueExW(k, L"DisplayIcon", 0, REG_SZ, (BYTE *)exePath, (DWORD)((wcslen(exePath) + 1) * 2));
        RegSetValueExW(k, L"UninstallString", 0, REG_SZ, (BYTE *)ucmd, (DWORD)((wcslen(ucmd) + 1) * 2));
        RegSetValueExW(k, L"QuietUninstallString", 0, REG_SZ, (BYTE *)ucmd, (DWORD)((wcslen(ucmd) + 1) * 2));
        RegSetValueExW(k, L"InstallLocation", 0, REG_SZ, (BYTE *)g_dir, (DWORD)((wcslen(g_dir) + 1) * 2));
        RegSetValueExW(k, L"InstallDate", 0, REG_SZ, (BYTE *)date, (DWORD)((wcslen(date) + 1) * 2));
        RegSetValueExW(k, L"EstimatedSize", 0, REG_DWORD, (BYTE *)&estKb, sizeof(estKb));
        RegSetValueExW(k, L"NoModify", 0, REG_DWORD, (BYTE *)&noMod, sizeof(noMod));
        RegSetValueExW(k, L"NoRepair", 0, REG_DWORD, (BYTE *)&noMod, sizeof(noMod));
        RegCloseKey(k);
    }
    logw(L"卸载项已注册");

    InterlockedExchange(&g_progress, 1000);
    InterlockedExchange(&g_installDone, 1);
    InvalidateRect(g_hwnd, NULL, FALSE);
    mz_zip_reader_end(&z);
    return 0;
}

/* ---------------- 目录清理小工具 ---------------- */
/* 立即递归删除目录（Shell 静默，不弹确认） */
static void DeleteDirNow(const wchar_t *dir)
{
    if (!dir || !dir[0]) return;
    wchar_t buf[MAX_PATH * 4 + 2];
    wcsncpy(buf, dir, MAX_PATH * 4);
    size_t n = wcslen(buf);
    buf[n] = 0; buf[n + 1] = 0;              /* 双 NUL 结尾 */
    SHFILEOPSTRUCTW op; memset(&op, 0, sizeof(op));
    op.wFunc = FO_DELETE;
    op.pFrom = buf;
    op.fFlags = FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_NOCONFIRMMKDIR;
    SHFileOperationW(&op);
}

/* 删掉安装目录里除"正在运行的自己"以外的内容，减少残留 */
static void DeleteDirContentsExceptSelf(const wchar_t *dir)
{
    wchar_t self[MAX_PATH * 2];
    if (!GetModuleFileNameW(NULL, self, 2 * MAX_PATH)) self[0] = 0;

    wchar_t pat[MAX_PATH * 2];
    _snwprintf(pat, 2 * MAX_PATH, L"%s\\*", dir);
    WIN32_FIND_DATAW fd;
    HANDLE hf = FindFirstFileW(pat, &fd);
    if (hf == INVALID_HANDLE_VALUE) return;
    do
    {
        if (wcscmp(fd.cFileName, L".") == 0 || wcscmp(fd.cFileName, L"..") == 0) continue;
        wchar_t p[MAX_PATH * 2];
        _snwprintf(p, 2 * MAX_PATH, L"%s\\%s", dir, fd.cFileName);
        if (self[0] && _wcsicmp(p, self) == 0) continue;
        if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) DeleteDirNow(p);
        else { SetFileAttributesW(p, FILE_ATTRIBUTE_NORMAL); DeleteFileW(p); }
    } while (FindNextFileW(hf, &fd));
    FindClose(hf);
}

/* 进程退出后再重试删目录（自己的 exe 无法删除，交给批处理） */
static void ScheduleRemoveDir(const wchar_t *dir)
{
    wchar_t bat[MAX_PATH * 2];
    DWORD n = GetTempPathW(MAX_PATH, bat);
    if (n == 0 || n > MAX_PATH) return;
    wcscat(bat, L"tidelock_uninstall.bat");

    FILE *f = _wfopen(bat, L"w");
    if (!f) return;
    fwprintf(f,
        L"@echo off\r\n"
        L"set n=0\r\n"
        L":loop\r\n"
        L"set /a n+=1\r\n"
        L"ping -n 2 127.0.0.1 >nul\r\n"
        L"rmdir /s /q \"%ls\" 2>nul\r\n"
        L"if not exist \"%ls\\*\" goto done\r\n"
        L"if %%n%% lss 15 goto loop\r\n"
        L":done\r\n"
        L"del /f /q \"%%~f0\" >nul 2>nul\r\n",
        dir, dir);
    fclose(f);

    wchar_t cmd[MAX_PATH * 4];
    _snwprintf(cmd, 4 * MAX_PATH, L"cmd.exe /C \"%s\"", bat);
    STARTUPINFOW si; memset(&si, 0, sizeof(si)); si.cb = sizeof(si);
    PROCESS_INFORMATION pi; memset(&pi, 0, sizeof(pi));
    CreateProcessW(NULL, cmd, NULL, NULL, FALSE, CREATE_NO_WINDOW, NULL, NULL, &si, &pi);
    if (pi.hProcess) CloseHandle(pi.hProcess);
    if (pi.hThread) CloseHandle(pi.hThread);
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
    /* 老版本/误装到全局时可能残留 HKLM 项（无权限会静默失败） */
    RegDeleteTreeW(HKEY_LOCAL_MACHINE, L"Software\\TideLock");
    RegDeleteTreeW(HKEY_LOCAL_MACHINE, L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\TideLock");
    RegDeleteTreeW(HKEY_LOCAL_MACHINE, L"Software\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\TideLock");
    logw(L"注册表已清理");
    InterlockedExchange(&g_progress, 500);

    /* 数据目录（可选）：锁定记录、密码提示、图标缓存 */
    if (!g_keepData)
    {
        wchar_t base[MAX_PATH * 2], data[MAX_PATH * 2];
        if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_LOCAL_APPDATA, NULL, 0, base)))
        {
            _snwprintf(data, 2 * MAX_PATH, L"%s\\TideLock", base);
            DeleteDirNow(data);
            logw(L"数据目录已删除");
        }
    }
    else logw(L"数据目录已保留");
    InterlockedExchange(&g_progress, 650);

    /* 只删"确属 TideLock 安装"的目录：非系统目录 + 里面有 uninstall.exe/TideLock.exe */
    wchar_t marker[MAX_PATH * 2];
    _snwprintf(marker, 2 * MAX_PATH, L"%s\\uninstall.exe", g_uninstDir);
    wchar_t exeMark[MAX_PATH * 2];
    _snwprintf(exeMark, 2 * MAX_PATH, L"%s\\TideLock.exe", g_uninstDir);
    if (!g_uninstDir[0] || IsDangerousDir(g_uninstDir) ||
        (GetFileAttributesW(marker) == INVALID_FILE_ATTRIBUTES && GetFileAttributesW(exeMark) == INVALID_FILE_ATTRIBUTES))
    {
        logw(L"安装目录不含 TideLock 文件，已跳过删除");
    }
    else
    {
        /* 先尽量删掉除自身以外的文件，剩下由批处理在进程退出后重试删除 */
        DeleteDirContentsExceptSelf(g_uninstDir);
        ScheduleRemoveDir(g_uninstDir);
        logw(L"程序目录将在退出后自动移除");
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
    /* px 是逻辑像素（96 DPI），负值 = 字符高度；乘 4/3 保持原来"磅"观感 */
    int h = -(int)(px * 4.0 / 3.0 * g_scale + 0.5);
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
    TextOutW(dc, LG(x), LG(y), s, (int)wcslen(s));
}

/* 逻辑矩形版 DrawText */
static void DText(HDC dc, RECT *box, const wchar_t *s, HFONT f, COLORREF c, UINT flags)
{
    SelectObject(dc, f); SetTextColor(dc, c); SetBkMode(dc, TRANSPARENT);
    RECT r; r.left = LG(box->left); r.top = LG(box->top);
    r.right = LG(box->right); r.bottom = LG(box->bottom);
    DrawTextW(dc, s, (int)wcslen(s), &r, flags);
}

static void TxtR(HDC dc, RECT *box, const wchar_t *s, HFONT f, COLORREF c)
{
    DText(dc, box, s, f, c, DT_RIGHT | DT_SINGLELINE | DT_VCENTER | DT_END_ELLIPSIS);
}

/* 圆角矩形（填充 + 可选描边） */
static void RRect(HDC dc, LONG l, LONG t, LONG rr, LONG b, int rad, COLORREF fill, COLORREF stroke, int strokeW)
{
    HBRUSH fb = CreateSolidBrush(fill);
    HPEN pen = strokeW > 0 ? CreatePen(PS_SOLID, LG(strokeW) < 1 ? 1 : LG(strokeW), stroke)
                           : (HPEN)GetStockObject(NULL_PEN);
    HPEN op = (HPEN)SelectObject(dc, pen);
    HBRUSH ob = (HBRUSH)SelectObject(dc, fb);
    RoundRect(dc, LG(l), LG(t), LG(rr) + 1, LG(b) + 1, LG(rad) * 2, LG(rad) * 2);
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
        HPEN pen = CreatePen(PS_SOLID, LG(2), COL_ONPRIMARY);
        HPEN old = (HPEN)SelectObject(dc, pen);
        MoveToEx(dc, LG(r->left + 4), LG(top + 9), NULL);
        LineTo(dc, LG(r->left + 8), LG(top + 13));
        LineTo(dc, LG(r->left + 14), LG(top + 5));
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
    FillS(dc, 0, 0, RAIL_W, (int)(H / g_scale + 0.5), COL_RAIL);

    /* 品牌方块 + 锁 */
    RRect(dc, 22, 22, 66, 66, 14, COL_PRIMARY, 0, 0);
    HPEN pen = CreatePen(PS_SOLID | PS_GEOMETRIC, LG(3), COL_ONPRIMARY);
    HPEN old = (HPEN)SelectObject(dc, pen);
    Arc(dc, LG(35), LG(34), LG(53), LG(52), LG(35), LG(43), LG(53), LG(43));
    SelectObject(dc, old); DeleteObject(pen);
    HBRUSH wb = CreateSolidBrush(COL_ONPRIMARY);
    HBRUSH ob = (HBRUSH)SelectObject(dc, wb);
    RoundRect(dc, LG(33), LG(46), LG(56), LG(61), LG(6), LG(6));
    SelectObject(dc, ob); DeleteObject(wb);

    /* 竖排品牌名（放在 rail 底部，H 是物理像素） */
    Txt(dc, 20, (int)(H / g_scale) - 52, L"TideLock", g_fLabel, COL_ON_SEC_CONT);
    Txt(dc, 20, (int)(H / g_scale) - 32, L"" VER_TEXT, g_fSmall, COL_ON_SURF_VAR);
}

static void LayoutCtls()
{
    g_ctlCount = 0;
    int H = H_MAIN;
    int by = H - 84;       /* 底部按钮行 y */
    int bh = 40;

    switch (g_page)
    {
    case PAGE_WELCOME:
        AddCtl(BTN_BROWSE, (RECT){ RX - 104, 306, RX, 350 }, L"浏览…");
        AddCtl(CHK_AUTOSTART, (RECT){ CX, 366, CX + 470, 390 }, L"开机自启动（后台驻留，解锁窗秒出）");
        AddCtl(CHK_DESKTOP, (RECT){ CX, 394, CX + 330, 418 }, L"创建桌面快捷方式");
        AddCtl(CHK_FORCE6, (RECT){ CX, 422, CX + 430, 446 }, L"强制安装 Win7 兼容版（.NET 6）");
        AddCtl(BTN_INSTALL, (RECT){ RX - 168, by, RX, by + bh }, L"安装");
        AddCtl(BTN_CANCEL, (RECT){ RX - 292, by, RX - 180, by + bh }, L"取消");
        break;
    case PAGE_PROGRESS:
        if (g_installDone == -1)
            AddCtl(BTN_CLOSE, (RECT){ RX - 168, by, RX, by + bh }, L"关闭");
        break;
    case PAGE_DONE:
        AddCtl(BTN_DONE_RUN, (RECT){ RX - 192, by, RX, by + bh }, L"打开 TideLock");
        AddCtl(BTN_U_OPEN, (RECT){ RX - 300, by, RX - 200, by + bh }, L"打开目录");
        AddCtl(BTN_CLOSE, (RECT){ RX - 408, by, RX - 308, by + bh }, L"完成");
        break;
    case PAGE_U_CONFIRM:
        AddCtl(CHK_REMOVEDATA, (RECT){ CX, 256, CX + 500, 280 }, L"同时删除数据目录（锁定记录、密码提示、图标缓存）");
        AddCtl(BTN_U_YES, (RECT){ RX - 168, by, RX, by + bh }, L"卸载");
        AddCtl(BTN_U_NO, (RECT){ RX - 292, by, RX - 180, by + bh }, L"取消");
        break;
    case PAGE_U_DONE:
        AddCtl(BTN_U_OPEN, (RECT){ RX - 288, by, RX - 176, by + bh }, L"打开数据目录");
        AddCtl(BTN_CLOSE, (RECT){ RX - 168, by, RX, by + bh }, L"关闭");
        break;
    }
}

static void SetPage(int p)
{
    g_page = p;
    LayoutCtls();
    if (g_hwnd) InvalidateRect(g_hwnd, NULL, FALSE);
}

/* 锁形图标（画在 sz x sz 逻辑框内） */
static void DrawLockGlyph(HDC dc, int x, int y, int sz, COLORREF fg)
{
    int bw = sz * 60 / 100, bx = x + (sz - bw) / 2;
    int bodyTop = y + sz * 46 / 100, bodyH = sz * 52 / 100;
    int shW = sz * 40 / 100, shX = x + (sz - shW) / 2;
    int shTop = y + sz * 14 / 100, shBottom = bodyTop + sz * 10 / 100;
    int pw = sz / 12; if (pw < 2) pw = 2;

    HPEN pen = CreatePen(PS_SOLID | PS_GEOMETRIC, LG(pw), fg);
    HPEN op = (HPEN)SelectObject(dc, pen);
    HBRUSH ob = (HBRUSH)SelectObject(dc, GetStockObject(NULL_BRUSH));
    Arc(dc, LG(shX), LG(shTop), LG(shX + shW), LG(shBottom),
        LG(shX), LG((shTop + shBottom) / 2), LG(shX + shW), LG((shTop + shBottom) / 2));
    SelectObject(dc, ob); SelectObject(dc, op); DeleteObject(pen);

    HBRUSH wb = CreateSolidBrush(fg);
    HBRUSH o2 = (HBRUSH)SelectObject(dc, wb);
    RoundRect(dc, LG(bx), LG(bodyTop), LG(bx + bw), LG(bodyTop + bodyH), LG(sz / 8), LG(sz / 8));
    SelectObject(dc, o2); DeleteObject(wb);
}

/* 小胶囊标签，返回占用的宽度（便于横向排列） */
static int DrawChip(HDC dc, int x, int y, const wchar_t *text, COLORREF bg, COLORREF fg)
{
    int w = 24 + (int)wcslen(text) * 12 + 24;
    RRect(dc, x, y, x + w, y + 26, 13, bg, 0, 0);
    RECT r; r.left = x; r.top = y; r.right = x + w; r.bottom = y + 26;
    DText(dc, &r, text, g_fSmall, fg, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
    return w;
}

static void PaintPage(HDC dc, int cw, int ch)
{
    (void)cw; (void)ch;
    int by = H_MAIN - 84;
    int bh = 40;

    switch (g_page)
    {
    /* ==================== 安装 · 欢迎 ==================== */
    case PAGE_WELCOME:
    {
        Txt(dc, CX, 30, L"安装 TideLock", g_fH1, COL_ON_SURF);
        Txt(dc, CX, 76, L"潮汐算法 V4 · 双重 AES-256-GCM · PBKDF2 600,000 轮 · 任意文件无大小限制 · 全程离线", g_fBody, COL_ON_SURF_VAR);

        /* Hero */
        Card(dc, CX, 106, RX, 204, COL_CARD);
        RRect(dc, CX + 20, 126, CX + 76, 182, 16, COL_PRIMARY, 0, 0);
        DrawLockGlyph(dc, CX + 32, 136, 36, COL_ONPRIMARY);
        Txt(dc, CX + 94, 122, L"潮汐应用锁 TideLock", g_fH2, COL_ON_SURF);
        Txt(dc, CX + 94, 154, L"任意文件加密为 .TideLock：没有密码，原文件就不存在。", g_fSmall, COL_ON_SURF_VAR);
        {
            int x = CX + 94;
            x += DrawChip(dc, x, 176, L"真实加密", COL_PRI_CONT, COL_ON_PRI_CONT) + 8;
            x += DrawChip(dc, x, 176, L"系统应用列表", COL_SEC_CONT, COL_ON_SEC_CONT) + 8;
            DrawChip(dc, x, 176, L"篡改告警", COL_SEC_CONT, COL_ON_SEC_CONT);
        }

        /* 系统检测 */
        Card(dc, CX, 216, RX, 274, COL_CARD);
        Txt(dc, CX + 18, 228, L"检测到系统", g_fLabel, COL_ON_SURF_VAR);
        {
            wchar_t line[256];
            const wchar_t *variant = (g_force6 || g_isWin7Class) ? L".NET 6 兼容版" : L".NET 10 现代版";
            _snwprintf(line, 256, L"%s  →  将安装 %s（全自动适配，无需联网）", g_osName, variant);
            Txt(dc, CX + 18, 248, line, g_fBody, COL_ON_SURF);
        }

        /* 安装位置 */
        Txt(dc, CX, 288, L"安装位置", g_fLabel, COL_ON_SURF_VAR);
        RRect(dc, CX, 306, RX - 112, 350, 12, COL_SURF_VAR, 0, 0);
        {
            RECT d; d.left = CX + 16; d.top = 306; d.right = RX - 124; d.bottom = 350;
            DText(dc, &d, g_dir, g_fBody, COL_ON_SURF, DT_SINGLELINE | DT_VCENTER | DT_END_ELLIPSIS);
        }
        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            int hot = (g_hover == c->id);
            if (c->id == BTN_BROWSE) PillBtn(dc, &c->r, c->text, PILL_TONAL, hot);
        }

        /* 选项 */
        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            int hot = (g_hover == c->id);
            if (c->id == CHK_DESKTOP) CheckMd3(dc, &c->r, g_checkDesktop, c->text, hot);
            else if (c->id == CHK_FORCE6) CheckMd3(dc, &c->r, g_force6, c->text, hot);
            else if (c->id == CHK_AUTOSTART) CheckMd3(dc, &c->r, g_checkAuto, c->text, hot);
        }

        /* 底部按钮 */
        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            int hot = (g_hover == c->id);
            if (c->id == BTN_INSTALL) PillBtn(dc, &c->r, c->text, PILL_FILLED, hot);
            else if (c->id == BTN_CANCEL) PillBtn(dc, &c->r, c->text, PILL_TEXT, hot);
        }

        Txt(dc, CX, by + 54, L"作者：陈某人 · CC BY-NC-SA 4.0 · 卸载前请先解除全部锁定", g_fSmall, COL_OUTLINE);
        break;
    }

    /* ==================== 安装/卸载 · 进度 ==================== */
    case PAGE_PROGRESS:
    {
        int done = (int)g_installDone;
        const wchar_t *title;
        if (done == -1) title = g_uninstMode ? L"卸载失败" : L"安装失败";
        else if (done == 1) title = L"正在收尾…";
        else title = g_uninstMode ? L"正在卸载…" : L"正在安装…";
        Txt(dc, CX, 30, title, g_fH1, done == -1 ? COL_ERROR : COL_ON_SURF);
        Txt(dc, CX, 76, g_uninstMode ? L"正在移除程序文件、快捷方式与注册表项。"
                                     : L"正在释放运行环境与主程序，全程离线。", g_fBody, COL_ON_SURF_VAR);

        if (done != -1)
        {
            wchar_t pct[16]; _snwprintf(pct, 16, L"%d%%", (int)(g_progress / 10));
            RECT pr; pr.left = RX - 110; pr.top = 34; pr.right = RX; pr.bottom = 66;
            TxtR(dc, &pr, pct, g_fPct, COL_ON_SURF_VAR);

            RECT bar; bar.left = CX; bar.top = 104; bar.right = RX; bar.bottom = 112;
            ProgressMd3(dc, &bar, (int)g_progress, done == 1 ? COL_SUCCESS : COL_PRIMARY);

            RECT fl; fl.left = CX; fl.top = 122; fl.right = RX; fl.bottom = 146;
            DText(dc, &fl, g_installingFile, g_fSmall, COL_ON_SURF_VAR, DT_SINGLELINE | DT_END_ELLIPSIS);
        }

        if (done == -1)
        {
            RRect(dc, CX, 158, RX, 280, 16, COL_ERR_CONT, 0, 0);
            RECT e; e.left = CX + 18; e.top = 168; e.right = RX - 18; e.bottom = 270;
            DText(dc, &e, g_errorMsg, g_fBody, COL_ON_ERR_CONT, DT_WORDBREAK | DT_VCENTER);
        }
        else
        {
            Card(dc, CX, 158, RX, H_MAIN - 108, COL_CARD);
            for (int i = 0; i < g_logCount; i++)
                Txt(dc, CX + 18, 174 + i * 24, g_log[i], g_fSmall, COL_ON_SURF_VAR);
        }
        break;
    }

    /* ==================== 安装 · 完成 ==================== */
    case PAGE_DONE:
    {
        Txt(dc, CX, 30, L"安装完成", g_fH1, COL_ON_SURF);
        Txt(dc, CX, 76, L"TideLock 已就绪。首次打开需设置主密码，之后为每个应用单独设密码。", g_fBody, COL_ON_SURF_VAR);

        RRect(dc, CX, 108, RX, 268, 16, COL_SEC_CONT, 0, 0);
        Txt(dc, CX + 20, 122, L"接下来", g_fLabel, COL_ON_SEC_CONT);
        Txt(dc, CX + 20, 146, L"1. 应用列表直接读取本机已安装应用，不需要手动找 EXE", g_fBody, COL_ON_SEC_CONT);
        Txt(dc, CX + 20, 172, L"2. 「添加文件」可加密任意类型文件，生成 原文件名.TideLock", g_fBody, COL_ON_SEC_CONT);
        Txt(dc, CX + 20, 198, L"3. 双击被锁应用 → 输密码 → 自动还原启动，退出后自动重新加密", g_fBody, COL_ON_SEC_CONT);
        Txt(dc, CX + 20, 224, L"4. 封印或看门程序被改动 → 自动弹密码框确认并恢复保护", g_fBody, COL_ON_SEC_CONT);

        RRect(dc, CX, 282, RX, 326, 12, COL_ERR_CONT, 0, 0);
        {
            RECT w; w.left = CX + 16; w.top = 282; w.right = RX - 16; w.bottom = 326;
            DText(dc, &w, L"潮汐算法无后门：忘记密码 = 数据无法恢复，请务必牢记主密码。",
                  g_fSmall, COL_ON_ERR_CONT, DT_SINGLELINE | DT_VCENTER);
        }

        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            int hot = (g_hover == c->id);
            if (c->id == BTN_DONE_RUN) PillBtn(dc, &c->r, c->text, PILL_FILLED, hot);
            else if (c->id == BTN_CLOSE) PillBtn(dc, &c->r, c->text, PILL_TEXT, hot);
            else if (c->id == BTN_U_OPEN) PillBtn(dc, &c->r, c->text, PILL_TEXT, hot);
        }
        break;
    }

    /* ==================== 卸载 · 确认 ==================== */
    case PAGE_U_CONFIRM:
    {
        Txt(dc, CX, 30, L"卸载 TideLock", g_fH1, COL_ON_SURF);
        {
            wchar_t dl[512];
            _snwprintf(dl, 512, L"安装位置：%s", g_uninstDir);
            RECT d; d.left = CX; d.top = 76; d.right = RX; d.bottom = 100;
            DText(dc, &d, dl, g_fBody, COL_ON_SURF_VAR, DT_SINGLELINE | DT_END_ELLIPSIS);
        }

        Card(dc, CX, 112, RX, 244, COL_CARD);
        Txt(dc, CX + 18, 126, L"将删除", g_fLabel, COL_ON_SURF_VAR);
        Txt(dc, CX + 18, 148, L"·  程序文件、开始菜单与桌面快捷方式", g_fBody, COL_ON_SURF);
        Txt(dc, CX + 18, 174, L"·  开机自启项、注册表安装信息与卸载项", g_fBody, COL_ON_SURF);
        Txt(dc, CX + 18, 200, L"·  正在运行的 TideLock 进程会被关闭", g_fBody, COL_ON_SURF);

        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            if (c->id == CHK_REMOVEDATA)
                CheckMd3(dc, &c->r, !g_keepData, c->text, g_hover == c->id);
        }

        RRect(dc, CX, 288, RX, 356, 12, COL_ERR_CONT, 0, 0);
        {
            RECT w; w.left = CX + 16; w.top = 294; w.right = RX - 16; w.bottom = 350;
            DText(dc, &w,
                  g_keepData
                    ? L"已锁定文件仍保持 .TideLock 加密状态：重新安装后用原密码即可解锁。\n数据目录（锁定记录）会保留。"
                    : L"已锁定文件仍保持 .TideLock 加密状态。\n你勾选了删除数据目录：锁定记录、密码提示与图标缓存会被清除，重新安装后需手动重新登记。",
                  g_fSmall, COL_ON_ERR_CONT, DT_WORDBREAK | DT_VCENTER);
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

    /* ==================== 卸载 · 完成 ==================== */
    case PAGE_U_DONE:
    {
        Txt(dc, CX, 30, L"已卸载", g_fH1, COL_ON_SURF);
        Txt(dc, CX, 76, L"程序文件、快捷方式与注册表项已清理。", g_fBody, COL_ON_SURF_VAR);
        Txt(dc, CX, 116, g_keepData ? L"数据目录已保留：%LocalAppData%\\TideLock"
                                    : L"数据目录已删除：%LocalAppData%\\TideLock", g_fBody, COL_ON_SURF);
        Txt(dc, CX, 148, L"已锁定的应用仍是 .TideLock 封印状态，重新安装后凭原密码即可解锁。", g_fSmall, COL_ON_SURF_VAR);
        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            int hot = (g_hover == c->id);
            if (c->id == BTN_CLOSE) PillBtn(dc, &c->r, c->text, PILL_TONAL, hot);
            else if (c->id == BTN_U_OPEN) PillBtn(dc, &c->r, c->text, PILL_TEXT, hot);
        }
        break;
    }
    }
}

static void Paint(HWND hwnd)
{
    PAINTSTRUCT ps;
    HDC dc = BeginPaint(hwnd, &ps);
    RECT rc; GetClientRect(hwnd, &rc);
    int w = rc.right - rc.left, h = rc.bottom - rc.top;
    if (w <= 0 || h <= 0) { EndPaint(hwnd, &ps); return; }

    /* 双缓冲：整页画进内存位图，最后一次 BitBlt —— 不再一闪一闪 */
    HDC mem = CreateCompatibleDC(dc);
    HBITMAP bmp = CreateCompatibleBitmap(dc, w, h);
    HGDIOBJ old = SelectObject(mem, bmp);

    FillS(mem, 0, 0, (int)(w / g_scale + 0.5), (int)(h / g_scale + 0.5), COL_SURFACE);
    DrawRail(mem, h);
    PaintPage(mem, w, h);

    BitBlt(dc, 0, 0, w, h, mem, 0, 0, SRCCOPY);
    SelectObject(mem, old);
    DeleteObject(bmp);
    DeleteDC(mem);
    EndPaint(hwnd, &ps);
}

/* ---------------- 交互 ---------------- */
/* 物理坐标 → 逻辑坐标（96 DPI） */
static void MousePos(LPARAM lp, int *px, int *py)
{
    int x = (short)LOWORD(lp), y = (short)HIWORD(lp);
    *px = (int)(x / g_scale + 0.5);
    *py = (int)(y / g_scale + 0.5);
}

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
    case CHK_REMOVEDATA: g_keepData = !g_keepData; InvalidateRect(g_hwnd, NULL, FALSE); break;
    case BTN_CANCEL: PostQuitMessage(0); break;
    case BTN_CLOSE: PostQuitMessage(0); break;
    case BTN_U_OPEN:
    {
        wchar_t base[MAX_PATH * 2], target[MAX_PATH * 2];
        if (g_uninstMode)
        {
            if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_LOCAL_APPDATA, NULL, 0, base)))
                _snwprintf(target, 2 * MAX_PATH, L"%s\\TideLock", base);
            else
                wcscpy(target, L"%LOCALAPPDATA%\\TideLock");
            ShellExecuteW(NULL, L"open", target, NULL, NULL, SW_SHOWNORMAL);
        }
        else
        {
            ShellExecuteW(NULL, L"open", g_dir, NULL, NULL, SW_SHOWNORMAL);
        }
        break;
    }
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
            MessageBoxW(g_hwnd, L"不能安装到磁盘根目录、系统目录或用户目录根。\n请选择一个专门的文件夹（例如 D:\\潮汐应用锁）。",
                        L"TideLock 安装", MB_OK | MB_ICONWARNING);
            break;
        }
        g_installDone = 0; g_logCount = 0;
        SetPage(PAGE_PROGRESS);
        CreateThread(NULL, 0, InstallThread, NULL, 0, NULL);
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
        g_installDone = 0; g_logCount = 0;
        SetPage(PAGE_PROGRESS);
        CreateThread(NULL, 0, UninstallThread, NULL, 0, NULL);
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
        /* 只在进度页刷新（每 250ms），其余页面不重绘 → 不再整窗闪烁 */
        if (wp == 1 && g_page == PAGE_PROGRESS)
        {
            if (g_installDone == 1) SetPage(g_uninstMode ? PAGE_U_DONE : PAGE_DONE);
            else
            {
                if (g_installDone == -1) LayoutCtls();     /* 失败态补一个"关闭"按钮 */
                InvalidateRect(hwnd, NULL, FALSE);
            }
        }
        return 0;
    case WM_MOUSEMOVE:
    {
        int x, y; MousePos(lp, &x, &y);
        int h = HitCtl(x, y);
        if (h != g_hover) { g_hover = h; InvalidateRect(hwnd, NULL, FALSE); }
        return 0;
    }
    case WM_LBUTTONDOWN:
    {
        int x, y; MousePos(lp, &x, &y);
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
/* 命令行里是否有某个参数（大小写不敏感，支持 /x 与 --x 两种写法） */
/* --dir=<路径> / --dir <路径>：指定安装目录（自动化安装用） */
static int GetDirArg(PWSTR cmd, wchar_t *out, int cap)
{
    out[0] = 0;
    if (!cmd || !*cmd) return 0;
    int argc = 0;
    LPWSTR *argv = CommandLineToArgvW(cmd, &argc);
    if (!argv) return 0;
    int found = 0;
    for (int i = 0; i < argc; i++)
    {
        if (_wcsnicmp(argv[i], L"--dir=", 6) == 0 && argv[i][6])
        { wcsncpy(out, argv[i] + 6, cap - 1); found = 1; break; }
        if (_wcsicmp(argv[i], L"--dir") == 0 && i + 1 < argc)
        { wcsncpy(out, argv[i + 1], cap - 1); found = 1; break; }
    }
    LocalFree(argv);
    return found;
}

static int HasArg(PWSTR cmd, const wchar_t *a1, const wchar_t *a2)
{
    if (!cmd || !*cmd) return 0;
    int argc = 0, found = 0;
    LPWSTR *argv = CommandLineToArgvW(cmd, &argc);
    if (!argv) return 0;
    for (int i = 0; i < argc; i++)
    {
        if ((a1 && _wcsicmp(argv[i], a1) == 0) || (a2 && _wcsicmp(argv[i], a2) == 0)) { found = 1; break; }
    }
    LocalFree(argv);
    return found;
}

int WINAPI wWinMain(HINSTANCE hInst, HINSTANCE hPrev, PWSTR cmd, int show)
{
    (void)hPrev; (void)show;

    /* DPI 必须在建窗/建字体之前确定，否则高分屏上又小又糊 */
    {
        HMODULE u32 = GetModuleHandleW(L"user32.dll");
        typedef BOOL (WINAPI *SetCtx_t)(HANDLE);
        SetCtx_t p = u32 ? (SetCtx_t)GetProcAddress(u32, "SetProcessDpiAwarenessContext") : NULL;
        if (p) p((HANDLE)(LONG_PTR)-4);      /* PER_MONITOR_AWARE_V2 */
        else SetProcessDPIAware();
        HDC dc = GetDC(NULL);
        int dpi = GetDeviceCaps(dc, LOGPIXELSX);
        ReleaseDC(NULL, dc);
        g_scale = dpi / 96.0;
        if (g_scale < 1.0) g_scale = 1.0;
    }

    InitializeCriticalSection(&g_lock);
    DetectOS();
    InitFonts();

    int uninstArg = HasArg(cmd, L"--uninstall", L"/uninstall") || HasArg(cmd, L"-u", L"/remove");
    int silentArg = HasArg(cmd, L"--silent", L"/silent");

    /* 默认安装位置；已装过则沿用原目录（覆盖升级） */
    {
        wchar_t base[MAX_PATH];
        if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_LOCAL_APPDATA, NULL, 0, base)))
            _snwprintf(g_dir, MAX_PATH, L"%s\\TideLock", base);
        else wcscpy(g_dir, L"C:\\TideLock");
    }
    {
        wchar_t prev[MAX_PATH * 2]; prev[0] = 0;
        DWORD sz = sizeof(prev), type = 0;
        HKEY k;
        if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\TideLock", 0, KEY_READ, &k) == ERROR_SUCCESS)
        {
            if (RegQueryValueExW(k, L"InstallDir", NULL, &type, (BYTE *)prev, &sz) == ERROR_SUCCESS && prev[0])
            {
                wcsncpy(g_dir, prev, MAX_PATH - 1);
                g_prevInstall = 1;
            }
            RegCloseKey(k);
        }
        wchar_t darg[MAX_PATH * 2];
        if (GetDirArg(cmd, darg, MAX_PATH * 2) && darg[0]) wcsncpy(g_dir, darg, MAX_PATH - 1);
    }

    /* 卸载模式：无论从哪里调用（控制面板/火绒/开始菜单）都进卸载流程 */
    if (uninstArg)
    {
        g_uninstMode = 1;
        wchar_t d[MAX_PATH * 2]; d[0] = 0;
        DWORD sz = sizeof(d), type = 0;
        HKEY k;
        if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\TideLock", 0, KEY_READ, &k) == ERROR_SUCCESS)
        {
            if (RegQueryValueExW(k, L"InstallDir", NULL, &type, (BYTE *)d, &sz) == ERROR_SUCCESS)
                wcsncpy(g_uninstDir, d, 2 * MAX_PATH - 1);
            RegCloseKey(k);
        }
        if (!g_uninstDir[0])
        {
            MessageBoxW(NULL, L"未找到 TideLock 安装信息：可能已经卸载。", L"卸载 TideLock", MB_ICONINFORMATION);
            return 0;
        }
        g_page = PAGE_U_CONFIRM;
    }

    /* --silent：无界面安装（自动化测试 / 高级用户） */
    if (silentArg)
    {
        if (uninstArg) { UninstallThread(NULL); return g_installDone == 1 ? 0 : 1; }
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
    wc.style = 0;                                  /* 不要 CS_HREDRAW/VREDRAW：避免整窗重绘 */
    wc.lpfnWndProc = WndProc;
    wc.hInstance = hInst;
    wc.hCursor = LoadCursorW(NULL, IDC_ARROW);
    wc.hIcon = LoadIconW(hInst, MAKEINTRESOURCEW(101));
    wc.hIconSm = wc.hIcon;
    wc.hbrBackground = NULL;                       /* 背景由双缓冲整页绘制 */
    wc.lpszClassName = L"TideLockInstaller";
    RegisterClassExW(&wc);

    RECT wr; wr.left = 0; wr.top = 0;
    wr.right = (LONG)(W_MAIN * g_scale + 0.5);
    wr.bottom = (LONG)(H_MAIN * g_scale + 0.5);
    AdjustWindowRectEx(&wr, WS_OVERLAPPEDWINDOW & ~(WS_MAXIMIZEBOX | WS_THICKFRAME), FALSE, 0);
    g_hwnd = CreateWindowExW(0, wc.lpszClassName,
        g_uninstMode ? L"卸载 TideLock" : L"安装 TideLock",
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
