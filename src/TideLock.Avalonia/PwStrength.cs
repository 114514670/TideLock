using System;
using System.Linq;

namespace TideLock
{
    // 密码强度评估：长度 + 字符类别 + 常见弱口令 + 连续/重复模式。
    internal static class PwStrength
    {
        // 常见弱口令（小写比较）；命中直接判弱，无论长度。
        static readonly string[] WeakList =
        {
            "123456", "12345678", "123456789", "1234567890", "password", "passwd", "qwerty",
            "abc123", "111111", "000000", "666666", "888888", "a123456", "admin", "iloveyou",
            "1q2w3e", "qwertyuiop", "asdfgh", "zxcvbnm", "qazwsx", "147258", "5201314"
        };

        public static string Assess(string pw)
        {
            if (string.IsNullOrEmpty(pw)) return "";
            if (pw.Length < 4) return "太短：至少 4 位";

            var lower = pw.ToLowerInvariant();
            if (WeakList.Any(w => lower == w || lower.StartsWith(w) && lower.Length - w.Length <= 2))
                return "强度：弱（常见弱口令）";
            if (IsRepeating(pw) || IsSequential(pw))
                return "强度：弱（重复或连续字符）";

            int classes = 0;
            if (pw.Any(char.IsLower)) classes++;
            if (pw.Any(char.IsUpper)) classes++;
            if (pw.Any(char.IsDigit)) classes++;
            if (pw.Any(c => !char.IsLetterOrDigit(c))) classes++;

            int score = (pw.Length >= 8 ? 1 : 0) + (pw.Length >= 12 ? 1 : 0) +
                        (pw.Length >= 16 ? 1 : 0) + (classes >= 2 ? 1 : 0) + (classes >= 3 ? 1 : 0);
            return score <= 2 ? "强度：弱" : score <= 4 ? "强度：中" : "强度：强";
        }

        static bool IsRepeating(string s)
        {
            if (s.Length < 4) return false;
            char c = s[0];
            for (int i = 1; i < s.Length; i++) if (s[i] != c) return false;
            return true;
        }

        static bool IsSequential(string s)
        {
            if (s.Length < 5) return false;
            bool up = true, down = true;
            for (int i = 1; i < s.Length; i++)
            {
                int d = s[i] - s[i - 1];
                if (d != 1) up = false;
                if (d != -1) down = false;
            }
            return up || down;   // 如 abcd / 4321 / 12345
        }
    }
}
