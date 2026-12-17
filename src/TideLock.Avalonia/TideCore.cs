// ============================================================
//  TideLock - 潮汐算法 V4 核心（C# 移植版）
//  与 站点 潮汐核心.JS 逐字节对齐：
//  潮汐扩散(自研)×2 + AES-256-GCM×2 + PBKDF2 600,000 轮
//  移植自用户自研 JS（TIDE3），跨语言互通可验证。
// ============================================================
using System;
using System.Security.Cryptography;
using System.Text;

namespace TideLock
{
    internal static class TideMath
    {
        public static uint Rol32(uint x, int n) => (x << n) | (x >> (32 - n));
        public static uint Imul(uint a, uint b) => unchecked(a * b);
    }

    /// <summary>潮汐流 RNG —— 与 JS makeRng 位级一致</summary>
    internal sealed class TideRng
    {
        private readonly uint[] _s = new uint[4];

        public TideRng(byte[] keyBytes, uint domain)
        {
            _s[0] = 0x243F6A88u;
            _s[1] = 0x85A308D3u;
            _s[2] = 0x13198A2Eu;
            _s[3] = 0x03707344u;
            uint acc = unchecked(domain * 0x9E3779B9u);
            for (int i = 0; i < keyBytes.Length; i++)
            {
                acc = unchecked(acc + keyBytes[i] + 0x5A5Au);
                int j = i & 3;
                _s[j] = unchecked(TideMath.Imul(_s[j] ^ acc, 0x85EBCA6Bu) ^ (_s[j] >> 13));
                if ((i & 7) == 7)
                {
                    int jn = (i + 1) & 3;
                    _s[jn] = unchecked(_s[jn] + _s[j]);
                }
            }
            for (int i = 0; i < 16; i++) Next();
        }

        public uint Next()
        {
            var st = _s;
            uint r = TideMath.Imul(TideMath.Rol32(unchecked(st[1] * 5u), 7), 9u);
            uint t = unchecked(st[1] << 9);
            st[2] ^= st[0];
            st[3] ^= st[1];
            st[1] ^= st[2];
            st[0] ^= st[3];
            st[2] ^= t;
            st[3] = TideMath.Rol32(st[3], 11);
            return r;
        }
    }

    /// <summary>潮汐链 —— 与 JS tideChain 位级一致</summary>
    internal static class TideChainCipher
    {
        public static byte[] Run(byte[] bytes, byte[] key, uint domain, bool forward, bool inverse)
        {
            int n = bytes.Length;
            byte[] o = (byte[])bytes.Clone();
            if (n == 0) return o;

            var rng = new TideRng(key, domain);
            uint tide = rng.Next(), flow = rng.Next();
            for (int k = 0; k < n; k++)
            {
                if (k > 0 && (k & 3) == 0) flow = rng.Next();
                int idx = forward ? k : (n - 1 - k);

                uint x = unchecked(tide ^ TideMath.Imul((uint)(idx + 0x1F), 0x9E3779B1u) ^ 0x632BE59Bu);
                x = unchecked(TideMath.Imul(x ^ (x >> 15), 0x2C1B3C6Du));
                x = unchecked(TideMath.Imul(x ^ (x >> 12), 0x297A2D39u));
                x = x ^ (x >> 15);

                byte cur = o[idx];
                byte nxt = (byte)(cur ^ (x & 0xFF) ^ (flow & 0xFF) ^ (tide & 0xFF));
                o[idx] = nxt;
                uint feed = inverse ? cur : nxt;
                tide = TideMath.Rol32(unchecked(tide + TideMath.Imul(feed, 31u) + (uint)idx), 7);
            }
            return o;
        }
    }

