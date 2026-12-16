// ============================================================
//  SecurityAudit —— 主动安全体检
//  一次性校验所有受保护项的"外部可见状态"：
//    · 封印文件是否存在
//    · 封印指纹是否与登记基线一致（长度 + 首尾块哈希）
//    · EXE 看门程序是否在位、是否被替换
//    · 是否存在未处理的残留（.tidepending）
//  全部检查都不需要应用密码（密码零存储），因此可安全地在主线程外批量执行。
//  结果返回给 UI 以报告形式展示。
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;

namespace TideLock
{
    public static class SecurityAudit
    {
        public sealed class Finding
        {
            public string Name;
            public string Problem;
            public bool Severe;   // true = 需要立刻处理
        }

        public sealed class Report
        {
            public int Total;
            public int Healthy;
            public readonly List<Finding> Findings = new List<Finding>();
        }

        /// <summary>在后台线程调用；不弹窗、不改数据库，只返回报告。</summary>
        public static Report Run(LockDb db)
        {
            var rep = new Report();
            if (db == null || db.Apps == null) return rep;
            foreach (var e in db.Apps)
            {
                if (e == null || string.IsNullOrEmpty(e.ExePath)) continue;
                rep.Total++;
                var name = string.IsNullOrEmpty(e.Name) ? Path.GetFileName(e.ExePath) : e.Name;
                var vault = TideVault.ExistingVault(e.ExePath);

                if (vault == null)
                {
                    // 封印丢失：若原文件还在且非看门，说明处于解锁态（可重新上锁），否则是真丢失
                    bool originalAlive = File.Exists(e.ExePath) && !LockEngine.IsStubAt(e.ExePath);
                    rep.Findings.Add(new Finding
                    {
                        Name = name, Severe = !originalAlive,
                        Problem = originalAlive ? "封印不存在，文件处于解锁状态（可重新上锁）" : "封印文件丢失"
                    });
                    continue;
                }

                bool ok = true;
                // 指纹一致性（仅当已登记基线时）
                if (!string.IsNullOrEmpty(e.VaultQuick))
                {
                    var st = Integrity.Of(vault);
                    if (st == null) { rep.Findings.Add(new Finding { Name = name, Severe = true, Problem = "封印文件无法读取" }); continue; }
                    if (st.Size != e.VaultSize || st.Quick != e.VaultQuick)
                    {
                        rep.Findings.Add(new Finding { Name = name, Severe = true, Problem = "封印内容与登记指纹不符（可能被改动）" });
                        ok = false;
                    }
                }

                // EXE 看门在位 / 被替换
                if (LockEngine.IsExeKind(e.ExePath) && !string.IsNullOrEmpty(e.StubHash))
                {
                    var sh = LockEngine.StubHashOf(e.ExePath);
                    if (sh == null)
                    { rep.Findings.Add(new Finding { Name = name, Severe = true, Problem = "看门程序缺失" }); ok = false; }
                    else if (!sh.Equals(e.StubHash, StringComparison.OrdinalIgnoreCase))
                    { rep.Findings.Add(new Finding { Name = name, Severe = true, Problem = "看门程序被替换" }); ok = false; }
                }

                // 残留标记
                if (File.Exists(e.ExePath + LockEngine.PendingExt))
                { rep.Findings.Add(new Finding { Name = name, Severe = false, Problem = "存在未完成的解锁残留标记" }); ok = false; }

                if (ok) rep.Healthy++;
            }
            return rep;
        }

        public static string Format(Report rep)
        {
            if (rep.Total == 0) return "当前没有受保护的项目。";
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"共检查 {rep.Total} 项：正常 {rep.Healthy} 项，异常 {rep.Findings.Count} 项。");
            if (rep.Findings.Count == 0)
            {
                sb.AppendLine();
                sb.AppendLine("✓ 所有封印与看门程序状态正常。");
                return sb.ToString();
            }
            sb.AppendLine();
            foreach (var f in rep.Findings)
                sb.AppendLine($"{(f.Severe ? "⚠" : "·")} {f.Name}：{f.Problem}");
            return sb.ToString();
        }
    }
}
