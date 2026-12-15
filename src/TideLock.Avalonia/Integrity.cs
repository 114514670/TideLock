// ============================================================
//  Integrity —— 封印文件指纹（篡改检测用）
//  指纹 = 长度 + 首 64KB + 末 64KB 的 SHA-256（O(1)，10GB 文件也不卡）
//  另写 .tls 状态标记：TideLock 自己重封后留下，主线进程见到即认账，
//  避免"解锁 → 自动重封"被误判成外部篡改。
// ============================================================
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace TideLock
{
    public sealed class VaultStamp
    {
        public long Size;
        public long Stamp;      // 最后写入时间（Ticks）
        public string Quick;    // 首尾块 SHA-256（hex）
    }

    public static class Integrity
    {
        const int Block = 64 * 1024;
        public const string MarkerExt = ".tls";

        public static VaultStamp Of(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return null;
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sha = SHA256.Create();
                var lenBytes = BitConverter.GetBytes(fs.Length);
                sha.TransformBlock(lenBytes, 0, lenBytes.Length, null, 0);

                int n = (int)Math.Min(Block, fs.Length);
                var head = new byte[n];
                ReadFull(fs, head, n);
                sha.TransformBlock(head, 0, n, null, 0);

                if (fs.Length > Block)
                {
                    fs.Seek(-Math.Min(Block, fs.Length), SeekOrigin.End);
                    var tail = new byte[(int)Math.Min(Block, fs.Length)];
                    ReadFull(fs, tail, tail.Length);
                    sha.TransformBlock(tail, 0, tail.Length, null, 0);
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return new VaultStamp { Size = fi.Length, Stamp = fi.LastWriteTimeUtc.Ticks, Quick = Convert.ToHexString(sha.Hash) };
            }
            catch { return null; }
        }

        static void ReadFull(Stream s, byte[] buf, int n)
        {
            int off = 0;
            while (off < n)
            {
                int r = s.Read(buf, off, n - off);
                if (r <= 0) throw new EndOfStreamException();
                off += r;
            }
        }

        public static string HashFile(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sha = SHA256.Create();
                return Convert.ToHexString(sha.ComputeHash(fs));
            }
            catch { return null; }
        }

        static string MarkerPath(string vaultPath) => vaultPath + MarkerExt;

        /// <summary>TideLock 内部完成封印后调用：记录当前状态，供其他进程/下次启动认账</summary>
        public static void WriteMarker(string vaultPath)
        {
            try
            {
                var st = Of(vaultPath);
                if (st == null) return;
                File.WriteAllText(MarkerPath(vaultPath), $"1|{st.Size}|{st.Stamp}|{st.Quick}", Encoding.ASCII);
            }
            catch { }
        }

        /// <summary>标记与当前文件一致 → 是 TideLock 自己改的，消费掉标记</summary>
        public static bool ConsumeMarker(string vaultPath, VaultStamp now)
        {
            var mp = MarkerPath(vaultPath);
            try
            {
                if (!File.Exists(mp) || now == null) return false;
                var parts = File.ReadAllText(mp).Split('|');
                if (parts.Length < 4 || parts[0] != "1") { File.Delete(mp); return false; }
                bool match = parts[1] == now.Size.ToString() && parts[3] == now.Quick;
                File.Delete(mp);
                return match;
            }
            catch { return false; }
        }

        public static void DeleteMarker(string vaultPath)
        {
            try { var mp = MarkerPath(vaultPath); if (File.Exists(mp)) File.Delete(mp); } catch { }
        }
    }
}
