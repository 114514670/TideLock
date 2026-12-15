// ============================================================
//  TideVault —— 潮汐文件封印（封印文件 .tidevault）
//  写入格式（v4.0+）：TLF2 流式（见 TideStream，任意大小）
//  兼容读取：TLF1 + TIDE3（v1~v3 的封印，内存全量解密）
//  密码正确性由每块 GCM tag / TIDE3 tag 保证，不存任何密码哈希。
// ============================================================
using System;
using System.IO;
using System.Security.Cryptography;

namespace TideLock
{
    public static class TideVault
    {
        // 新封印后缀：原文件 + .TideLock（如 报告.docx.TideLock）
        public const string VaultExt = ".TideLock";
        // v1~v4 旧后缀：只读兼容，下次改密/重封时自动升级
        public const string LegacyVaultExt = ".tidevault";

        static readonly byte[] MagicTlf1 = { (byte)'T', (byte)'L', (byte)'F', (byte)'1' };

        /// <summary>已在磁盘上的封印路径（新版优先，兼容旧版）；不存在返回 null</summary>
        public static string ExistingVault(string path)
        {
            var v = path + VaultExt;
            if (File.Exists(v)) return v;
            var l = path + LegacyVaultExt;
            return File.Exists(l) ? l : null;
        }

        /// <summary>新建封印使用的路径（若只有旧版封印则沿用旧路径，避免升级时无谓改名）</summary>
        public static string VaultPathFor(string path)
        {
            var v = path + VaultExt;
            if (File.Exists(v)) return v;
            var l = path + LegacyVaultExt;
            return File.Exists(l) ? l : v;
        }

        // ================= 元信息（不解密） =================
        public sealed class VaultMeta
        {
            public long OrigLen;
            public string Name;
            public bool IsV2;
        }

        public static VaultMeta ReadMeta(string vaultPath)
        {
            using var fs = File.OpenRead(vaultPath);
            var m = new byte[4];
            if (fs.Read(m, 0, 4) != 4) throw new InvalidOperationException("封印文件为空");
            if (m[0] == (byte)'T' && m[1] == (byte)'L' && m[2] == (byte)'F' && m[3] == (byte)'1')
            {
                // TLF1 真身：TLF1 | ver(1) | 保留(3) | origLen(8,LE) | nameLen(2,LE) | name —— 魔数后共 14 字节
                var rest = new byte[14];
                ReadExact(fs, rest, 14);
                if (rest[0] != 1) throw new InvalidOperationException("封印版本不支持");
                long origLen = BitConverter.ToInt64(rest, 4);
                int nameLen = rest[12] | rest[13] << 8;
                if (origLen < 0 || nameLen < 0) throw new InvalidOperationException("封印文件损坏（头）");
                var nb = new byte[nameLen]; ReadExact(fs, nb, nameLen);
                return new VaultMeta { OrigLen = origLen, Name = System.Text.Encoding.UTF8.GetString(nb), IsV2 = false };
            }
            if (m[0] == (byte)'T' && m[1] == (byte)'L' && m[2] == (byte)'F' && m[3] == (byte)'2')
            {
                var head = ReadHead(fs, m);
                return new VaultMeta { OrigLen = head.OrigLen, Name = head.Name, IsV2 = true };
            }
            throw new InvalidOperationException("不是有效的封印文件");
        }

        // ================= 流式写入（TLF2） =================
        /// <summary>封印文件：src → dst（dst 已存在的会被覆写；原子替换由调用方处理）</summary>
        public static void SealFile(TideKeys keys, string srcPath, string dstPath, Action<long, long> progress)
        {
            using var src = File.OpenRead(srcPath);
            using var dst = new FileStream(dstPath, FileMode.Create, FileAccess.Write, FileShare.None);
            src.Position = 0;
            TideStream.SealStream(keys, src, dst, Path.GetFileName(srcPath), progress);
        }

        /// <summary>
        /// 解封到 outPath（支持 TLF1 / TLF2）。密码错或损坏 → CryptographicException。
        /// outPath 写入临时文件后由调用方替换（本方法直接写出完整明文）。
        /// </summary>
        public static void OpenFile(TideKeys keys, string vaultPath, string outPath, Action<long, long> progress)
        {
            using var fs = File.OpenRead(vaultPath);
            var m = new byte[4];
            if (fs.Read(m, 0, 4) != 4) throw new CryptographicException("封印文件为空");
            if (m[0] == (byte)'T' && m[1] == (byte)'L' && m[2] == (byte)'F' && m[3] == (byte)'1')
            {
                // ---- 旧格式：全量解密（旧封印都是 ≤512MB）----
                var all = new byte[fs.Length - 4];
                ReadExact(fs, all, all.Length);
                var vault = new byte[4 + all.Length];
                Buffer.BlockCopy(m, 0, vault, 0, 4);
                Buffer.BlockCopy(all, 0, vault, 4, all.Length);
                var info = OpenVault(keys, vault);
                File.WriteAllBytes(outPath, info.PlainBytes);
                progress?.Invoke(info.PlainBytes.Length, info.PlainBytes.Length);
                return;
            }
            if (m[0] == (byte)'T' && m[1] == (byte)'L' && m[2] == (byte)'F' && m[3] == (byte)'2')
            {
                var head = ReadHead(fs, m);
                using var dst = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None);
                TideStream.UnsealStream(keys, fs, dst, head, progress);
                return;
            }
            throw new CryptographicException("不是有效的封印文件");
        }

