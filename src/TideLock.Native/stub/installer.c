/* ============================================================
   TideLock Installer —— 原生现代化安装程序（纯 Win32 GDI）
   - 自绘暗色 Fluent 风界面（Win7~11 兼容）
   - payload（ZIP）附加在自身尾部:
       payload/net6/…  payload/net10/…  payload/stub_template.exe
   - 自动检测系统版本：Win7/8/8.1 → net6；Win10/11 → net10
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

#ifdef _MSC_VER
#pragma comment(lib, "msimg32.lib")
#endif

/* ---------------- 主题 ---------------- */
#define COL_BG        RGB(0x1B,0x1B,0x1E)
#define COL_CARD      RGB(0x27,0x27,0x2B)
#define COL_STROKE    RGB(0x3A,0x3A,0x41)
#define COL_TEXT      RGB(0xF0,0xF0,0xF3)
#define COL_TEXT2     RGB(0x9E,0x9E,0xA6)
#define COL_ACC1      RGB(0x7C,0x6C,0xF0)
#define COL_ACC2      RGB(0x5A,0x8A,0xF0)
#define COL_OK        RGB(0x3D,0xD6,0x8C)
#define COL_ERR       RGB(0xF2,0x6D,0x6D)

#define W_MAIN 780
#define H_MAIN 540
#define BANNER_W 150
#define CX (BANNER_W + 44)          /* 内容区左基线 */
#define RX (W_MAIN - 44)             /* 内容区右基线 */
#define TRAILER_MAGIC "TLPK1"
#define TRAILER_SIZE 13
#define VER_TEXT "v2.0.0"

enum { PAGE_WELCOME, PAGE_PROGRESS, PAGE_DONE,
       PAGE_U_CONFIRM, PAGE_U_DONE };
enum { BTN_NONE, BTN_BROWSE, BTN_INSTALL, BTN_CANCEL, BTN_DONE_RUN, BTN_CLOSE,
       BTN_U_YES, BTN_U_NO, CHK_DESKTOP, CHK_FORCE6 };

typedef struct { RECT r; int id; const wchar_t *text; } Ctl;

/* ---------------- 全局状态 ---------------- */
static HWND g_hwnd;
static HBRUSH g_brBg, g_brCard, g_brStroke;
static HFONT g_fLogo, g_fTitle, g_fBody, g_fSmall, g_fBtn;
static int g_page = PAGE_WELCOME;
static Ctl g_ctls[16]; static int g_ctlCount;
static int g_hover = BTN_NONE;
static int g_checkDesktop = 1, g_force6 = 0;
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
static BOOL (WINAPI *g_pGF)(HDC, PTRIVERTEX, ULONG, PVOID, ULONG, ULONG) = NULL;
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
    if (vi.dwMajorVersion == 10) swprintf(g_osName, 64, L"Windows 10 / 11");
    else if (vi.dwMajorVersion == 6 && vi.dwMinorVersion == 3) wcscpy(g_osName, L"Windows 8.1");
    else if (vi.dwMajorVersion == 6 && vi.dwMinorVersion == 2) wcscpy(g_osName, L"Windows 8");
    else if (vi.dwMajorVersion == 6 && vi.dwMinorVersion == 1) wcscpy(g_osName, L"Windows 7");
    else swprintf(g_osName, 64, L"Windows %lu.%lu", vi.dwMajorVersion, vi.dwMinorVersion);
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

