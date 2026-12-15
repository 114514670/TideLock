// ============================================================
//  Reg —— 只读注册表枚举（Win32 P/Invoke，零额外依赖）
//  用途：AppScanner 读取系统「已安装应用」
// ============================================================
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace TideLock
{
    internal static class Reg
    {
        public static readonly IntPtr HKCU = new IntPtr(unchecked((int)0x80000001));
        public static readonly IntPtr HKLM = new IntPtr(unchecked((int)0x80000002));

        const int KEY_READ = 0x20019;
        public const int VIEW_64 = 0x0100;
        public const int VIEW_32 = 0x0200;
        const int ERROR_SUCCESS = 0, ERROR_NO_MORE_ITEMS = 259;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int RegOpenKeyExW(IntPtr hKey, string sub, int opt, int sam, out IntPtr result);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegEnumKeyExW(IntPtr hKey, int index, StringBuilder name, ref int nameLen,
            IntPtr reserved, IntPtr cls, IntPtr clsLen, IntPtr lastWrite);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegQueryValueExW(IntPtr hKey, string name, IntPtr res, out int type, byte[] data, ref int size);
        [DllImport("advapi32.dll")]
        static extern int RegCloseKey(IntPtr hKey);

        /// <summary>枚举子键名；键不存在/无权限返回空</summary>
        public static List<string> SubKeys(IntPtr root, string path, int view = VIEW_64)
        {
            var list = new List<string>();
            if (!OperatingSystem.IsWindows()) return list;
            IntPtr k;
            if (RegOpenKeyExW(root, path, 0, KEY_READ | view, out k) != ERROR_SUCCESS) return list;
            try
            {
                for (int i = 0; i < 4096; i++)
                {
                    var sb = new StringBuilder(512);
                    int len = sb.Capacity;
                    int rc = RegEnumKeyExW(k, i, sb, ref len, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    if (rc == ERROR_NO_MORE_ITEMS) break;
                    if (rc != ERROR_SUCCESS) break;
                    list.Add(sb.ToString());
                }
            }
            finally { RegCloseKey(k); }
            return list;
        }

        /// <summary>读取字符串值（REG_SZ / REG_EXPAND_SZ）；不存在返回 null</summary>
        public static string GetString(IntPtr root, string path, string name, int view = VIEW_64)
        {
            if (!OperatingSystem.IsWindows()) return null;
            IntPtr k;
            if (RegOpenKeyExW(root, path, 0, KEY_READ | view, out k) != ERROR_SUCCESS) return null;
            try
            {
                int size = 0;
                if (RegQueryValueExW(k, name, IntPtr.Zero, out _, null, ref size) != ERROR_SUCCESS || size <= 0 || size > 1 << 20)
                    return null;
                var buf = new byte[size + 2];
                if (RegQueryValueExW(k, name, IntPtr.Zero, out _, buf, ref size) != ERROR_SUCCESS) return null;
                var s = Encoding.Unicode.GetString(buf, 0, Math.Min(size, buf.Length)).TrimEnd('\0');
                return s.Length == 0 ? null : s;
            }
            catch { return null; }
            finally { RegCloseKey(k); }
        }

        /// <summary>读取 DWORD 值；不存在返回 -1</summary>
        public static int GetDword(IntPtr root, string path, string name, int view = VIEW_64)
        {
            if (!OperatingSystem.IsWindows()) return -1;
            IntPtr k;
            if (RegOpenKeyExW(root, path, 0, KEY_READ | view, out k) != ERROR_SUCCESS) return -1;
            try
            {
                int size = 4;
                var buf = new byte[4];
                if (RegQueryValueExW(k, name, IntPtr.Zero, out _, buf, ref size) != ERROR_SUCCESS) return -1;
                return BitConverter.ToInt32(buf, 0);
            }
            catch { return -1; }
            finally { RegCloseKey(k); }
        }
    }
}
