// C# 侧交叉验证：读 vector.json，跑 TideCore，输出 verify_out_cs.json
// 与 node verify.js 的 verify_out.json 逐字段对比
using System;
using System.IO;
using System.Text;
using System.Text.Json;
using TideLock;

class TideVerify
{
    static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
    static byte[] Unhex(string s)
    {
        var o = new byte[s.Length / 2];
        for (int i = 0; i < o.Length; i++) o[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
        return o;
    }

    static void Main(string[] args)
    {
        var v = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;

        var salt = Unhex(v.GetProperty("saltHex").GetString());
        var iv1 = Unhex(v.GetProperty("iv1Hex").GetString());
        var iv2 = Unhex(v.GetProperty("iv2Hex").GetString());
        var plain = Convert.FromBase64String(v.GetProperty("plainB64").GetString());
        var plainText = v.TryGetProperty("plainText", out var pt) ? pt.GetString() : null;

        var keys = TideCore.SubKeys(v.GetProperty("password").GetString(), salt);

        // drift 独立验证
        var dOut = TideCore.Drift(plain, keys.Drift1);

        // 完整封印（与 JS 同构：明文用 UTF8 文本）
        var textBytes = Encoding.UTF8.GetBytes(plainText ?? Encoding.UTF8.GetString(plain));
        var seal = TideCore.SealBytes(keys, textBytes, iv1, iv2, salt);

        // 解封回验
        var rtBytes = TideCore.UnsealBytes(keys, seal);
        var rt = Encoding.UTF8.GetString(rtBytes);

        var outObj = new
        {
            aes1 = Hex(keys.Aes1),
            aes2 = Hex(keys.Aes2),
            drift1 = Hex(keys.Drift1),
            drift2 = Hex(keys.Drift2),
            driftOutHex = Hex(dOut),
            sealB64 = Convert.ToBase64String(seal),
            roundTripOk = rt == (plainText ?? Encoding.UTF8.GetString(plain))
        };
        File.WriteAllText("verify_out_cs.json", JsonSerializer.Serialize(outObj, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("C# side done. roundTripOk=" + outObj.roundTripOk);
    }
}
