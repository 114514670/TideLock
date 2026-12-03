// ============================================================
//  LockStore —— 锁定数据库（潮汐加密的 JSON，主密码封印）
//  存放: %LocalAppData%\TideLock\store.tide
//  内容: { masterHint?, apps: [{path, name, lockedAt}] }
//  不存任何密码或哈希 —— 主密码正确性 = 解密成功。
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TideLock
{
    public class LockEntry
    {
        public string ExePath { get; set; }        // stub 所在位置（原 exe 路径）
        public string Name { get; set; }           // 显示名
        public string IconPath { get; set; }       // 备用图标（可空）
        public long LockedAt { get; set; }
    }

    public class LockDb
    {
        public List<LockEntry> Apps { get; set; } = new List<LockEntry>();
        public string Hint { get; set; }            // 主密码提示（明文存 JSON 内，整个文件加密）
    }

    public static class LockStore
    {
        public static readonly string DataDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TideLock");
        public static string StorePath => Path.Combine(DataDir, "store.tide");

        static readonly byte[] CheckMagic = Encoding.ASCII.GetBytes("TIDELOCK-CHECK");

        public static bool Exists => File.Exists(StorePath);

        // ---- 初始化/重置主密码 ----
        public static void Initialize(string masterPassword, LockDb db, string hint)
        {
            Directory.CreateDirectory(DataDir);
            db.Hint = hint;
            Save(masterPassword, db);
        }

        // ---- 保存（重新封印整个库）----
        public static void Save(string masterPassword, LockDb db)
        {
            var json = JsonSerializer.Serialize(db, new JsonSerializerOptions { WriteIndented = false });
            var keys = TideCore.LockKeys(masterPassword);
            var iv1 = RandomNumberGenerator.GetBytes(12);
            var iv2 = RandomNumberGenerator.GetBytes(12);
            var seal = TideCore.SealBytes(keys, Encoding.UTF8.GetBytes(json), iv1, iv2, TideCore.SiteSalt);
            File.WriteAllBytes(StorePath, seal);
        }

        // ---- 读取并验证主密码；密码错返回 null ----
        public static LockDb Open(string masterPassword)
        {
            if (!Exists) return null;
            byte[] seal;
            try { seal = File.ReadAllBytes(StorePath); } catch { return null; }
            try
            {
                var plain = TideCore.UnsealBytes(TideCore.LockKeys(masterPassword), seal);
                return JsonSerializer.Deserialize<LockDb>(plain);
            }
            catch (CryptographicException) { return null; }   // 密码错（GCM tag 不符）
            catch { return null; }
        }

        // ---- 主密码校验块（首次设置/修改时写入，不动库本体）----
        public static void WriteCheck(string masterPassword)
        {
            Directory.CreateDirectory(DataDir);
            var keys = TideCore.LockKeys(masterPassword);
            var iv1 = RandomNumberGenerator.GetBytes(12);
            var iv2 = RandomNumberGenerator.GetBytes(12);
            var seal = TideCore.SealBytes(keys, CheckMagic, iv1, iv2, TideCore.SiteSalt);
            File.WriteAllBytes(Path.Combine(DataDir, "check.tide"), seal);
        }

        public static bool VerifyCheck(string masterPassword)
        {
            var p = Path.Combine(DataDir, "check.tide");
            if (!File.Exists(p)) return false;
            try
            {
                var plain = TideCore.UnsealBytes(TideCore.LockKeys(masterPassword), File.ReadAllBytes(p));
                return Encoding.ASCII.GetString(plain) == "TIDELOCK-CHECK";
            }
            catch { return false; }
        }
    }
}
