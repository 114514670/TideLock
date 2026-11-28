// ============================================================
//  TideVault —— 潮汐文件封印（TLF 格式）
//  外层 envelope: TLF1 | ver | r3 | origLen(8) | nameLen(2) | name
//  内层: 完整潮汐密文（TIDE3 头 + 双AES-GCM + 双潮汐扩散）
//  密码正确性由 AES-GCM tag 保证，无需存储任何密码哈希。
// ============================================================
using System;
using System.IO;

namespace TideLock
{
    public static class TideVault
    {
        public const string VaultExt = ".tidevault";
        public const long MaxSealBytes = 512L * 1024 * 1024;   // 512MB 上限（全缓冲加密需要）

        static readonly byte[] MagicTlf = { (byte)'T', (byte)'L', (byte)'F', (byte)'1' };

        public static byte[] BuildVault(TideKeys keys, byte[] plain, string originalName, byte[] iv1, byte[] iv2)
        {
            if (plain == null || plain.Length == 0) throw new InvalidOperationException("空文件无法封印");
            if (plain.Length > MaxSealBytes) throw new InvalidOperationException("文件过大（上限 512MB）");

            var nameBytes = System.Text.Encoding.UTF8.GetBytes(originalName ?? "");
            if (nameBytes.Length > 1024) throw new InvalidOperationException("文件名过长");

            var seal = TideCore.SealBytes(keys, plain, iv1, iv2, TideCore.SiteSalt);

            using var ms = new MemoryStream(24 + nameBytes.Length + seal.Length);
            ms.Write(MagicTlf, 0, 4);
            ms.WriteByte(1); ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(0);   // ver + reserved
            ms.Write(BitConverter.GetBytes((long)plain.Length), 0, 8);
            ms.Write(BitConverter.GetBytes((short)nameBytes.Length), 0, 2);
            ms.Write(nameBytes, 0, nameBytes.Length);
            ms.Write(seal, 0, seal.Length);
            return ms.ToArray();
        }

        public sealed class VaultInfo
        {
            public byte[] PlainBytes;
            public string OriginalName;
        }

        public static VaultInfo OpenVault(TideKeys keys, byte[] vault)
        {
            if (vault == null || vault.Length < 24 + 61) throw new InvalidOperationException("封印文件损坏（过短）");
            if (vault[0] != 'T' || vault[1] != 'L' || vault[2] != 'F' || vault[3] != '1')
                throw new InvalidOperationException("不是有效的潮汐封印文件");
            if (vault[4] != 1) throw new InvalidOperationException("封印版本不支持");

            long origLen = BitConverter.ToInt64(vault, 8);
            int nameLen = BitConverter.ToInt16(vault, 16);
            if (nameLen < 0 || 18 + nameLen + 61 > vault.Length) throw new InvalidOperationException("封印文件损坏（名称）");
            string name = System.Text.Encoding.UTF8.GetString(vault, 18, nameLen);

            int sealLen = vault.Length - (18 + nameLen);
            if (sealLen < 61) throw new InvalidOperationException("封印文件损坏（密文）");
            var seal = new byte[sealLen];
            Buffer.BlockCopy(vault, 18 + nameLen, seal, 0, sealLen);

            var plain = TideCore.UnsealBytes(keys, seal);   // 密码错 → CryptographicException
            if (plain.Length != origLen) throw new InvalidOperationException("封印文件损坏（长度不符）");
            return new VaultInfo { PlainBytes = plain, OriginalName = name };
        }

        // 尝试验证密码（不落盘），true = 正确
        public static bool TryVerify(TideKeys keys, byte[] vault)
        {
            try { OpenVault(keys, vault); return true; }
            catch (System.Security.Cryptography.CryptographicException) { return false; }
            catch (InvalidOperationException) { return false; }
        }
    }
}
