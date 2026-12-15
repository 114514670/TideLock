// ============================================================
//  FilePicker —— Win32 原生「打开文件」对话框（可多选）
//  用 comdlg32 而不是 Avalonia StorageProvider：
//   · 永远是前台模态，不会出现"点了添加文件没反应"
//   · 支持任意类型 / 多选，返回真实本地路径
// ============================================================
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace TideLock
{
    internal static class FilePicker
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OPENFILENAME
        {
            public int lStructSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            public IntPtr lpstrFilter;
            public IntPtr lpstrCustomFilter;
            public int nMaxCustFilter;
            public int nFilterIndex;
            public IntPtr lpstrFile;
            public int nMaxFile;
            public IntPtr lpstrFileTitle;
            public int nMaxFileTitle;
            public string lpstrInitialDir;
            public string lpstrTitle;
            public int Flags;
            public short nFileOffset;
            public short nFileExtension;
            public string lpstrDefExt;
            public IntPtr lCustData;
            public IntPtr lpfnHook;
            public IntPtr lpTemplateName;
            public IntPtr pvReserved;
            public int dwReserved;
            public int FlagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetOpenFileNameW(ref OPENFILENAME ofn);

        const int OFN_READONLY = 0x1, OFN_HIDEREADONLY = 0x4, OFN_NOCHANGEDIR = 0x8,
                  OFN_PATHMUSTEXIST = 0x800, OFN_FILEMUSTEXIST = 0x1000,
                  OFN_ALLOWMULTISELECT = 0x200, OFN_EXPLORER = 0x80000;

        /// <summary>弹出选择框；取消返回空数组</summary>
        public static string[] PickFiles(Window owner, string title = "选择要加密的文件（可多选）")
        {
            if (!OperatingSystem.IsWindows()) return Array.Empty<string>();
            const int chars = 32768;
            IntPtr fileBuf = Marshal.AllocHGlobal(chars * 2);
            IntPtr filter = IntPtr.Zero;
            try
            {
                for (int i = 0; i < chars * 2; i += 2) Marshal.WriteInt16(fileBuf, i, 0);
                filter = Marshal.StringToHGlobalUni("所有文件\0*.*\0可执行程序\0*.exe\0\0");

                var ofn = new OPENFILENAME
                {
                    lStructSize = Marshal.SizeOf<OPENFILENAME>(),
                    hwndOwner = owner?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero,
                    lpstrFilter = filter,
                    nFilterIndex = 1,
                    lpstrFile = fileBuf,
                    nMaxFile = chars,
                    lpstrTitle = title,
                    Flags = OFN_EXPLORER | OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST |
                            OFN_ALLOWMULTISELECT | OFN_NOCHANGEDIR | OFN_HIDEREADONLY
                };

                if (!GetOpenFileNameW(ref ofn)) return Array.Empty<string>();

                // 单文件：直接是完整路径；多文件：目录 + \0 文件名列表
                var parts = new List<string>();
                int off = 0;
                while (off < chars)
                {
                    var s = ReadWide(fileBuf, off);
                    if (string.IsNullOrEmpty(s)) break;
                    parts.Add(s);
                    off += s.Length + 1;
                }
                if (parts.Count == 0) return Array.Empty<string>();
                if (parts.Count == 1) return new[] { parts[0] };

                var dir = parts[0];
                var list = new List<string>();
                for (int i = 1; i < parts.Count; i++)
                    list.Add(System.IO.Path.Combine(dir, parts[i]));
                return list.ToArray();
            }
            catch (Exception ex)
            {
                App.LogError("FilePicker", ex);
                return Array.Empty<string>();
            }
            finally
            {
                Marshal.FreeHGlobal(fileBuf);
                if (filter != IntPtr.Zero) Marshal.FreeHGlobal(filter);
            }
        }

        static string ReadWide(IntPtr buf, int charOffset)
        {
            var sb = new System.Text.StringBuilder(260);
            for (int i = 0; i < 4096; i++)
            {
                short c = Marshal.ReadInt16(buf, (charOffset + i) * 2);
                if (c == 0) break;
                sb.Append((char)c);
            }
            return sb.ToString();
        }
    }
}