/* 计入安装的文件：选中的运行时组 + payload 根直属文件（stub 模板）。
   排除未选中的另一套运行时（net6/net10 子目录）——避免双份解压浪费磁盘 */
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
static DWORD WINAPI InstallThread(LPVOID arg)
{
    (void)arg;
    mz_zip_archive z; memset(&z, 0, sizeof(z));

    if (!LoadPayload())
    {
        wcscpy(g_errorMsg, L"安装数据损坏（payload 缺失）。");
        InterlockedExchange(&g_installDone, -1);
        InvalidateRect(g_hwnd, NULL, FALSE);
        return 1;
    }
    if (!mz_zip_reader_init_mem(&z, g_zipBuf, (size_t)g_zipLen, 0))
    {
        wcscpy(g_errorMsg, L"安装数据损坏（ZIP 无效）。");
        InterlockedExchange(&g_installDone, -1);
        InvalidateRect(g_hwnd, NULL, FALSE);
        return 2;
    }

    EnsureDir(g_dir);

    int failed = 0, count = 0;
    const char *group = g_isWin7Class ? "payload/net6/" : "payload/net10/";

    /* 全局字节数 → 平滑总进度（20%..78% 覆盖解压阶段） */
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
        _snwprintf(g_errorMsg, 512, L"文件释放失败（失败 %d 项）。请尝试其他目录。", failed);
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
        RegSetValueExW(k, L"Version", 0, REG_SZ, (BYTE *)L"2.0.0", 12);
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
    InterlockedExchange(&g_progress, 900);

    wchar_t uninst[MAX_PATH * 2];
    GetModuleFileNameW(NULL, uninst, 2 * MAX_PATH);
    wchar_t ucmd[MAX_PATH * 2];
    _snwprintf(ucmd, 2 * MAX_PATH, L"\"%s\" --uninstall", uninst);
    if (RegCreateKeyExW(HKEY_CURRENT_USER,
        L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\TideLock", 0, NULL,
        REG_OPTION_NON_VOLATILE, KEY_WRITE, NULL, &k, NULL) == ERROR_SUCCESS)
    {
        RegSetValueExW(k, L"DisplayName", 0, REG_SZ, (BYTE *)L"TideLock 应用锁（潮汐加密）", 52);
        RegSetValueExW(k, L"UninstallString", 0, REG_SZ, (BYTE *)ucmd, (DWORD)((wcslen(ucmd) + 1) * 2));
        RegSetValueExW(k, L"DisplayVersion", 0, REG_SZ, (BYTE *)L"2.0.0", 12);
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
    logw(L"快捷方式已删除");
    InterlockedExchange(&g_progress, 300);

    RegDeleteTreeW(HKEY_CURRENT_USER, L"Software\\TideLock");
    RegDeleteTreeW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\TideLock");
    logw(L"注册表已清理");
    InterlockedExchange(&g_progress, 600);

    wchar_t cmd[MAX_PATH * 4];
    _snwprintf(cmd, 4 * MAX_PATH,
        L"cmd.exe /C ping 127.0.0.1 -n 3 > NUL & rmdir /s /q \"%s\"", g_uninstDir);
    STARTUPINFOW si; memset(&si, 0, sizeof(si)); si.cb = sizeof(si);
    PROCESS_INFORMATION pi; memset(&pi, 0, sizeof(pi));
    CreateProcessW(NULL, cmd, NULL, NULL, FALSE, CREATE_NO_WINDOW, NULL, NULL, &si, &pi);
    if (pi.hProcess) CloseHandle(pi.hProcess);
    if (pi.hThread) CloseHandle(pi.hThread);
    InterlockedExchange(&g_progress, 1000);
    InterlockedExchange(&g_installDone, 1);
    InvalidateRect(g_hwnd, NULL, FALSE);
    return 0;
}

/* ==================== UI 层 ==================== */

static void AddCtl(int id, RECT r, const wchar_t *text)
{
    if (g_ctlCount >= 16) return;
    g_ctls[g_ctlCount].r = r; g_ctls[g_ctlCount].id = id; g_ctls[g_ctlCount].text = text;
    g_ctlCount++;
}

static void InitFontAndBrushes()
{
    g_brBg     = CreateSolidBrush(COL_BG);
    g_brCard   = CreateSolidBrush(COL_CARD);
    g_brStroke = CreateSolidBrush(COL_STROKE);

    HDC dc = GetDC(NULL);
    int h = -MulDiv(96, GetDeviceCaps(dc, LOGPIXELSY), 96) / 8;   /* 基准 */
    g_fLogo  = CreateFontW(MulDiv(28, GetDeviceCaps(dc, LOGPIXELSY), 96), 0, 0, 0, FW_SEMIBOLD, 0, 0, 0,
                           DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                           DEFAULT_PITCH | FF_DONTCARE, L"Segoe UI");
    g_fTitle = CreateFontW(MulDiv(19, GetDeviceCaps(dc, LOGPIXELSY), 96), 0, 0, 0, FW_SEMIBOLD, 0, 0, 0,
                           DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                           DEFAULT_PITCH | FF_DONTCARE, L"Segoe UI");
    g_fBody   = CreateFontW(MulDiv(13, GetDeviceCaps(dc, LOGPIXELSY), 96), 0, 0, 0, FW_NORMAL, 0, 0, 0,
                           DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                           DEFAULT_PITCH | FF_DONTCARE, L"Segoe UI");
    g_fSmall = CreateFontW(MulDiv(11, GetDeviceCaps(dc, LOGPIXELSY), 96), 0, 0, 0, FW_NORMAL, 0, 0, 0,
                           DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                           DEFAULT_PITCH | FF_DONTCARE, L"Segoe UI");
    g_fBtn    = CreateFontW(MulDiv(13, GetDeviceCaps(dc, LOGPIXELSY), 96), 0, 0, 0, FW_SEMIBOLD, 0, 0, 0,
                           DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                           DEFAULT_PITCH | FF_DONTCARE, L"Segoe UI");
    ReleaseDC(NULL, dc);
    (void)h;
}

static void Txt(HDC dc, int x, int y, const wchar_t *s, HFONT f, COLORREF c)
{
    SelectObject(dc, f);
    SetTextColor(dc, c); SetBkMode(dc, TRANSPARENT);
    TextOutW(dc, x, y, s, (int)wcslen(s));
}

/* ---------------- 现代化绘制工具 ---------------- */
static COLORREF Lighten(COLORREF c, int amt)
{
    int r = GetRValue(c) + amt, g = GetGValue(c) + amt, b = GetBValue(c) + amt;
    if (r > 255) r = 255; if (g > 255) g = 255; if (b > 255) b = 255;
    return RGB(r, g, b);
}

static void GradR(HDC dc, LONG l, LONG t, LONG rr, LONG b, COLORREF c1, COLORREF c2)
{
    if (!g_pGF) return;
    TRIVERTEX vt[2];
    vt[0].x = l; vt[0].y = t;
    vt[0].Red = GetRValue(c1) << 8; vt[0].Green = GetGValue(c1) << 8; vt[0].Blue = GetBValue(c1) << 8; vt[0].Alpha = 0;
    vt[1].x = rr; vt[1].y = b;
    vt[1].Red = GetRValue(c2) << 8; vt[1].Green = GetGValue(c2) << 8; vt[1].Blue = GetBValue(c2) << 8; vt[1].Alpha = 0;
    GRADIENT_RECT gr = { 0, 1 };
    g_pGF(dc, vt, 2, &gr, 1, GRADIENT_FILL_RECT_H);
}

/* 圆角矩形（填充 + 描边） */
static void RRect(HDC dc, LONG l, LONG t, LONG rr, LONG b, int rad, HBRUSH fill, COLORREF stroke)
{
    HPEN pen = CreatePen(PS_SOLID, 1, stroke);
    HPEN op = (HPEN)SelectObject(dc, pen);
    HBRUSH ob = (HBRUSH)SelectObject(dc, fill);
    RoundRect(dc, l, t, rr, b, rad * 2, rad * 2);
    SelectObject(dc, ob);
    SelectObject(dc, op);
    DeleteObject(pen);
}

/* 圆角渐变填充（裁剪区实现） */
static void GradRR(HDC dc, LONG l, LONG t, LONG rr, LONG b, int rad, COLORREF c1, COLORREF c2)
{
    HRGN rgn = CreateRoundRectRgn(l, t, rr + 1, b + 1, rad * 2, rad * 2);
    int saved = SaveDC(dc);
    SelectClipRgn(dc, rgn);
    GradR(dc, l, t, rr, b, c1, c2);
    RestoreDC(dc, saved);
    DeleteObject(rgn);
}

/* 主按钮：圆角渐变 + 悬停提亮 */
static void DrawAccentBtn(HDC dc, RECT *r, const wchar_t *text, int hot)
{
    COLORREF c1 = Lighten(COL_ACC1, hot ? 28 : 0);
    COLORREF c2 = Lighten(COL_ACC2, hot ? 28 : 0);
    GradRR(dc, r->left, r->top, r->right, r->bottom, 9, c1, c2);
    SelectObject(dc, g_fBtn);
    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, RGB(255, 255, 255));
    RECT rr = *r;
    DrawTextW(dc, text, (int)wcslen(text), &rr, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
}

/* 次按钮：圆角卡片 + 悬停高亮 */
static void DrawCardBtn(HDC dc, RECT *r, const wchar_t *text, int hot, COLORREF fg)
{
    HBRUSH fill = CreateSolidBrush(hot ? Lighten(COL_CARD, 16) : COL_CARD);
    RRect(dc, r->left, r->top, r->right, r->bottom, 9, fill, hot ? Lighten(COL_STROKE, 44) : COL_STROKE);
    DeleteObject(fill);
    SelectObject(dc, g_fBtn);
    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, fg);
    RECT rr = *r;
    DrawTextW(dc, text, (int)wcslen(text), &rr, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
}

/* 复选框：选中态 = 紫底白勾（Win11 风） */
static void DrawCheck(HDC dc, RECT *r, int checked, const wchar_t *label, int hot)
{
    RECT box = { r->left, r->top + 1, r->left + 18, r->top + 19 };
    if (checked)
    {
        HBRUSH fill = CreateSolidBrush(COL_ACC1);
        RRect(dc, box.left, box.top, box.right, box.bottom, 4, fill, COL_ACC1);
        DeleteObject(fill);
        HPEN pen = CreatePen(PS_SOLID, 2, RGB(255, 255, 255));
        HPEN old = (HPEN)SelectObject(dc, pen);
        MoveToEx(dc, box.left + 4, box.top + 9, NULL);
        LineTo(dc, box.left + 7, box.top + 13);
        LineTo(dc, box.left + 14, box.top + 5);
        SelectObject(dc, old);
        DeleteObject(pen);
    }
    else
    {
        RRect(dc, box.left, box.top, box.right, box.bottom, 4, g_brCard, hot ? Lighten(COL_STROKE, 40) : COL_STROKE);
    }
    Txt(dc, r->left + 26, r->top + 2, label, g_fBody, hot ? COL_TEXT : COL_TEXT2);
}

/* 胶囊进度条 */
static void DrawProgress(HDC dc, RECT *r, int pct)
{
    int h = r->bottom - r->top, rad = h / 2;
    RRect(dc, r->left, r->top, r->right, r->bottom, rad, g_brCard, COL_STROKE);
    LONG fw = (LONG)((LONGLONG)(r->right - r->left - 2) * pct / 1000);
    if (fw > 2 * rad)
        GradRR(dc, r->left + 1, r->top + 1, r->left + 1 + fw, r->bottom - 1, rad - 1, COL_ACC1, COL_ACC2);
}

static void LayoutCtls()
{
    g_ctlCount = 0;
    int W = W_MAIN, H = H_MAIN;
    int bottom = H - 64;

    switch (g_page)
    {
    case PAGE_WELCOME:
        /* 目录浏览（与目录框同行内联） */
        AddCtl(BTN_BROWSE, (RECT){ RX - 118, 308, RX, 340 }, L"浏览…");
        AddCtl(CHK_DESKTOP, (RECT){ CX, 362, CX + 300, 384 }, L"创建桌面快捷方式");
        AddCtl(CHK_FORCE6, (RECT){ CX, 390, CX + 420, 412 }, L"强制安装 Win7 兼容版（.NET6）");
        AddCtl(BTN_INSTALL, (RECT){ RX - 200, bottom, RX, bottom + 40 }, L"立即安装");
        AddCtl(BTN_CANCEL, (RECT){ RX - 384, bottom, RX - 216, bottom + 40 }, L"取消");
        break;
    case PAGE_PROGRESS:
        AddCtl(BTN_NONE, (RECT){0,0,0,0}, NULL);
        break;
    case PAGE_DONE:
        AddCtl(BTN_DONE_RUN, (RECT){ RX - 200, bottom, RX, bottom + 40 }, L"运行 TideLock");
        AddCtl(BTN_CLOSE, (RECT){ RX - 384, bottom, RX - 216, bottom + 40 }, L"完成");
        break;
    case PAGE_U_CONFIRM:
        AddCtl(BTN_U_YES, (RECT){ RX - 200, bottom, RX, bottom + 40 }, L"卸载");
        AddCtl(BTN_U_NO, (RECT){ RX - 384, bottom, RX - 216, bottom + 40 }, L"取消");
        break;
    case PAGE_U_DONE:
        AddCtl(BTN_CLOSE, (RECT){ RX - 200, bottom, RX, bottom + 40 }, L"关闭");
        break;
    }
}

static void DrawLogo(HDC dc, int x, int y)
{
    /* 圆角渐变小方块 + 白色锁形（纯 GDI） */
    GradRR(dc, x, y, x + 40, y + 40, 10, COL_ACC1, COL_ACC2);
    /* 白锁 */
    HPEN pen = CreatePen(PS_SOLID | PS_GEOMETRIC, 4, RGB(255,255,255));
    HPEN old = SelectObject(dc, pen);
    Arc(dc, x + 12, y + 6, x + 29, y + 23, x + 12, y + 14, x + 29, y + 14);
    RECT body = { x + 9, y + 18, x + 32, y + 34 };
    HBRUSH wb = CreateSolidBrush(RGB(255,255,255));
    FillRect(dc, &body, wb);
    DeleteObject(wb);
    SelectObject(dc, old);
    DeleteObject(pen);
}

/* MSI 式左侧竖 banner（层次渐变 = 云母质感） */
static void DrawBanner(HDC dc, int H)
{
    /* 三段垂直渐变：亮紫深 → 紫黑 → 融入背景 */
    TRIVERTEX vt[6];
    GRADIENT_RECT gr[3];
    for (int i = 0; i < 3; i++) { gr[i].UpperLeft = i * 2; gr[i].LowerRight = i * 2 + 1; }

    COLORREF tops[3] = { RGB(0x3A,0x2E,0x6E), RGB(0x27,0x22,0x48), RGB(0x1D,0x1D,0x24) };
    COLORREF bots[3] = { RGB(0x27,0x22,0x48), RGB(0x1D,0x1D,0x24), RGB(0x1B,0x1B,0x1E) };
    int segY[4] = { 0, H / 3, H * 2 / 3, H };
    for (int i = 0; i < 3; i++)
    {
        vt[i*2].x = 0; vt[i*2].y = segY[i];
        vt[i*2].Red = GetRValue(tops[i]) << 8; vt[i*2].Green = GetGValue(tops[i]) << 8; vt[i*2].Blue = GetBValue(tops[i]) << 8; vt[i*2].Alpha = 0;
        vt[i*2+1].x = BANNER_W; vt[i*2+1].y = segY[i+1];
        vt[i*2+1].Red = GetRValue(bots[i]) << 8; vt[i*2+1].Green = GetGValue(bots[i]) << 8; vt[i*2+1].Blue = GetBValue(bots[i]) << 8; vt[i*2+1].Alpha = 0;
    }
    if (g_pGF) g_pGF(dc, vt, 6, gr, 3, GRADIENT_FILL_RECT_V);

    /* 顶部 accent 光带（云母高光感） */
    GradR(dc, 0, 0, BANNER_W, 4, COL_ACC1, COL_ACC2);

    /* banner 内容：logo + 品名 */
    DrawLogo(dc, 22, 30);
    Txt(dc, 24, 84, L"TideLock", g_fTitle, RGB(255,255,255));
    Txt(dc, 24, 108, L"潮汐应用锁", g_fSmall, RGB(0xCF,0xC8,0xE8));

    /* 底部版本 */
    Txt(dc, 24, H - 34, L"" VER_TEXT, g_fSmall, RGB(0x9F,0x9B,0xC4));
    Txt(dc, 24, H - 54, L"Windows 7 ~ 11", g_fSmall, RGB(0x8A,0x86,0xB0));

    /* banner 右缘分隔线 */
    RECT sep = { BANNER_W, 0, BANNER_W + 1, H };
    FillRect(dc, &sep, g_brStroke);
}

static void Paint(HWND hwnd)
{
    PAINTSTRUCT ps;
    HDC dc = BeginPaint(hwnd, &ps);
    RECT rc; GetClientRect(hwnd, &rc);

    /* 背景 */
    FillRect(dc, &rc, g_brBg);

    /* MSI banner */
    DrawBanner(dc, rc.bottom);

    /* 内容区头部（右区顶部标题） */
    Txt(dc, CX, 34, L"潮汐应用锁 · 安装向导", g_fTitle, COL_TEXT);

    switch (g_page)
    {
    case PAGE_WELCOME:
    {
        Txt(dc, CX, 96, L"准备安装", g_fTitle, COL_TEXT);
        Txt(dc, CX, 126, L"潮汐算法 V3（自研）· 双重 AES-256-GCM · PBKDF2 600,000 轮", g_fBody, COL_TEXT2);
        Txt(dc, CX, 146, L"兼容 Windows 7 ~ Windows 11 · 全程离线 · 自带运行环境（开箱即用）", g_fBody, COL_TEXT2);

        /* 系统检测卡 */
        RRect(dc, CX, 176, RX, 238, 10, g_brCard, COL_STROKE);
        Txt(dc, CX + 16, 188, L"检测到系统", g_fSmall, COL_TEXT2);
        wchar_t verline[192];
        const wchar_t *variant = (g_force6 || g_isWin7Class) ? L".NET 6（Win7 兼容版）" : L".NET 10（现代版）";
        swprintf(verline, 192, L"%s → 将安装 %s · 全自动适配", g_osName, variant);
        Txt(dc, CX + 16, 210, verline, g_fBody, COL_TEXT);

        /* 安装位置 */
        Txt(dc, CX, 268, L"安装位置", g_fSmall, COL_TEXT2);
        RRect(dc, CX, 288, RX - 126, 320, 8, g_brCard, COL_STROKE);
        {
            RECT d = { CX + 14, 288, RX - 138, 320 };
            SelectObject(dc, g_fSmall); SetTextColor(dc, COL_TEXT); SetBkMode(dc, TRANSPARENT);
            DrawTextW(dc, g_dir, (int)wcslen(g_dir), &d, DT_SINGLELINE | DT_END_ELLIPSIS | DT_VCENTER);
        }

        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            int hot = (g_hover == c->id);
            if (c->id == BTN_BROWSE) DrawCardBtn(dc, &c->r, c->text, hot, COL_TEXT);
            else if (c->id == CHK_DESKTOP) DrawCheck(dc, &c->r, g_checkDesktop, c->text, hot);
            else if (c->id == CHK_FORCE6) DrawCheck(dc, &c->r, g_force6, c->text, hot);
            else if (c->id == BTN_INSTALL) DrawAccentBtn(dc, &c->r, c->text, hot);
            else if (c->id == BTN_CANCEL) DrawCardBtn(dc, &c->r, c->text, hot, COL_TEXT2);
        }
        break;
    }
    case PAGE_PROGRESS:
    {
        int done = (int)g_installDone;
        Txt(dc, CX, 96, done == -1 ? L"安装失败" : (done == 1 ? L"安装完成" : L"正在安装…"),
            g_fTitle, done == -1 ? COL_ERR : COL_TEXT);

        if (done != -1)
        {
            wchar_t pct[16];
            swprintf(pct, 16, L"%d %%", (int)(g_progress / 10));
            RECT pcr = { RX - 132, 94, RX, 120 };
            SelectObject(dc, g_fBody); SetTextColor(dc, COL_TEXT2); SetBkMode(dc, TRANSPARENT);
            DrawTextW(dc, pct, (int)wcslen(pct), &pcr, DT_RIGHT | DT_SINGLELINE | DT_VCENTER);

            RECT bar = { CX, 140, RX, 154 };
            DrawProgress(dc, &bar, (int)g_progress);

            RECT fl = { CX, 170, RX, 190 };
            SelectObject(dc, g_fSmall); SetTextColor(dc, COL_TEXT2); SetBkMode(dc, TRANSPARENT);
            DrawTextW(dc, g_installingFile, (int)wcslen(g_installingFile), &fl, DT_SINGLELINE | DT_END_ELLIPSIS);
        }

        /* 日志卡 */
        RRect(dc, CX, 208, RX, 400, 10, g_brCard, COL_STROKE);
        for (int i = 0; i < g_logCount; i++)
            Txt(dc, CX + 16, 220 + i * 26, g_log[i], g_fSmall, COL_TEXT2);

        if (done == 1)
        {
            g_page = PAGE_DONE; LayoutCtls();
            InvalidateRect(hwnd, NULL, FALSE);
        }
        else if (done == -1)
        {
            /* 错误卡 */
            RRect(dc, CX, 416, RX, H_MAIN - 88, 10, g_brCard, Lighten(COL_ERR, -60));
            Txt(dc, CX + 16, 426, g_errorMsg, g_fBody, COL_ERR);
            Txt(dc, CX + 16, 450, L"可尝试：重新下载安装包 · 更换安装位置 · 关闭杀毒软件后重试", g_fSmall, COL_TEXT2);
            RECT rb = { RX - 200, H_MAIN - 64, RX, H_MAIN - 24 };
            DrawCardBtn(dc, &rb, L"关闭", g_hover == BTN_CLOSE, COL_TEXT2);
            AddCtl(BTN_CLOSE, rb, L"关闭");
        }
        break;
    }
    case PAGE_DONE:
    {
        Txt(dc, CX, 96, L"✓ 安装完成", g_fTitle, COL_OK);
        Txt(dc, CX, 134, L"TideLock 已就绪。打开后首次使用需设置主密码。", g_fBody, COL_TEXT);
        Txt(dc, CX, 156, L"在列表中点击应用 → 设置密码 → 完成，双击该应用即需密码。", g_fBody, COL_TEXT2);

        RRect(dc, CX, 192, RX, 300, 10, g_brCard, COL_STROKE);
        Txt(dc, CX + 16, 206, L"提示", g_fSmall, COL_TEXT2);
        Txt(dc, CX + 16, 228, L"潮汐算法无后门——主密码与应用密码丢失无法找回。", g_fBody, COL_TEXT);
        Txt(dc, CX + 16, 252, L"建议开启「开机自启动（优先驻留）」：解锁弹窗秒出。", g_fBody, COL_TEXT2);

        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            int hot = (g_hover == c->id);
            if (c->id == BTN_DONE_RUN) DrawAccentBtn(dc, &c->r, c->text, hot);
            else if (c->id == BTN_CLOSE) DrawCardBtn(dc, &c->r, c->text, hot, COL_TEXT2);
        }
        break;
    }
    case PAGE_U_CONFIRM:
    {
        Txt(dc, CX, 96, L"卸载 TideLock", g_fTitle, COL_TEXT);
        wchar_t d[256];
        swprintf(d, 256, L"安装目录：%s", g_uninstDir);
        Txt(dc, CX, 132, d, g_fBody, COL_TEXT2);
        RRect(dc, CX, 164, RX, 340, 10, g_brCard, COL_STROKE);
        Txt(dc, CX + 16, 178, L"将删除：", g_fSmall, COL_TEXT2);
        Txt(dc, CX + 16, 202, L"· TideLock 程序文件与快捷方式", g_fBody, COL_TEXT);
        Txt(dc, CX + 16, 228, L"· 注册表（含锁定数据库加密存储）", g_fBody, COL_TEXT);
        Txt(dc, CX + 16, 254, L"· 保留已锁定应用的 .tidevault（建议先解锁全部应用再卸载）", g_fBody, COL_ERR);
        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            int hot = (g_hover == c->id);
            if (c->id == BTN_U_YES) DrawAccentBtn(dc, &c->r, c->text, hot);
            else if (c->id == BTN_U_NO) DrawCardBtn(dc, &c->r, c->text, hot, COL_TEXT2);
        }
        break;
    }
    case PAGE_U_DONE:
    {
        Txt(dc, CX, 96, L"✓ 卸载完成", g_fTitle, COL_OK);
        Txt(dc, CX, 134, L"目录将在数秒内自动移除。", g_fBody, COL_TEXT2);
        for (int i = 0; i < g_ctlCount; i++)
        {
            Ctl *c = &g_ctls[i];
            if (c->id == BTN_CLOSE) DrawCardBtn(dc, &c->r, c->text, g_hover == c->id, COL_TEXT2);
        }
        break;
    }
    }

    /* 底部分隔线（内容区内） */
    RECT sep = { CX, H_MAIN - 84, rc.right, H_MAIN - 83 };
    FillRect(dc, &sep, g_brStroke);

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
        /* SHBrowseForFolder（Win7 兼容） */
        BROWSEINFOW bi; memset(&bi, 0, sizeof(bi));
        bi.hwndOwner = g_hwnd;
        bi.lpszTitle = L"选择安装目录";
        bi.ulFlags = BIF_RETURNONLYFSDIRS | BIF_NEWDIALOGSTYLE | BIF_USENEWUI;
        LPITEMIDLIST pidl = SHBrowseForFolderW(&bi);
        if (pidl)
        {
            wchar_t path[MAX_PATH];
            if (SHGetPathFromIDListW(pidl, path))
                wcsncpy(g_dir, path, MAX_PATH - 1);
            /* 释放 pidl（简化：CoTaskMemFree） */
            CoTaskMemFree(pidl);
            InvalidateRect(g_hwnd, NULL, FALSE);
        }
        break;
    }
    case CHK_DESKTOP: g_checkDesktop = !g_checkDesktop; InvalidateRect(g_hwnd, NULL, FALSE); break;
    case CHK_FORCE6: g_force6 = !g_force6; InvalidateRect(g_hwnd, NULL, FALSE); break;
    case BTN_CANCEL: PostQuitMessage(0); break;
    case BTN_CLOSE:
        if (g_page == PAGE_DONE && g_runAfter) { /* fallthrough to run */ }
        PostQuitMessage(0);
        break;
    case BTN_INSTALL:
        if (!g_dir[0])
        {
            wchar_t base[MAX_PATH];
            if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_LOCAL_APPDATA, NULL, 0, base)))
                _snwprintf(g_dir, MAX_PATH, L"%s\\TideLock", base);
            else wcscpy(g_dir, L"C:\\TideLock");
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
        SetTimer(hwnd, 1, 300, NULL);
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
        if (g_hover != BTN_NONE) { SetCursor(LoadCursorW(NULL, IDC_HAND)); return TRUE; }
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

    /* 默认安装目录（启动即解析——路径框直接显示真实路径，不是占位提示） */
    {
        wchar_t base[MAX_PATH];
        if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_LOCAL_APPDATA, NULL, 0, base)))
            _snwprintf(g_dir, MAX_PATH, L"%s\\TideLock", base);
        else wcscpy(g_dir, L"C:\\TideLock");
    }

    /* GradientFill 函数指针缓存（原来每帧 LoadLibrary，浪费） */
    {
        HMODULE msimg = LoadLibraryW(L"msimg32.dll");
        if (msimg)
            g_pGF = (BOOL (WINAPI *)(HDC, PTRIVERTEX, ULONG, PVOID, ULONG, ULONG))
                    GetProcAddress(msimg, "GradientFill");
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

    InitFontAndBrushes();
    LayoutCtls();

    WNDCLASSEXW wc; memset(&wc, 0, sizeof(wc));
    wc.cbSize = sizeof(wc);
    wc.style = CS_HREDRAW | CS_VREDRAW;
    wc.lpfnWndProc = WndProc;
    wc.hInstance = hInst;
    wc.hCursor = LoadCursorW(NULL, IDC_ARROW);
    wc.hIcon = LoadIconW(hInst, MAKEINTRESOURCEW(101));
    wc.hIconSm = wc.hIcon;
    wc.hbrBackground = g_brBg;
    wc.lpszClassName = L"TideLockInstaller";
    RegisterClassExW(&wc);

    SetProcessDPIAware();

    RECT wr = { 0, 0, W_MAIN, H_MAIN };
    AdjustWindowRectEx(&wr, WS_OVERLAPPEDWINDOW & ~(WS_MAXIMIZEBOX | WS_THICKFRAME), FALSE, 0);
    g_hwnd = CreateWindowExW(0, wc.lpszClassName,
        L"TideLock 安装 · 潮汐应用锁",
        WS_OVERLAPPEDWINDOW & ~(WS_MAXIMIZEBOX | WS_THICKFRAME),
        CW_USEDEFAULT, CW_USEDEFAULT, wr.right - wr.left, wr.bottom - wr.top,
        NULL, NULL, hInst, NULL);

    /* Win10/11：深色标题栏；Win11：系统级圆角窗口（老系统自动忽略） */
    {
        HMODULE dwm = LoadLibraryW(L"dwmapi.dll");
        if (dwm)
        {
            typedef HRESULT (WINAPI *DwmSetWindowAttribute_t)(HWND, DWORD, LPCVOID, DWORD);
            DwmSetWindowAttribute_t pA = (DwmSetWindowAttribute_t)GetProcAddress(dwm, "DwmSetWindowAttribute");
            if (pA)
            {
                BOOL dark = TRUE;  pA(g_hwnd, 20, &dark, sizeof(dark));
                int  round = 2;    pA(g_hwnd, 33, &round, sizeof(round));
            }
        }
    }

    HFONT fontsInit = NULL; (void)fontsInit;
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
