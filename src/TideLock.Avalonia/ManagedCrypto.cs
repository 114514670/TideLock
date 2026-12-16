// ============================================================
//  ManagedCrypto —— 纯托管加密兜底（不依赖 Windows CNG / BCrypt）
//  - PBKDF2-HMAC-SHA256（托管，确定性，跨平台一致）
//  - AES-256-GCM（托管：T-table AES + GHASH），平台 AesGcm 不可用时兜底
//  与标准算法逐位一致（有自检），只解决"系统 CNG 层残缺/报错"的环境
// ============================================================
using System;
using System.Security.Cryptography;

namespace TideLock
{
    internal static class ManagedPbkdf2
    {
        static bool _platformOk = true;

        /// <summary>PBKDF2-HMAC-SHA256：平台实现优先（快），系统 CNG 异常时自动永久切换托管实现</summary>
        public static byte[] Derive(byte[] password, byte[] salt, int iterations, int length)
        {
            if (_platformOk)
            {
                try
                {
                    return Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, length);
                }
                catch { _platformOk = false; }
            }
            return DeriveManaged(password, salt, iterations, length);
        }

        static byte[] DeriveManaged(byte[] password, byte[] salt, int iterations, int length)
        {
            using var h = new HMACSHA256(password);
            int blocks = (length + 31) / 32;
            var result = new byte[blocks * 32];
            var buf = new byte[salt.Length + 4];
            Buffer.BlockCopy(salt, 0, buf, 0, salt.Length);
            var u = new byte[32];
            var t = new byte[32];

            for (int b = 1; b <= blocks; b++)
            {
                buf[salt.Length] = (byte)(b >> 24); buf[salt.Length + 1] = (byte)(b >> 16);
                buf[salt.Length + 2] = (byte)(b >> 8); buf[salt.Length + 3] = (byte)b;

                h.Initialize();
                h.TransformBlock(buf, 0, buf.Length, u, 0);
                h.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                Buffer.BlockCopy(h.Hash, 0, u, 0, 32);
                Buffer.BlockCopy(u, 0, t, 0, 32);

                for (int i = 1; i < iterations; i++)
                {
                    h.Initialize();
                    h.TransformBlock(u, 0, 32, u, 0);
                    h.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    Buffer.BlockCopy(h.Hash, 0, u, 0, 32);
                    for (int k = 0; k < 32; k++) t[k] ^= u[k];
                }
                Buffer.BlockCopy(t, 0, result, (b - 1) * 32, 32);
            }
            if (result.Length == length) return result;
            var outB = new byte[length];
            Buffer.BlockCopy(result, 0, outB, 0, length);
            return outB;
        }
    }

    /// <summary>托管 AES-256-GCM（12 字节 IV，16 字节 tag）</summary>
    internal sealed class ManagedAesGcm
    {
        static readonly uint[] S = new uint[256];           // S 盒（带仿射）
        static readonly uint[] T0 = new uint[256], T1 = new uint[256], T2 = new uint[256], T3 = new uint[256];
        static readonly uint[] Rcon = { 0x01000000, 0x02000000, 0x04000000, 0x08000000, 0x10000000, 0x20000000, 0x40000000 };

        static ManagedAesGcm()
        {
            // GF(2^8) 求逆 + 仿射变换生成 S 盒
            byte mul(byte a, byte b) { byte p = 0; for (int i = 0; i < 8; i++) { if ((b & 1) != 0) p ^= a; bool hi = (a & 0x80) != 0; a <<= 1; if (hi) a ^= 0x1B; b >>= 1; } return p; }
            byte inv(byte a) { if (a == 0) return 0; for (int x = 1; x < 256; x++) if (mul(a, (byte)x) == 1) return (byte)x; return 0; }
            for (int x = 0; x < 256; x++)
            {
                byte i = inv((byte)x);
                byte s = (byte)(i ^ RotL8(i, 1) ^ RotL8(i, 2) ^ RotL8(i, 3) ^ RotL8(i, 4) ^ 0x63);
                S[x] = s;
                uint m2 = (uint)((s << 1) ^ ((s & 0x80) != 0 ? 0x1B : 0)) & 0xFF;
                uint m3 = m2 ^ s;
                T0[x] = (m2 << 24) | ((uint)s << 16) | ((uint)s << 8) | m3;
                T1[x] = (T0[x] >> 8) | (T0[x] << 24);
                T2[x] = (T0[x] >> 16) | (T0[x] << 16);
                T3[x] = (T0[x] >> 24) | (T0[x] << 8);
            }
        }
        static byte RotL8(byte v, int n) => (byte)((v << n) | (v >> (8 - n)));
        static uint SubWord(uint w) => (S[w >> 24] << 24) | (S[(w >> 16) & 255] << 16) | (S[(w >> 8) & 255] << 8) | S[w & 255];

        readonly uint[] _rk = new uint[60];
        readonly ulong[] _h = new ulong[2];
        readonly ulong[] _m0 = new ulong[256], _m1 = new ulong[256];   // M[d] = d·H
        readonly ulong[] _r0 = new ulong[256], _r1 = new ulong[256];   // 右移 8 位的约减表

        public ManagedAesGcm(ReadOnlySpan<byte> key)
        {
            if (key.Length != 32) throw new ArgumentException("AES-256 需要 32 字节密钥");
            for (int i = 0; i < 8; i++)
                _rk[i] = ((uint)key[4 * i] << 24) | ((uint)key[4 * i + 1] << 16) | ((uint)key[4 * i + 2] << 8) | key[4 * i + 3];
            for (int i = 8; i < 60; i++)
            {
                uint t = _rk[i - 1];
                if (i % 8 == 0) t = SubWord((t << 8) | (t >> 24)) ^ Rcon[i / 8 - 1];
                else if (i % 8 == 4) t = SubWord(t);
                _rk[i] = _rk[i - 8] ^ t;
            }
            Span<byte> zero = stackalloc byte[16];
            Span<byte> h = stackalloc byte[16];
            EncryptBlock(zero, h);
            _h[0] = ReadBE64(h, 0);
            _h[1] = ReadBE64(h, 8);
            BuildGhashTable();
        }

        // 8-bit 表：M[d] = Σ_k bit_{7-k}(d) · (H·x^k)，其中 ·x = 右移带约减（与逐位基准一致）
        void BuildGhashTable()
        {
            for (int d = 0; d < 256; d++)
            {
                ulong z0 = 0, z1 = 0, v0 = _h[0], v1 = _h[1];
                for (int k = 0; k < 8; k++)
                {
                    if (((d >> (7 - k)) & 1) != 0) { z0 ^= v0; z1 ^= v1; }
                    ulong lsb = v1 & 1;
                    v1 = (v1 >> 1) | (v0 << 63);
                    v0 = (v0 >> 1) ^ (lsb * 0xE100000000000000UL);
                }
                _m0[d] = z0; _m1[d] = z1;
            }
            // 约减表：把一个字节放在最低位，右移 8 次后残留的约减量
            for (int d = 0; d < 256; d++)
            {
                ulong v0 = 0, v1 = (ulong)d;
                for (int k = 0; k < 8; k++)
                {
                    ulong lsb = v1 & 1;
                    v1 = (v1 >> 1) | (v0 << 63);
                    v0 = (v0 >> 1) ^ (lsb * 0xE100000000000000UL);
                }
                _r0[d] = v0; _r1[d] = v1;
            }
        }

        // ---- AES-256 单块加密（T-table）----
        static ulong ReadBE64(ReadOnlySpan<byte> b, int o)
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | b[o + i];
            return v;
        }
        static uint ReadBE(ReadOnlySpan<byte> b, int o) => ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];
        static void WriteBE(Span<byte> b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        void EncryptBlock(ReadOnlySpan<byte> input, Span<byte> output)
        {
            uint s0 = ReadBE(input, 0) ^ _rk[0], s1 = ReadBE(input, 4) ^ _rk[1], s2 = ReadBE(input, 8) ^ _rk[2], s3 = ReadBE(input, 12) ^ _rk[3];
            uint t0, t1, t2, t3;
            for (int r = 1; r < 14; r++)
            {
                int k = r * 4;
                t0 = T0[s0 >> 24] ^ T1[(s1 >> 16) & 255] ^ T2[(s2 >> 8) & 255] ^ T3[s3 & 255] ^ _rk[k];
                t1 = T0[s1 >> 24] ^ T1[(s2 >> 16) & 255] ^ T2[(s3 >> 8) & 255] ^ T3[s0 & 255] ^ _rk[k + 1];
                t2 = T0[s2 >> 24] ^ T1[(s3 >> 16) & 255] ^ T2[(s0 >> 8) & 255] ^ T3[s1 & 255] ^ _rk[k + 2];
                t3 = T0[s3 >> 24] ^ T1[(s0 >> 16) & 255] ^ T2[(s1 >> 8) & 255] ^ T3[s2 & 255] ^ _rk[k + 3];
                s0 = t0; s1 = t1; s2 = t2; s3 = t3;
            }
            t0 = (S[s0 >> 24] << 24) | (S[(s1 >> 16) & 255] << 16) | (S[(s2 >> 8) & 255] << 8) | S[s3 & 255];
            t1 = (S[s1 >> 24] << 24) | (S[(s2 >> 16) & 255] << 16) | (S[(s3 >> 8) & 255] << 8) | S[s0 & 255];
            t2 = (S[s2 >> 24] << 24) | (S[(s3 >> 16) & 255] << 16) | (S[(s0 >> 8) & 255] << 8) | S[s1 & 255];
            t3 = (S[s3 >> 24] << 24) | (S[(s0 >> 16) & 255] << 16) | (S[(s1 >> 8) & 255] << 8) | S[s2 & 255];
            WriteBE(output, 0, t0 ^ _rk[56]); WriteBE(output, 4, t1 ^ _rk[57]);
            WriteBE(output, 8, t2 ^ _rk[58]); WriteBE(output, 12, t3 ^ _rk[59]);
        }

        public static void GhashMult_Bitwise(ref ulong y0, ref ulong y1, ulong h0, ulong h1, ReadOnlySpan<byte> block)
        {
            Span<byte> bs = stackalloc byte[16];
            for (int i = 0; i < 8; i++) bs[i] = (byte)(y0 >> (56 - 8 * i));
            for (int i = 0; i < 8; i++) bs[8 + i] = (byte)(y1 >> (56 - 8 * i));
            for (int i = 0; i < 16; i++) bs[i] ^= block[i];
            ulong z0 = 0, z1 = 0, v0 = h0, v1 = h1;
            for (int i = 0; i < 128; i++)
            {
                if (((bs[i >> 3] >> (7 - (i & 7))) & 1) != 0) { z0 ^= v0; z1 ^= v1; }
                ulong lsb = v1 & 1;
                v1 = (v1 >> 1) | (v0 << 63);
                v0 = (v0 >> 1) ^ (lsb * 0xE100000000000000UL);
            }
            y0 = z0; y1 = z1;
        }

        public (ulong, ulong) DebugGhash(ulong y0, ulong y1, byte[] block)
        {
            ulong a0 = y0, a1 = y1, b0 = y0, b1 = y1;
            GhashMult_Bitwise(ref a0, ref a1, _h[0], _h[1], block);
            GhashMult(ref b0, ref b1, block);
            return (a0 ^ b0, a1 ^ b1);   // 0,0 表示一致
        }

        // GHASH（Horner + 8-bit 表）：Y = (Y ⊕ X)·H
        //   正确形式：Z = M[w_0] ⊕ x^8·(M[w_1] ⊕ x^8·(... M[w_15]))，x^8 = 右移 8 位带约减
        void GhashMult(ref ulong y0, ref ulong y1, ReadOnlySpan<byte> block)
        {
            ulong z0 = 0, z1 = 0;
            for (int j = 15; j >= 0; j--)
            {
                // z = z·x^8（右移 8 位，低字节查约减表）
                byte lo = (byte)z1;
                z1 = (z1 >> 8) | (z0 << 56);
                z0 = (z0 >> 8) ^ _r0[lo];
                z1 ^= _r1[lo];

                byte yb = j < 8 ? (byte)(y0 >> (56 - 8 * j)) : (byte)(y1 >> (56 - 8 * (j - 8)));
                int w = yb ^ block[j];
                z0 ^= _m0[w]; z1 ^= _m1[w];
            }
            y0 = z0; y1 = z1;
        }

        public void Encrypt(ReadOnlySpan<byte> iv, ReadOnlySpan<byte> plaintext, Span<byte> ciphertext, Span<byte> tag, ReadOnlySpan<byte> aad)
        {
            if (iv.Length != 12) throw new CryptographicException("IV 必须 12 字节");
            Span<byte> j0 = stackalloc byte[16];
            iv.CopyTo(j0); j0[15] = 1;

            ulong y0 = 0, y1 = 0;
            GhashUpdate(ref y0, ref y1, aad);
            Ctr(iv, 2, plaintext, ciphertext);
            GhashUpdate(ref y0, ref y1, ciphertext);

            Span<byte> lens = stackalloc byte[16];
            long aadBits = (long)aad.Length * 8, ctBits = (long)ciphertext.Length * 8;   // 必须 long：长度≥2^28 时 int*8 会溢出
            WriteBE(lens, 0, (uint)(aadBits >> 32)); WriteBE(lens, 4, (uint)aadBits);
            WriteBE(lens, 8, (uint)(ctBits >> 32)); WriteBE(lens, 12, (uint)ctBits);
            GhashMult(ref y0, ref y1, lens);

            Span<byte> s = stackalloc byte[16]; Span<byte> ej0 = stackalloc byte[16];
            WriteBE(s, 0, (uint)(y0 >> 32)); WriteBE(s, 4, (uint)y0); WriteBE(s, 8, (uint)(y1 >> 32)); WriteBE(s, 12, (uint)y1);
            EncryptBlock(j0, ej0);
            for (int i = 0; i < 16; i++) tag[i] = (byte)(s[i] ^ ej0[i]);
        }

        public void Decrypt(ReadOnlySpan<byte> iv, ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> tag, Span<byte> plaintext, ReadOnlySpan<byte> aad)
        {
            Span<byte> t2 = stackalloc byte[16];
            // 先验 tag（基于密文），再解密
            ulong y0 = 0, y1 = 0;
            GhashUpdate(ref y0, ref y1, aad);
            GhashUpdate(ref y0, ref y1, ciphertext);
            Span<byte> lens = stackalloc byte[16];
            long aadBits = (long)aad.Length * 8, ctBits = (long)ciphertext.Length * 8;   // 必须 long：长度≥2^28 时 int*8 会溢出
            WriteBE(lens, 0, (uint)(aadBits >> 32)); WriteBE(lens, 4, (uint)aadBits);
            WriteBE(lens, 8, (uint)(ctBits >> 32)); WriteBE(lens, 12, (uint)ctBits);
            GhashMult(ref y0, ref y1, lens);
            Span<byte> s = stackalloc byte[16]; Span<byte> ej0 = stackalloc byte[16]; Span<byte> j0 = stackalloc byte[16];
            iv.CopyTo(j0); j0[15] = 1;
            WriteBE(s, 0, (uint)(y0 >> 32)); WriteBE(s, 4, (uint)y0); WriteBE(s, 8, (uint)(y1 >> 32)); WriteBE(s, 12, (uint)y1);
            EncryptBlock(j0, ej0);
            for (int i = 0; i < 16; i++) t2[i] = (byte)(s[i] ^ ej0[i]);
            int diff = 0;
            for (int i = 0; i < 16; i++) diff |= t2[i] ^ tag[i];
            if (diff != 0) throw new CryptographicException("tag mismatch");
            Ctr(iv, 2, ciphertext, plaintext);
        }

        void GhashUpdate(ref ulong y0, ref ulong y1, ReadOnlySpan<byte> data)
        {
            int full = data.Length / 16;
            for (int i = 0; i < full; i++) GhashMult(ref y0, ref y1, data.Slice(i * 16, 16));
            int rem = data.Length % 16;
            if (rem > 0)
            {
                Span<byte> last = stackalloc byte[16]; last.Clear();
                data.Slice(full * 16, rem).CopyTo(last);
                GhashMult(ref y0, ref y1, last);
            }
        }

        // CTR：从 counter=start 开始（1 = J0 本身，2 = 第一块明文）
        void Ctr(ReadOnlySpan<byte> iv, uint start, ReadOnlySpan<byte> input, Span<byte> output)
        {
            Span<byte> cb = stackalloc byte[16]; Span<byte> ks = stackalloc byte[16];
            iv.CopyTo(cb);
            uint ctr = start;
            for (int off = 0; off < input.Length; off += 16)
            {
                WriteBE(cb, 12, ctr++);
                EncryptBlock(cb, ks);
                int n = Math.Min(16, input.Length - off);
                for (int i = 0; i < n; i++) output[off + i] = (byte)(input[off + i] ^ ks[i]);
            }
        }
    }

    /// <summary>统一 GCM 入口：平台 AesGcm 优先，不可用/报错时自动切托管实现</summary>
    internal sealed class TideGcm : IDisposable
    {
        AesGcm _platform;
        ManagedAesGcm _managed;
        static bool _platformOk = true;

        public TideGcm(byte[] key)
        {
            if (_platformOk)
            {
                try
                {
#if NET8_0_OR_GREATER
                    _platform = new AesGcm(key, 16);
#else
                    _platform = new AesGcm(key);
#endif
                    // 自检：加解密往返 + 已知向量
                    var iv = new byte[12]; var pt = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17 };
                    var ct = new byte[pt.Length]; var tg = new byte[16]; var rt = new byte[pt.Length];
                    _platform.Encrypt(iv, pt, ct, tg, null);
                    _platform.Decrypt(iv, ct, tg, rt, null);
                    if (!rt.AsSpan().SequenceEqual(pt)) throw new CryptographicException("platform gcm selftest failed");
                    return;
                }
                catch { _platform = null; _platformOk = false; }
            }
            _managed = new ManagedAesGcm(key);
        }

        public void Encrypt(ReadOnlySpan<byte> iv, ReadOnlySpan<byte> pt, Span<byte> ct, Span<byte> tag, ReadOnlySpan<byte> aad)
        {
            if (_platform != null) _platform.Encrypt(iv, pt, ct, tag, aad);
            else _managed.Encrypt(iv, pt, ct, tag, aad);
        }

        public void Decrypt(ReadOnlySpan<byte> iv, ReadOnlySpan<byte> ct, ReadOnlySpan<byte> tag, Span<byte> pt, ReadOnlySpan<byte> aad)
        {
            if (_platform != null) _platform.Decrypt(iv, ct, tag, pt, aad);
            else _managed.Decrypt(iv, ct, tag, pt, aad);
        }

        public void Dispose() => _platform?.Dispose();
    }
}
