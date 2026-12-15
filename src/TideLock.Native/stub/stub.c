/* ============================================================
   TideLock Stub —— 看门程序（通用模板，无任何注入信息）
   职责：被双击 → 找到 TideLock → 以 --guard 模式拉起 → 退出
   所有密码交互与解密都在 TideLock (潮汐算法) 中完成。
   Win7~11 兼容，仅依赖 advapi32/kernel32/user32。
   ============================================================ */
#include <windows.h>
#include <stdio.h>
#include <string.h>

#define APPKEY CU "Software\\TideLock"

static HKEY OpenTideKey(HKEY root)
{
    HKEY k = NULL;
    if (RegOpenKeyExW(root, L"Software\\TideLock", 0, KEY_READ | KEY_WOW64_64KEY, &k) == ERROR_SUCCESS)
        return k;
    if (RegOpenKeyExW(root, L"Software\\TideLock", 0, KEY_READ, &k) == ERROR_SUCCESS)
        return k;
    return NULL;
}

/* 快速通道：TideLock 已驻留后台（开机自启）→ 直接消息转发，解锁窗秒出 */
static BOOL TryForwardToHost(const WCHAR *selfPath)
{
    HWND host = FindWindowW(L"TideLockGuardHostWnd", NULL);
    if (!host) return FALSE;

    COPYDATASTRUCT cds;
    cds.dwData = (ULONG_PTR)1;
    cds.cbData = (int)((wcslen(selfPath) + 1) * sizeof(WCHAR));
    cds.lpData = (PVOID)selfPath;

    LRESULT ok = SendMessageTimeoutW(host, WM_COPYDATA, (WPARAM)NULL, (LPARAM)&cds,
                                     SMTO_ABORTIFHUNG, 3000, NULL);
    return ok != 0;
}

/* 找 TideLock.exe：HKCU 优先，HKLM 兜底 */
static BOOL FindTideLock(WCHAR *out, DWORD cap)
{
    static const HKEY roots[] = { HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE };
    for (int i = 0; i < 2; i++)
    {
        HKEY k = OpenTideKey(roots[i]);
        if (!k) continue;
        DWORD type = 0, size = cap;
        if (RegQueryValueExW(k, L"ExePath", NULL, &type, (LPBYTE)out, &size) == ERROR_SUCCESS &&
            (type == REG_SZ || type == REG_EXPAND_SZ))
        {
            RegCloseKey(k);
            if (size >= sizeof(WCHAR) && out[size / sizeof(WCHAR) - 1] == 0) return TRUE;
        }
        RegCloseKey(k);
    }
    return FALSE;
}

int WINAPI wWinMain(HINSTANCE hInst, HINSTANCE hPrev, PWSTR cmd, int show)
{
    (void)hInst; (void)hPrev; (void)show;

    WCHAR self[MAX_PATH * 2];
    DWORD n = GetModuleFileNameW(NULL, self, MAX_PATH * 2);
    if (n == 0 || n >= MAX_PATH * 2) return 1;

    /* 封印存在性快查（.TideLock 新版，兼容旧 .tidevault；真实验证在 TideLock） */
    WCHAR vault[MAX_PATH * 2 + 32];
    BOOL hasVault = FALSE;
    static const WCHAR *exts[] = { L".TideLock", L".tidevault" };
    for (int i = 0; i < 2 && !hasVault; i++)
    {
        _snwprintf(vault, sizeof(vault) / sizeof(WCHAR), L"%s%s", self, exts[i]);
        if (GetFileAttributesW(vault) != INVALID_FILE_ATTRIBUTES) hasVault = TRUE;
    }
    if (!hasVault)
    {
        MessageBoxW(NULL,
            L"找不到封印文件（.TideLock）。\n"
            L"该看门程序可能被移动，或封印被删除。\n\n"
            L"请打开 TideLock 主程序检查这一项。",
            L"TideLock 看门", MB_ICONWARNING | MB_OK);
        return 2;
    }

    /* 快速通道：驻留宿主在 → 转发后即退；不在 → 走拉起流程 */
    if (TryForwardToHost(self)) return 0;

    WCHAR tide[MAX_PATH * 2];
    if (!FindTideLock(tide, sizeof(tide)))
    {
        MessageBoxW(NULL,
            L"未找到 TideLock 安装信息。\n"
            L"请重新安装 TideLock 后再运行此应用。",
            L"TideLock 看门", MB_ICONERROR | MB_OK);
        return 3;
    }
    if (GetFileAttributesW(tide) == INVALID_FILE_ATTRIBUTES)
    {
        MessageBoxW(NULL, L"TideLock 主程序缺失，请重新安装。", L"TideLock 看门", MB_ICONERROR | MB_OK);
        return 3;
    }

    /* 拉起 TideLock --guard <self> */
    WCHAR args[MAX_PATH * 4 + 32];
    _snwprintf(args, sizeof(args) / sizeof(WCHAR), L"\"%s\" --guard \"%s\"", tide, self);
    STARTUPINFOW si; memset(&si, 0, sizeof(si)); si.cb = sizeof(si);
    PROCESS_INFORMATION pi; memset(&pi, 0, sizeof(pi));

    if (!CreateProcessW(tide, args, NULL, NULL, FALSE, 0, NULL, NULL, &si, &pi))
    {
        WCHAR msg[512];
        _snwprintf(msg, 512, L"无法启动 TideLock（错误 %lu）。\n%s", GetLastError(), tide);
        MessageBoxW(NULL, msg, L"TideLock 看门", MB_ICONERROR | MB_OK);
        return 4;
    }
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return 0;
}
