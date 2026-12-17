// ============================================================
//  TideStream —— TLF2 流式封印（v4.0 起的写入格式）
//  布局: TLF2 | ver=1 | origLen(8,LE) | nameLen(2,LE) | name | ivBase(12) | salt(16)
//        之后为分块密文: len(4,LE) | ct | tag(16)   （块 = 4MiB 明文，末块为余量）
//  层次: 潮汐流 RNG 白化层（Drift1 派生，位置相关，双向同构） + 每块 AES-256-GCM
//  - 任意大小：内存占用恒为单块
//  - 每块独立认证（AAD 绑定 块号/总长/文件名），篡改/截断即失败
//  - IV = ivBase 前 8 字节 || 块号(BE32)，跨文件跨块不重复
// ============================================================
using System;
using System.IO;
using System.Security.Cryptography;

namespace TideLock
{
    internal static class TideStream
    {
        public const int ChunkSize = 4 << 20;                  // 4 MiB
        static readonly byte[] Magic = { (byte)'T', (byte)'L', (byte)'F', (byte)'2' };

        // 潮汐白化层：位置对齐的密钥流（每 4 字节一个 RNG 输出，小端取字节）
        internal sealed class Whitener
        {
            readonly TideRng _rng;
            uint _cur;
            public Whitener(byte[] key) => _rng = new TideRng(key, 0x54CBDDE5u);
            public void Xor(Span<byte> buf, long startIndex)
            {
                long pos = startIndex;
                for (int i = 0; i < buf.Length; i++, pos++)
                {
                    if ((pos & 3) == 0) _cur = _rng.Next();
                    buf[i] ^= (byte)(_cur >> (8 * (int)(pos & 3)));
                }
            }
        }

        // ---- 头部 ----
        internal static int HeaderSize(string name)
        {
            var nb = System.Text.Encoding.UTF8.GetBytes(name);
            return 4 + 1 + 8 + 2 + nb.Length + 12 + 16;
        }

        internal static byte[] BuildHeader(long origLen, string name, byte[] ivBase, byte[] salt)
        {
            var nb = System.Text.Encoding.UTF8.GetBytes(name);
            var h = new byte[4 + 1 + 8 + 2 + nb.Length + 12 + 16];
            Buffer.BlockCopy(Magic, 0, h, 0, 4);
            h[4] = 1;
            h[5] = (byte)(origLen & 0xFF); h[6] = (byte)(origLen >> 8 & 0xFF); h[7] = (byte)(origLen >> 16 & 0xFF); h[8] = (byte)(origLen >> 24 & 0xFF);
            h[9] = (byte)(origLen >> 32 & 0xFF); h[10] = (byte)(origLen >> 40 & 0xFF); h[11] = (byte)(origLen >> 48 & 0xFF); h[12] = (byte)(origLen >> 56 & 0xFF);
            h[13] = (byte)(nb.Length & 0xFF); h[14] = (byte)(nb.Length >> 8 & 0xFF);
            Buffer.BlockCopy(nb, 0, h, 15, nb.Length);
            Buffer.BlockCopy(ivBase, 0, h, 15 + nb.Length, 12);
            Buffer.BlockCopy(salt, 0, h, 15 + nb.Length + 12, 16);
            return h;
        }

        internal sealed class ParsedHeader
        {
            public long OrigLen;
            public string Name;
            public byte[] IvBase = new byte[12];
            public int HeaderLen;
        }

