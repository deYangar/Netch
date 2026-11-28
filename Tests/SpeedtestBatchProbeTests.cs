using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Netch.Models;
using Netch.Servers;
using Netch.Servers.Mihomo;
using Netch.Servers.Singbox;
using Netch.Servers.V2ray;

namespace Tests;

/// <summary>
///     三核批量测速观测配置形态（阶段 7，拍板 ⑥ 三核统一：主程序经 SOCKS5 计时）：
///     mihomo IN-USER（实测 #26）、sing-box auth_user（探针 2026-11-29）、Xray user 路由（探针同日）
/// </summary>
[TestClass]
public class SpeedtestBatchProbeTests
{
    private const ushort ProbePort = 39701;
    private const string Secret = "probe-secret";

    [TestMethod]
    public void MihomoBatchProbe_HasUsersAndInUserRules()
    {
        var entries = new List<(string Tag, Dictionary<string, object?> Proxy)>
        {
            ("n0", MihomoConfig.BuildProxy(new ShadowsocksServer { Hostname = "localhost", Port = 8388, EncryptMethod = "aes-256-gcm", Password = "pw" }, "203.0.113.10", "n0")),
            ("n1", MihomoConfig.BuildProxy(new ShadowsocksServer { Hostname = "localhost", Port = 8389, EncryptMethod = "aes-256-gcm", Password = "pw" }, "203.0.113.11", "n1"))
        };

        var config = MihomoConfig.BuildBatchProbeConfig(entries, ProbePort, Secret);

        var rules = ((object[])config["rules"]!).Cast<string>().ToArray();
        Assert.AreEqual(2, rules.Count(r => r.StartsWith("IN-USER,")), "IN-USER 规则每节点一条");
        Assert.AreEqual("MATCH,REJECT", rules.Last(), "兜底 REJECT");
        StringAssert.Contains(rules[0], "IN-USER,n0,n0", "用户名直达对应出站");
    }

    [TestMethod]
    public void SingboxBatchProbe_HasAuthUserRules()
    {
        var config = new Dictionary<string, object?>
        {
            ["outbound-0"] = true
        };

        var entries = new List<(string Tag, Dictionary<string, object?> Outbound)>
        {
            ("n0", new Dictionary<string, object?> { ["type"] = "socks", ["tag"] = "n0", ["server"] = "203.0.113.10", ["server_port"] = 1080 }),
            ("n1", new Dictionary<string, object?> { ["type"] = "socks", ["tag"] = "n1", ["server"] = "203.0.113.11", ["server_port"] = 1080 })
        };

        var probe = SingboxBatchProbe.BuildBatchProbeConfig(entries, ProbePort, Secret);
        var inbounds = (IEnumerable<object?>)probe["inbounds"]!;
        var inbound = inbounds.Cast<Dictionary<string, object?>>().Single();
        Assert.AreEqual("probe-in", inbound["tag"]);

        var route = (Dictionary<string, object?>)probe["route"]!;
        var rules = ((object[])route["rules"]!).Cast<Dictionary<string, object?>>().ToList();
        Assert.AreEqual(3, rules.Count, "两条 auth_user 直达 + 兜底 block");
        StringAssert.Contains(System.Text.Json.JsonSerializer.Serialize(rules[0]), "auth_user");
    }

    [TestMethod]
    public void XrayBatchProbe_HasUserRoutingRules()
    {
        var entries = new List<(string Tag, Dictionary<string, object?> Outbound)>
        {
            ("n0", new Dictionary<string, object?> { ["tag"] = "n0", ["protocol"] = "freedom" }),
            ("n1", new Dictionary<string, object?> { ["tag"] = "n1", ["protocol"] = "freedom" })
        };

        var probe = XrayBatchProbe.BuildBatchProbeConfig(entries, ProbePort, Secret);
        var routing = (Dictionary<string, object?>)probe["routing"]!;
        var rules = ((object[])routing["rules"]!).Cast<Dictionary<string, object?>>().ToList();
        Assert.AreEqual(3, rules.Count);
        var first = System.Text.Json.JsonSerializer.Serialize(rules[0]);
        StringAssert.Contains(first, "\"user\"");
        StringAssert.Contains(first, "n0");
    }
}