    /// <summary>潮汐置换 —— 与 JS tidePermute 位级一致</summary>
    internal static class TidePermuteCipher
    {
        public static byte[] Run(byte[] bytes, byte[] key, uint domain, bool inverse)
        {
            int n = bytes.Length;
            byte[] o = (byte[])bytes.Clone();
            if (n < 2) return o;

            var rng = new TideRng(key, domain);
            var swaps = new uint[n - 1];
            for (int i = n - 1, si = 0; i > 0; i--, si++)
                swaps[si] = rng.Next() % (uint)(i + 1);

            if (!inverse)
            {
                int si = 0;
                for (int i = n - 1; i > 0; i--)
                {
                    int j = (int)swaps[si++];
                    (o[i], o[j]) = (o[j], o[i]);
                }
            }
            else
            {
                for (int i = 1; i < n; i++)
                {
                    int j = (int)swaps[n - 1 - i];
                    (o[i], o[j]) = (o[j], o[i]);
                }
            }
            return o;
        }
    }

    /// <summary>派生密钥组 —— 与 JS subKeys 一致（PBKDF2 600k + HMAC 子标签）</summary>
    public sealed class TideKeys
    {
        public byte[] Aes1, Aes2, Drift1, Drift2;
    }

    public static class TideCore
    {
        public const int PBKDF2_ROUNDS = 600000;
        public static readonly byte[] MAGIC3 = Encoding.ASCII.GetBytes("TIDE3");