        internal static ParsedHeader ParseHeader(ReadOnlySpan<byte> head)
        {
            if (head.Length < 15 || head[0] != 'T' || head[1] != 'L' || head[2] != 'F' || head[3] != '2') throw new CryptographicException("bad magic");
            if (head[4] != 1) throw new CryptographicException("不支持的 TLF2 版本");
            long len = head[5] | (long)head[6] << 8 | (long)head[7] << 16 | (long)head[8] << 24 | (long)head[9] << 32 | (long)head[10] << 40 | (long)head[11] << 48 | (long)head[12] << 56;
            int nameLen = head[13] | head[14] << 8;
            // 头部必须容纳 15(固定) + nameLen + 28(ivBase12+salt16)，否则是畸形封印，
            // 用明确的 CryptographicException 拒绝，避免 Slice 越界抛含义不明的异常。
            if (nameLen < 0 || (long)15 + nameLen + 28 > head.Length) throw new CryptographicException("封印头损坏");
            var name = System.Text.Encoding.UTF8.GetString(head.Slice(15, nameLen));
            var p = new ParsedHeader { OrigLen = len, Name = name, HeaderLen = 15 + nameLen + 28 };
            head.Slice(15 + nameLen, 12).CopyTo(p.IvBase);
            return p;
        }

        // 块 AAD：TL2A | 块号(8) | 总长(8) | 名字
        // 文件名 UTF8 字节由调用方预计算一次（大文件每 4MiB 一块，避免逐块重复编码/分配）
        static byte[] ChunkAad(long chunkIndex, long origLen, byte[] nb)
        {
            var a = new byte[4 + 8 + 8 + nb.Length];
            a[0] = (byte)'T'; a[1] = (byte)'L'; a[2] = (byte)'2'; a[3] = (byte)'A';
            a[4] = (byte)(chunkIndex & 0xFF); a[5] = (byte)(chunkIndex >> 8 & 0xFF); a[6] = (byte)(chunkIndex >> 16 & 0xFF); a[7] = (byte)(chunkIndex >> 24 & 0xFF);
            a[8] = (byte)(chunkIndex >> 32 & 0xFF); a[9] = (byte)(chunkIndex >> 40 & 0xFF); a[10] = (byte)(chunkIndex >> 48 & 0xFF); a[11] = (byte)(chunkIndex >> 56 & 0xFF);
            a[12] = (byte)(origLen & 0xFF); a[13] = (byte)(origLen >> 8 & 0xFF); a[14] = (byte)(origLen >> 16 & 0xFF); a[15] = (byte)(origLen >> 24 & 0xFF);
            a[16] = (byte)(origLen >> 32 & 0xFF); a[17] = (byte)(origLen >> 40 & 0xFF); a[18] = (byte)(origLen >> 48 & 0xFF); a[19] = (byte)(origLen >> 56 & 0xFF);
            Buffer.BlockCopy(nb, 0, a, 20, nb.Length);
            return a;
        }

        static byte[] ChunkIv(byte[] ivBase, long chunkIndex)
        {
            var iv = new byte[12];
            Buffer.BlockCopy(ivBase, 0, iv, 0, 8);
            iv[8] = (byte)(chunkIndex >> 24 & 0xFF); iv[9] = (byte)(chunkIndex >> 16 & 0xFF); iv[10] = (byte)(chunkIndex >> 8 & 0xFF); iv[11] = (byte)(chunkIndex & 0xFF);
            return iv;
        }

        // ================= 流式写入 =================
        /// <summary>封印：从 src 读取明文流式写入 dst（TLF2）。progress(已处理字节)</summary>
        public static ParsedHeader SealStream(TideKeys keys, Stream src, Stream dst, string name, Action<long, long> progress)
        {
            long total = src.Length;
            var ivBase = RandomNumberGenerator.GetBytes(12);
            var head = BuildHeader(total, name, ivBase, TideCore.SiteSalt);
            dst.Write(head, 0, head.Length);

            var buf = new byte[ChunkSize];
            var w = new Whitener(keys.Drift1);
            var nameBytes = System.Text.Encoding.UTF8.GetBytes(name);   // 预计算一次，逐块复用
            long done = 0, chunkIndex = 0;
            using (var gcm = new TideGcm(keys.Aes1))
            {
                int r;
                while ((r = src.Read(buf, 0, buf.Length)) > 0)
                {
                    var span = buf.AsSpan(0, r);
                    w.Xor(span, done);                    // 白化层（位置对齐）
                    var ct = new byte[r];
                    var tag = new byte[16];
                    gcm.Encrypt(ChunkIv(ivBase, chunkIndex), span, ct, tag, ChunkAad(chunkIndex, total, nameBytes));
                    var lb = new byte[4];
                    lb[0] = (byte)(r & 0xFF); lb[1] = (byte)(r >> 8 & 0xFF); lb[2] = (byte)(r >> 16 & 0xFF); lb[3] = (byte)(r >> 24 & 0xFF);
                    dst.Write(lb, 0, 4);
                    dst.Write(ct, 0, r);
                    dst.Write(tag, 0, 16);
                    done += r; chunkIndex++;
                    progress?.Invoke(done, total);
                }
            }
            return ParseHeader(head);
        }