        /// <summary>验证密码（不解出全文件：TLF2 只验第一块；TLF1 全量验证）</summary>
        public static bool TryVerifyFile(TideKeys keys, string vaultPath)
        {
            try
            {
                using var fs = File.OpenRead(vaultPath);
                var m = new byte[4];
                if (fs.Read(m, 0, 4) != 4) return false;
                if (m[0] == (byte)'T' && m[1] == (byte)'L' && m[2] == (byte)'F' && m[3] == (byte)'1')
                {
                    var all = new byte[fs.Length - 4];
                    ReadExact(fs, all, all.Length);
                    var vault = new byte[4 + all.Length];
                    Buffer.BlockCopy(m, 0, vault, 0, 4);
                    Buffer.BlockCopy(all, 0, vault, 4, all.Length);
                    return TryVerify(keys, vault);
                }
                if (m[0] == (byte)'T' && m[1] == (byte)'L' && m[2] == (byte)'F' && m[3] == (byte)'2')
                {
                    var head = ReadHead(fs, m);
                    return TideStream.TryVerifyFirstChunk(keys, fs, head);
                }
                return false;
            }
            catch { return false; }
        }

        /// <summary>读 TLF2 头（调用方已消费 4 字节魔数，需回传以拼完整头）</summary>
        static TideStream.ParsedHeader ReadHead(FileStream fs, byte[] magic)
        {
            var pre = new byte[11];                                  // ver(1) + origLen(8) + nameLen(2)
            ReadExact(fs, pre, 11);
            int nameLen = pre[9] | pre[10] << 8;
            if (nameLen < 0 || nameLen > 65535) throw new CryptographicException("封印文件损坏（头）");
            var nb = new byte[nameLen]; ReadExact(fs, nb, nameLen);
            var tail = new byte[28]; ReadExact(fs, tail, 28);       // ivBase(12) + salt(16)
            var whole = new byte[4 + 11 + nameLen + 28];
            Buffer.BlockCopy(magic, 0, whole, 0, 4);
            Buffer.BlockCopy(pre, 0, whole, 4, 11);
            Buffer.BlockCopy(nb, 0, whole, 15, nameLen);
            Buffer.BlockCopy(tail, 0, whole, 15 + nameLen, 28);
            return TideStream.ParseHeader(whole);
        }

        static void ReadExact(Stream s, byte[] b, int n)
        {
            int off = 0;
            while (off < n)
            {
                int r = s.Read(b, off, n - off);
                if (r <= 0) throw new CryptographicException("封印数据不完整");
                off += r;
            }
        }

        // ================= 旧格式（TLF1 + TIDE3，兼容读写；测试用） =================
        public sealed class VaultInfo
        {
            public byte[] PlainBytes;
            public string OriginalName;
        }

        public static byte[] BuildVault(TideKeys keys, byte[] plain, string originalName, byte[] iv1, byte[] iv2)
        {
            if (plain == null || plain.Length == 0) throw new InvalidOperationException("空文件无法封印");
            var name = System.Text.Encoding.UTF8.GetBytes(originalName);
            if (name.Length > 65535) throw new InvalidOperationException("文件名过长");
            // 布局与 v1~v3 完全一致：TLF1 | ver=1 | 保留3B | origLen(8,LE) | nameLen(2,LE) | name | seal
            var head = new byte[18 + name.Length];
            Buffer.BlockCopy(MagicTlf1, 0, head, 0, 4);
            head[4] = 1; head[5] = 0; head[6] = 0; head[7] = 0;      // ver + 保留
            long L = plain.Length;                                     // 必须 long：int 移位 ≥32 位会回绕！
            for (int i = 0; i < 8; i++) head[8 + i] = (byte)(L >> (8 * i) & 0xFF);
            head[16] = (byte)(name.Length & 0xFF); head[17] = (byte)(name.Length >> 8 & 0xFF);
            Buffer.BlockCopy(name, 0, head, 18, name.Length);

            var seal = TideCore.SealBytes(keys, plain, iv1, iv2, TideCore.SiteSalt);
            var outB = new byte[head.Length + seal.Length];
            Buffer.BlockCopy(head, 0, outB, 0, head.Length);
            Buffer.BlockCopy(seal, 0, outB, head.Length, seal.Length);
            return outB;
        }

        public static VaultInfo OpenVault(TideKeys keys, byte[] vault)
        {
            if (vault.Length < 18 + 61) throw new InvalidOperationException("封印文件损坏");
            if (vault[0] != MagicTlf1[0] || vault[1] != MagicTlf1[1] || vault[2] != MagicTlf1[2] || vault[3] != MagicTlf1[3])
                throw new InvalidOperationException("不是有效的封印文件（TLF1）");
            long origLen = BitConverter.ToInt64(vault, 8);   // 与 v1~v3 同源
            int nameLen = vault[16] | vault[17] << 8;
            if (origLen < 0 || nameLen < 0 || 18 + nameLen > vault.Length) throw new InvalidOperationException("封印文件损坏（头）");
            var name = System.Text.Encoding.UTF8.GetString(vault, 18, nameLen);
            if (vault.Length < 18 + nameLen + 61) throw new InvalidOperationException("封印文件损坏（密文）");

            var plain = TideCore.UnsealBytes(keys, vault.AsSpan(18 + nameLen).ToArray());
            if (plain.Length != origLen) throw new InvalidOperationException("封印文件损坏（长度不符）");
            return new VaultInfo { PlainBytes = plain, OriginalName = name };
        }

        // 尝试验证密码（TLF1，不落盘）
        public static bool TryVerify(TideKeys keys, byte[] vault)
        {
            try { OpenVault(keys, vault); return true; }
            catch (System.Security.Cryptography.CryptographicException) { return false; }
            catch (InvalidOperationException) { return false; }
        }
    }
}
