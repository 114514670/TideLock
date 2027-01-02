/*
 * Win7 UCRT PathCch API Set 兼容 DLL（纯 C 自实现，无 shlwapi/UCRT 依赖）：
 * 仅导出 Flutter 3.22 Windows 引擎需要的 PathCchCombineEx 与 PathCchRemoveFileSpec。
 * Win8/10/11 的 API Set 解析器映射到系统实现（忽略本文件）；Win7 找不到 API Set 时加载本文件。
 * 编译：
 *   x86_64-w64-mingw32-gcc -shared -O2 -static -static-libgcc -fno-builtin \
 *     pathcch_shim.c pathcch_shim.def -o api-ms-win-core-path-l1-1-0.dll
 */
#include <windows.h>
#include <string.h>

static size_t c_len(const wchar_t *s) {
  size_t n = 0;
  if (!s) return 0;
  while (s[n]) n++;
  return n;
}

static int is_sep(wchar_t c) { return c == L'\\' || c == L'/'; }

__declspec(dllexport) HRESULT WINAPI
PathCchCombineEx(wchar_t *out, size_t cchOut,
                 const wchar_t *in, const wchar_t *more, DWORD flags) {
  (void)flags;
  if (!out || cchOut == 0) return (HRESULT)0x80070057L; /* ERROR_INVALID_PARAMETER */
  out[0] = L'\0';
  if (!in && !more) return 0;
  if (!more || more[0] == L'\0') {
    size_t n = c_len(in);
    if (n + 1 > cchOut) return (HRESULT)0x8007007AL; /* ERROR_INSUFFICIENT_BUFFER */
    for (size_t i = 0; i < n; i++) out[i] = in[i];
    out[n] = L'\0';
    return 0;
  }
  if (!in || in[0] == L'\0') {
    size_t n = c_len(more);
    if (n + 1 > cchOut) return (HRESULT)0x8007007AL;
    for (size_t i = 0; i < n; i++) out[i] = more[i];
    out[n] = L'\0';
    return 0;
  }
  /* more 带盘符 C: 或以 \\ 开头（UNC/根路径）则独立采用 */
  if (more[1] == L':' || (is_sep(more[0]) && is_sep(more[1]))) {
    size_t n = c_len(more);
    if (n + 1 > cchOut) return (HRESULT)0x8007007AL;
    for (size_t i = 0; i < n; i++) out[i] = more[i];
    out[n] = L'\0';
    return 0;
  }
  size_t ni = c_len(in), nm = c_len(more);
  int addSep = !is_sep(in[ni - 1]) && !is_sep(more[0]);
  size_t total = ni + (size_t)addSep + nm;
  if (total + 1 > cchOut || total + 1 > 32768) return (HRESULT)0x8007007AL;
  size_t k = 0;
  for (size_t i = 0; i < ni; i++) out[k++] = in[i];
  if (addSep) out[k++] = L'\\';
  for (size_t i = 0; i < nm; i++) out[k++] = more[i];
  out[k] = L'\0';
  return 0;
}

__declspec(dllexport) HRESULT WINAPI
PathCchRemoveFileSpec(wchar_t *path, size_t cchPath) {
  if (!path || cchPath == 0) return (HRESULT)0x80070057L;
  size_t len = 0;
  while (len < cchPath && path[len]) len++;
  if (len >= cchPath) return (HRESULT)0x8007007AL;
  if (len < 3) { path[0] = L'\0'; return 0; } /* 盘符根目录不可再退 */
  size_t pos = len;
  while (pos > 0 && !is_sep(path[pos - 1])) pos--;
  if (pos == 0) {
    path[0] = L'\0';
  } else {
    /* 去掉末尾分隔符之前的最后一段，并去掉多余尾部反斜杠（保留根 C:\） */
    size_t cut = pos - 1;
    if (cut < 3) cut = 3;
    while (cut > 3 && is_sep(path[cut - 1])) cut--;
    path[cut] = L'\0';
  }
  return 0;
}
