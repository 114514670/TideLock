using System;
using System.Linq;

namespace TideLock
{
    // 密码强度（简版 zxcvbn 思路：长度 + 字符类别）
    internal static class PwStrength
    {
        public static string Assess(string pw)
        {
            if (string.IsNullOrEmpty(pw)) return "";
            int classes = 0;
            if (pw.Any(char.IsLower)) classes++;
            if (pw.Any(char.IsUpper)) classes++;
            if (pw.Any(char.IsDigit)) classes++;
            if (pw.Any(c => !char.IsLetterOrDigit(c))) classes++;
            int score = (pw.Length >= 8 ? 1 : 0) + (pw.Length >= 12 ? 1 : 0) + (pw.Length >= 16 ? 1 : 0) + (classes >= 2 ? 1 : 0) + (classes >= 3 ? 1 : 0);
            if (pw.Length < 4) return "太短：至少 4 位";
            return score <= 2 ? "强度：弱" : score <= 4 ? "强度：中" : "强度：强";
        }
    }
}
