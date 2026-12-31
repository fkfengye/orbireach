using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;
using System.Collections.Generic;

internal static class LabFaultFixture
{
    private static string Digest(byte[] bytes)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }

    // 独立测试程序：仅读取 disposable fixture 的公开文件，不生成密钥、证书或连接网络。
    private static int Main(string[] args)
    {
        if (args.Length != 3) return 2;
        string mode = args[0];
        var json = new JavaScriptSerializer { MaxJsonLength = 16384, RecursionLimit = 8 };
        var begin = json.Deserialize<Dictionary<string, object>>(Console.ReadLine());
        string digest = Digest(Convert.FromBase64String((string)begin["csr"]));
        if (mode == "stall-proposal")
        {
            Thread.Sleep(15000);
            return 2;
        }
        if (mode == "oversized")
        {
            Console.WriteLine(new string('x', 16385));
            Console.Out.Flush();
            Thread.Sleep(15000);
            return 2;
        }
        if (mode != "late-exit") return 2;
        for (int i = 0; i < 512; i++)
            Console.Error.WriteLine("private-fixture-marker:" + new string('x', 512));
        Console.Error.Flush();
        string id = new string('1', 32);
        Console.WriteLine(json.Serialize(new { type = "proposal", mode = "local-lab", id = id,
            requestDigest = digest, identityFingerprint = args[1], expires = DateTimeOffset.UtcNow.AddSeconds(60).ToString("o") }));
        Console.Out.Flush();
        var decision = json.Deserialize<Dictionary<string, object>>(Console.ReadLine());
        if (!(bool)decision["approve"] || (string)decision["id"] != id
            || (string)decision["requestDigest"] != digest || (string)decision["identityFingerprint"] != args[1]) return 2;
        byte[] certificate = File.ReadAllBytes(args[2]);
        Console.WriteLine(json.Serialize(new { type = "issued", mode = "local-lab",
            certificate = Convert.ToBase64String(certificate), certificateId = Digest(certificate),
            requestDigest = digest, identityFingerprint = args[1] }));
        Console.Out.Flush();
        // 模拟有效回复但不及时退出；即使测试异常也会自行结束。
        Thread.Sleep(15000);
        return 0;
    }
}
