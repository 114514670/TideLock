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
        public string IconPath { get; set; }       // 上锁时保存的原图标（PNG，可空）
        public string Hint { get; set; }            // 应用密码提示（副本，看门读 sidecar）
        public long LockedAt { get; set; }

        // ---- 篡改检测基线（上锁/内部重封时更新）----
        public long VaultSize { get; set; }
        public long VaultStamp { get; set; }
        public string VaultQuick { get; set; }
        public string StubHash { get; set; }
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
            // JSON 非法（如路径含非法字符）必须在加密前暴露，否则加密后永远打不开
            string json;
            try { json = JsonSerializer.Serialize(db, new JsonSerializerOptions { WriteIndented = false }); }
            catch (Exception e) { throw new InvalidOperationException("锁定数据库序列化失败：" + e.Message); }
            var keys = TideCore.LockKeys(masterPassword);
            var iv1 = RandomNumberGenerator.GetBytes(12);
            var iv2 = RandomNumberGenerator.GetBytes(12);
            var seal = TideCore.SealBytes(keys, Encoding.UTF8.GetBytes(json), iv1, iv2, TideCore.SiteSalt);
            WriteAtomic(StorePath, seal);
        }

        // 原子写入：先写临时文件再替换，断电/被杀不会留下半个文件
        static readonly object _ioLock = new object();
        public static void WriteAtomic(string path, byte[] data)
        {
            lock (_ioLock)
            {
                var tmp = path + ".tmp";
                File.WriteAllBytes(tmp, data);
                // 覆盖式原子移动：避免「先删后移」中途失败导致数据库丢失。
                // File.Move(src,dst,overwrite) 在 .NET Core 3.0+ 为单次原子系统调用。
                try { File.Move(tmp, path, true); }
                catch (PlatformNotSupportedException) { File.Copy(tmp, path, true); File.Delete(tmp); }
            }
        }

        // ---- 读取并验证主密码；密码错返回 null ----
        public static LockDb Open(string masterPassword)
        {
            if (!Exists) return null;
            byte[] seal;
            try { seal = File.ReadAllBytes(StorePath); }
            catch (Exception e) { throw new InvalidOperationException("无法读取锁定数据库：" + e.Message); }
            try
            {
                var plain = TideCore.UnsealBytes(TideCore.LockKeys(masterPassword), seal);
                var db = JsonSerializer.Deserialize<LockDb>(plain);
                if (db == null || db.Apps == null) throw new JsonException("结构不完整");
                return db;
            }
            catch (CryptographicException) { return null; }   // 密码错（GCM tag 不符）
            catch (Exception e) { throw new InvalidOperationException("锁定数据库文件已损坏（不是密码问题）：" + e.Message); }
        }

        // ---- 主密码校验块（首次设置/修改时写入，不动库本体）----
        public static void WriteCheck(string masterPassword)
        {
            Directory.CreateDirectory(DataDir);
            var keys = TideCore.LockKeys(masterPassword);
            var iv1 = RandomNumberGenerator.GetBytes(12);
            var iv2 = RandomNumberGenerator.GetBytes(12);
            var seal = TideCore.SealBytes(keys, CheckMagic, iv1, iv2, TideCore.SiteSalt);
            WriteAtomic(Path.Combine(DataDir, "check.tide"), seal);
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