        // 每次开锁现算（600k 轮约 0.5s）；与站点固定盐同构，密码即口令
        public static TideKeys LockKeys(string password)
        {
            // 密钥派生缓存：同一密码只算一次（600k 轮 ~0.5s），进程内复用；上限 64 条防爆内存。
            // 关键：缓存键用密码的 SHA-256 摘要，绝不把明文密码作为字典键常驻内存
            //（否则内存转储可直接读到主密码/应用密码，与"密码零存储"的承诺相悖）。
            if (_keyCache.Count > 64) _keyCache.Clear();
            var cacheKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(password ?? "")));
            var capturedPassword = password ?? "";
            return _keyCache.GetOrAdd(cacheKey, _ => SubKeys(capturedPassword, SiteSalt));
        }
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, TideKeys> _keyCache = new();
        public static int CachedKeyCount => _keyCache.Count;

        // 20B，与站点同源。缓存为只读实例：此前每次调用都 new 一个数组，
        // 而封印/解封/派生会多次读取它（尤其流式每块头部），改为一次性分配避免高频 GC 压力。
        static readonly byte[] _siteSalt = Encoding.ASCII.GetBytes("CYH-SITE-TIDE3-SALT!");
        public static byte[] SiteSalt => _siteSalt;  

        public static TideKeys SubKeys(string password, byte[] salt)
        {
            // 纯托管 PBKDF2-HMAC-SHA256（不依赖系统 CNG；与标准逐位一致）
            byte[] master = ManagedPbkdf2.Derive(Encoding.UTF8.GetBytes(password), salt, PBKDF2_ROUNDS, 32);

            byte[] Sub(string tag)
            {
                using var h = new HMACSHA256(master);
                return h.ComputeHash(Encoding.UTF8.GetBytes("TIDE3/" + tag));
            }

            return new TideKeys
            {
                Aes1 = Sub("AES-GATE-1"),
                Aes2 = Sub("AES-GATE-2"),
                Drift1 = Sub("TIDE-DRIFT-1"),
                Drift2 = Sub("TIDE-DRIFT-2")
            };
        }

        // 潮汐扩散 drift / undrift —— 与 JS 同序
        public static byte[] Drift(byte[] b, byte[] key)
        {
            b = TideChainCipher.Run(b, key, 0x51, forward: true, inverse: false);
            b = TidePermuteCipher.Run(b, key, 0x51, inverse: false);
            b = TideChainCipher.Run(b, key, 0xA7, forward: false, inverse: false);
            return b;
        }

        public static byte[] Undrift(byte[] b, byte[] key)
        {
            b = TideChainCipher.Run(b, key, 0xA7, forward: false, inverse: true);
            b = TidePermuteCipher.Run(b, key, 0x51, inverse: true);
            b = TideChainCipher.Run(b, key, 0x51, forward: true, inverse: true);
            return b;
        }

        // AES-256-GCM；输出 = ciphertext||tag（与 WebCrypto 布局一致）
        // TideGcm：平台 AesGcm 优先，系统 CNG 不可用时自动切换纯托管实现

        public static byte[] AesGcmEncrypt(byte[] key, byte[] iv, byte[] plaintext, byte[] aad)
        {
            var ct = new byte[plaintext.Length];
            var tag = new byte[16];
            using (var gcm = new TideGcm(key))
                gcm.Encrypt(iv, plaintext, ct, tag, aad ?? Array.Empty<byte>());
            var outB = new byte[ct.Length + 16];
            Buffer.BlockCopy(ct, 0, outB, 0, ct.Length);
            Buffer.BlockCopy(tag, 0, outB, ct.Length, 16);
            return outB;
        }

        public static byte[] AesGcmDecrypt(byte[] key, byte[] iv, byte[] ciphertextAndTag, byte[] aad)
        {
            if (ciphertextAndTag.Length < 16) throw new CryptographicException("bad length");
            int ctLen = ciphertextAndTag.Length - 16;
            var pt = new byte[ctLen];
            var tag = new byte[16];
            Buffer.BlockCopy(ciphertextAndTag, ctLen, tag, 0, 16);
            using (var gcm = new TideGcm(key))
                gcm.Decrypt(iv, ciphertextAndTag.AsSpan(0, ctLen), tag, pt, aad ?? Array.Empty<byte>());
            return pt;
        }

        // ---- 完整潮汐封印（与 JS TideCore.encrypt 同构，密钥可换）----
        // 输出布局: TIDE3 | salt[0:16] | iv1[12] | iv2[12] | c2
        public static byte[] SealBytes(TideKeys keys, byte[] plaintext, byte[] iv1, byte[] iv2, byte[] salt)
        {
            var header = new byte[45];
            Buffer.BlockCopy(MAGIC3, 0, header, 0, 5);
            Buffer.BlockCopy(salt, 0, header, 5, 16);
            Buffer.BlockCopy(iv1, 0, header, 21, 12);
            Buffer.BlockCopy(iv2, 0, header, 33, 12);

            var d = Drift(plaintext, keys.Drift1);
            var c1 = AesGcmEncrypt(keys.Aes1, iv1, d, header);
            var c1d = Drift(c1, keys.Drift2);
            var c2 = AesGcmEncrypt(keys.Aes2, iv2, c1d, header);

            var outB = new byte[45 + c2.Length];
            Buffer.BlockCopy(header, 0, outB, 0, 45);
            Buffer.BlockCopy(c2, 0, outB, 45, c2.Length);
            return outB;
        }

        public static byte[] UnsealBytes(TideKeys keys, byte[] sealedData)
        {
            if (sealedData.Length < 77) throw new CryptographicException("too short");
            if (sealedData[0] != (byte)'T' || sealedData[1] != (byte)'I' || sealedData[2] != (byte)'D' ||
                sealedData[3] != (byte)'E' || sealedData[4] != (byte)'3')
                throw new CryptographicException("bad magic");

            var iv1 = new byte[12]; var iv2 = new byte[12];
            Buffer.BlockCopy(sealedData, 21, iv1, 0, 12);
            Buffer.BlockCopy(sealedData, 33, iv2, 0, 12);
            var header = new byte[45];
            Buffer.BlockCopy(sealedData, 0, header, 0, 45);
            var c2 = new byte[sealedData.Length - 45];
            Buffer.BlockCopy(sealedData, 45, c2, 0, c2.Length);

            var c1d = AesGcmDecrypt(keys.Aes2, iv2, c2, header);
            var c1 = Undrift(c1d, keys.Drift2);
            var d = AesGcmDecrypt(keys.Aes1, iv1, c1, header);
            return Undrift(d, keys.Drift1);
        }
    }
}