        /// <summary>解封：从 vault（定位到 body）流式写出明文。密码错/损坏 → CryptographicException</summary>
        public static void UnsealStream(TideKeys keys, Stream body, Stream dst, ParsedHeader h, Action<long, long> progress)
        {
            var w = new Whitener(keys.Drift1);
            var buf = new byte[ChunkSize];
            var nameBytes = System.Text.Encoding.UTF8.GetBytes(h.Name);   // 预计算一次，逐块复用
            long done = 0, chunkIndex = 0;
            using (var gcm = new TideGcm(keys.Aes1))
            {
                while (done < h.OrigLen)
                {
                    var lb = new byte[4];
                    if (ReadExactly(body, lb, 4) != 4) throw new CryptographicException("封印数据不完整");
                    int len = lb[0] | lb[1] << 8 | lb[2] << 16 | lb[3] << 24;
                    if (len <= 0 || len > ChunkSize || done + len > h.OrigLen) throw new CryptographicException("封印数据损坏");
                    var ct = new byte[len]; var tag = new byte[16];
                    if (ReadExactly(body, ct, len) != len || ReadExactly(body, tag, 16) != 16) throw new CryptographicException("封印数据不完整");
                    var pt = new byte[len];
                    gcm.Decrypt(ChunkIv(h.IvBase, chunkIndex), ct, tag, pt, ChunkAad(chunkIndex, h.OrigLen, nameBytes));
                    w.Xor(pt, done);
                    dst.Write(pt, 0, len);
                    done += len; chunkIndex++;
                    progress?.Invoke(done, h.OrigLen);
                }
                // 必须恰好读完：尾部不允许有多余数据
                if (body.ReadByte() != -1) throw new CryptographicException("封印数据损坏（尾部多余）");
            }
        }

        /// <summary>快速验证密码（只解第一块）</summary>
        public static bool TryVerifyFirstChunk(TideKeys keys, Stream body, ParsedHeader h)
        {
            try
            {
                var lb = new byte[4];
                if (ReadExactly(body, lb, 4) != 4) return false;
                int len = lb[0] | lb[1] << 8 | lb[2] << 16 | lb[3] << 24;
                if (len <= 0 || len > ChunkSize || len > h.OrigLen) return false;
                var ct = new byte[len]; var tag = new byte[16];
                if (ReadExactly(body, ct, len) != len || ReadExactly(body, tag, 16) != 16) return false;
                using (var gcm = new TideGcm(keys.Aes1))
                {
                    var pt = new byte[len];
                    gcm.Decrypt(ChunkIv(h.IvBase, 0), ct, tag, pt, ChunkAad(0, h.OrigLen, System.Text.Encoding.UTF8.GetBytes(h.Name)));
                }
                return true;
            }
            catch { return false; }
        }

        static int ReadExactly(Stream s, byte[] b, int n)
        {
            int off = 0;
            while (off < n)
            {
                int r = s.Read(b, off, n - off);
                if (r <= 0) return off;
                off += r;
            }
            return n;
        }
    }
}
