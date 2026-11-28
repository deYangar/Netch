// mihomo 内核配置生成验证工具：对每种协议 × 每种会落到 mihomo 的特性生成配置，
// 供 mihomo -t 校验字段合法性（-t 显式 -d 钉目录、每条 15 秒超时——探针纪律：
// mihomo 没有 version 子命令，-t 遇 GEOIP/GEOSITE 内联写法会联网，配置必须避开）。
// 用法：dotnet run --project MihomoConfigVerifier -c Release --no-build -- <输出目录> <mihomo.exe 路径>
using System.Diagnostics;
using System.Text.Json;
using Netch;
using Netch.Controllers;
using Netch.Models;
using Netch.Models.Modes;
using Netch.Servers;
using Netch.Servers.Mihomo;

var outDir = args.Length > 0 ? args[0] : "verify_out_mihomo";
Directory.CreateDirectory(outDir);

Global.Settings.V2RayConfig.AllowInsecure = false;
Global.Settings.V2RayConfig.UseMux = false;

outDir = Path.GetFullPath(outDir);
var mihomoPath = args.Length > 1 ? Path.GetFullPath(args[1]) : null;

// Guard 以 CWD 解析 bin\mihomo.exe；对齐到程序目录（与 XrayConfigVerifier 同坑，CI 首跑实证）
Environment.CurrentDirectory = AppContext.BaseDirectory;

if (mihomoPath != null)
{
    var binDir = Path.Combine(AppContext.BaseDirectory, "bin");
    Directory.CreateDirectory(binDir);
    File.Copy(mihomoPath, Path.Combine(binDir, "mihomo.exe"), true);
}

var failed = new List<string>();

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {name} {detail}");
    if (!ok)
        failed.Add(name);
}

// ── 生成样例：协议 × 特性（占位值；server 用 203.0.113.x 文档保留地址，UUID 全零）──
var samples = new Dictionary<string, Server>
{
    // SS：常规 / obfs 插件 / v2ray-plugin 插件
    ["ss-plain"] = new ShadowsocksServer
    {
        Hostname = "localhost", Port = 8388,
        EncryptMethod = "aes-256-gcm", Password = "pw"
    },
    ["ss-obfs"] = new ShadowsocksServer
    {
        Hostname = "localhost", Port = 8388,
        EncryptMethod = "aes-256-gcm", Password = "pw",
        Plugin = "obfs-local", PluginOption = "obfs=http;obfs-host=cdn.example.com"
    },
    ["ss-v2ray-plugin"] = new ShadowsocksServer
    {
        Hostname = "localhost", Port = 8388,
        EncryptMethod = "aes-256-gcm", Password = "pw",
        Plugin = "v2ray-plugin", PluginOption = "mode=websocket;tls;host=cdn.example.com;path=/wss"
    },
    // SSR（拍板 Q2 恢复，经 mihomo）
    ["ssr"] = new ShadowsocksRServer
    {
        Hostname = "localhost", Port = 8388,
        EncryptMethod = "aes-256-cfb", Password = "pw",
        Protocol = "origin", ProtocolParam = "",
        OBFS = "plain", OBFSParam = ""
    },
    // VMess：tcp+tls / ws / grpc / mkcp
    ["vmess-tcp-tls"] = new VMessServer
    {
        Hostname = "localhost", Port = 443,
        UserID = "00000000-0000-0000-0000-000000000000", TransferProtocol = "tcp",
        TLSSecureType = "tls", ServerName = "sni.example.com"
    },
    ["vmess-ws"] = new VMessServer
    {
        Hostname = "localhost", Port = 443,
        UserID = "00000000-0000-0000-0000-000000000000", TransferProtocol = "ws",
        TLSSecureType = "tls", ServerName = "sni.example.com", Path = "/wss", Host = "cdn.example.com"
    },
    ["vmess-grpc"] = new VMessServer
    {
        Hostname = "localhost", Port = 443,
        UserID = "00000000-0000-0000-0000-000000000000", TransferProtocol = "grpc",
        TLSSecureType = "tls", ServerName = "sni.example.com", Path = "grpc-svc"
    },
    ["vmess-kcp"] = new VMessServer
    {
        Hostname = "localhost", Port = 443,
        UserID = "00000000-0000-0000-0000-000000000000", TransferProtocol = "kcp"
    },
    // VLESS：tcp+tls / reality / ws / xhttp 简化形态
    ["vless-tcp-tls"] = new VLESSServer
    {
        Hostname = "localhost", Port = 443,
        UserID = "00000000-0000-0000-0000-000000000000", TransferProtocol = "tcp",
        TLSSecureType = "tls", ServerName = "sni.example.com"
    },
    ["vless-reality"] = new VLESSServer
    {
        Hostname = "localhost", Port = 443,
        UserID = "00000000-0000-0000-0000-000000000000", TransferProtocol = "tcp",
        TLSSecureType = "reality", RealityPublicKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", RealityShortId = "ab",
        Fingerprint = "chrome"
    },
    ["vless-ws"] = new VLESSServer
    {
        Hostname = "localhost", Port = 443,
        UserID = "00000000-0000-0000-0000-000000000000", TransferProtocol = "ws",
        TLSSecureType = "tls", ServerName = "sni.example.com", Path = "/wss", Host = "cdn.example.com"
    },
    ["vless-xhttp-simple"] = new VLESSServer
    {
        Hostname = "localhost", Port = 443,
        UserID = "00000000-0000-0000-0000-000000000000", TransferProtocol = "xhttp",
        FakeType = "auto", TLSSecureType = "tls", ServerName = "sni.example.com", Path = "/xh"
    },
    // Trojan：tls / 明文（明文路由 sing-box，mihomo 生成器仍要能表达 required=false 场景——不，明文走 sing-box，
    // 这里测的是 mihomo 表内 Trojan tls + Host=SNI 语义）
    ["trojan-tls"] = new TrojanServer
    {
        Hostname = "localhost", Port = 443,
        Password = "pw", TLSSecureType = "tls", Host = "sni.example.com"
    },
    ["trojan-plain"] = new TrojanServer
    {
        Hostname = "localhost", Port = 443,
        Password = "pw", TLSSecureType = "none"
    },
    // Hysteria2：常规 / salamander
    ["hy2"] = new Hysteria2Server
    {
        Hostname = "localhost", Port = 443,
        Password = "pw", Host = "sni.example.com", UpMbps = 100, DownMbps = 200
    },
    ["hy2-obfs"] = new Hysteria2Server
    {
        Hostname = "localhost", Port = 443,
        Password = "pw", Host = "sni.example.com", ObfsPassword = "obfspw"
    },
    ["tuic"] = new TUICServer
    {
        Hostname = "localhost", Port = 443,
        Uuid = "00000000-0000-0000-0000-000000000000", Password = "pw", Host = "sni.example.com",
        CongestionControl = "bbr", UdpRelayMode = "native", Alpn = "h3"
    },
    ["anytls"] = new AnytlsServer
    {
        Hostname = "localhost", Port = 443,
        Password = "pw", Host = "sni.example.com"
    },
    ["socks5"] = new Socks5Server
    {
        Hostname = "localhost", Port = 1080,
        Username = "user", Password = "pw"
    },
    ["ssh"] = new SSHServer
    {
        Hostname = "localhost", Port = 22,
        User = "root", Password = "pw"
    },
    ["wireguard"] = new WireGuardServer
    {
        Hostname = "localhost", Port = 51820,
        LocalAddresses = "172.16.0.2",
        PrivateKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
        PeerPublicKey = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB="
    }
};

// ── 生成 + mihomo -t 校验 ──
foreach (var (name, server) in samples)
{
    try
    {
        var upstream = server.Hostname == "localhost" ? "203.0.113.10" : server.Hostname;
        var config = MihomoConfig.Build(server, upstream, "127.0.0.1", 39100, 39101);
        var json = Path.Combine(outDir, $"{name}.json");
        await File.WriteAllTextAsync(json, JsonSerializer.Serialize(config, new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        }));
        await CheckMihomo($"mihomo -t {name}", json);
    }
    catch (MessageException e)
    {
        Check($"mihomo -t {name}", false, e.Message);
    }
}

async Task CheckMihomo(string name, string json)
{
    var homeDir = Path.Combine(outDir, "home");
    Directory.CreateDirectory(homeDir);
    var process = Process.Start(new ProcessStartInfo(
        mihomoPath ?? Path.Combine(AppContext.BaseDirectory, "bin", "mihomo.exe"),
        $"-t -d \"{homeDir}\" -f \"{json}\"")
    {
        CreateNoWindow = true,
        WindowStyle = ProcessWindowStyle.Hidden,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false
    })!;
    var stdout = process.StandardOutput.ReadToEndAsync();
    var error = process.StandardError.ReadToEndAsync();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    try
    {
        await process.WaitForExitAsync(timeout.Token);
        var output = await stdout + await error;
        Check(name, process.ExitCode == 0, process.ExitCode == 0 ? "" : output.Trim());
    }
    catch (OperationCanceledException)
    {
        if (!process.HasExited)
            process.Kill();
        Check(name, false, "timeout (mihomo -t must stay offline; config likely pulls geodata)");
    }
}

// ── 「不支持即抛」分支（E1：-t 对未知字段放行，边界必须由生成器把守）──
void CheckRejected(string name, Server server)
{
    try
    {
        MihomoConfig.BuildProxy(server, "203.0.113.10");
        Check($"reject {name}", false, "no exception");
    }
    catch (MessageException)
    {
        Check($"reject {name}", true);
    }
}

CheckRejected("tcp+http camouflage", new VMessServer { TransferProtocol = "tcp", FakeType = "http", UserID = "00000000-0000-0000-0000-000000000000" });
CheckRejected("v2ray mux on", new VMessServer { UseMux = true, TransferProtocol = "ws", UserID = "00000000-0000-0000-0000-000000000000" });
CheckRejected("vless reality missing pbk", new VLESSServer { TLSSecureType = "reality", UserID = "00000000-0000-0000-0000-000000000000" });
CheckRejected("vless flow vision on reality requires pbk", new VLESSServer { TLSSecureType = "reality", Flow = "xtls-rprx-vision", UserID = "00000000-0000-0000-0000-000000000000" });
CheckRejected("unsupported transport quic", new VMessServer { TransferProtocol = "quic", TLSSecureType = "none", UserID = "00000000-0000-0000-0000-000000000000" });
CheckRejected("ss unknown plugin", new ShadowsocksServer { Plugin = "unknown-plugin", PluginOption = "mode=x" });
CheckRejected("ss v2ray-plugin certRaw", new ShadowsocksServer { Plugin = "v2ray-plugin", PluginOption = "mode=websocket;certRaw=abc" });
CheckRejected("vmess missing uuid", new VMessServer { TransferProtocol = "tcp" });
CheckRejected("wireguard missing address", new WireGuardServer { LocalAddresses = "" });
CheckRejected("wireguard invalid address", new WireGuardServer { LocalAddresses = "not-an-ip" });
CheckRejected("xhttp on vmess (vless only)", new VMessServer { TransferProtocol = "xhttp", UserID = "00000000-0000-0000-0000-000000000000" });

// ── 分组多节点（阶段 4）：select + url-test lazy（实测 E8 形态；P2 探针参数）──
try
{
    var members = new List<Server>();
    for (var i = 0; i < 24; i++)
    {
        members.Add(new ShadowsocksServer
        {
            Hostname = "localhost", Port = (ushort)(9000 + i),
            Group = "g", EncryptMethod = "aes-256-gcm", Password = "pw",
            Plugin = "obfs-local", PluginOption = "obfs=http;obfs-host=cdn.example.com"
        });
    }

    var primary = members[0];
    var resolved = members.ToDictionary(m => m, _ => "203.0.113.10");
    var (multiConfig, tagMap) = MihomoConfig.BuildMulti(members, primary, "127.0.0.1", 39103, 39104, resolved);
    Check("buildmulti tagmap covers members", tagMap.Count == members.Count, $"tagMap={tagMap.Count}");
    var multiJson = Path.Combine(outDir, "group-multi.json");
    await File.WriteAllTextAsync(multiJson, JsonSerializer.Serialize(multiConfig, new JsonSerializerOptions
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    }));
    await CheckMihomo("mihomo -t group-multi", multiJson);
}
catch (MessageException e)
{
    Check("mihomo -t group-multi", false, e.Message);
}

// ── DNS 数据面（阶段 5）：四策略形态断言 + mihomo -t（附录 B.1 #27/#71/#72/#85/#86 实测形态）──
{
    var dnsServer = new ShadowsocksServer { Hostname = "localhost", Port = 8388, EncryptMethod = "aes-256-gcm", Password = "pw" };
    // Auto 策略依赖 geosite-cn 快照，Verifying 工作目录无 bin 快照时退化为纯远程形态（与内核侧行为一致）
    foreach (var (policy, expect) in new (string, string)[]
             {
                 ("Auto", "nameserver-policy"),
                 ("ProxyAll", "remote-only"),
                 ("DirectAll", "china-only"),
                 ("Custom", "custom-udp")
             })
    {
        var dnsPolicy = new Netch.Models.DnsConfig
        {
            Policy = policy,
            ChinaDns = "223.5.5.5",
            RemoteDns = policy == "Custom" ? "udp://8.8.8.8:53" : "1.1.1.1"
        };
        var cfg = MihomoConfig.Build(dnsServer, "203.0.113.10", "127.0.0.1", 39105, 39106, dnsPolicy, 39531);
        var dns = (Dictionary<string, object?>)cfg["dns"]!;
        var nameservers = (string[])dns["nameserver"]!;

        switch (expect)
        {
            case "nameserver-policy":
                Check($"dns {policy} has policy", dns.ContainsKey("nameserver-policy") &&
                    dns.ContainsKey("default-nameserver") && dns.ContainsKey("proxy-server-nameserver"),
                    string.Join(",", nameservers));
                break;
            case "remote-only":
                Check($"dns {policy} remote only", !dns.ContainsKey("nameserver-policy") &&
                    nameservers.All(n => n.Contains("/dns-query") || n.Contains("#proxy")), string.Join(",", nameservers));
                break;
            case "china-only":
                Check($"dns {policy} china only", !dns.ContainsKey("nameserver-policy") &&
                    nameservers.All(n => n.StartsWith("udp://223.5.5.5")), string.Join(",", nameservers));
                break;
            case "custom-udp":
                Check($"dns {policy} custom udp proxied", !dns.ContainsKey("nameserver-policy") &&
                    nameservers.Single() == "udp://8.8.8.8:53#proxy", string.Join(",", nameservers));
                break;
        }

        var json = Path.Combine(outDir, $"dns-{policy.ToLowerInvariant()}.json");
        await File.WriteAllTextAsync(json, JsonSerializer.Serialize(cfg, new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        }));
        await CheckMihomo($"mihomo -t dns-{policy.ToLowerInvariant()}", json);
    }

    // FilterDNS 关闭：无 dns 段
    var plainCfg = MihomoConfig.Build(dnsServer, "203.0.113.10", "127.0.0.1", 39105, 39106, null, null);
    Check("dns off omits dns section", !plainCfg.ContainsKey("dns"));
}

// ── 路由规则（阶段 6）：每维度一条 + 多维度 AND + 三动作 + Protocol 抛错（方案 6.3）──
try
{
    var ruleServer = new ShadowsocksServer { Hostname = "localhost", Port = 8388, EncryptMethod = "aes-256-gcm", Password = "pw" };
    var rules = new List<RouteRule>
    {
        new() { DomainSuffix = new List<string> { "cn", "com.cn" }, Action = RouteRuleAction.Direct },
        new() { Domain = new List<string> { "example.org" }, Action = RouteRuleAction.Proxy },
        new() { DomainKeyword = new List<string> { "google" }, Action = RouteRuleAction.Proxy },
        new() { DomainRegex = new List<string> { @"^ads\." }, Action = RouteRuleAction.Block },
        new() { IpCidr = new List<string> { "10.0.0.0/8", "fd00::/8" }, Action = RouteRuleAction.Direct },
        new() { Port = new List<string> { "443", "1000:2000" }, Action = RouteRuleAction.Proxy },
        new() { DomainSuffix = new List<string> { "steamcontent.com" }, Port = new List<string> { "443" }, Action = RouteRuleAction.Direct },
        new() { RuleSet = new List<string> { "geosite-cn", "geoip-cn" }, Action = RouteRuleAction.Direct }
    };
    var ruleCfg = MihomoConfig.Build(ruleServer, "203.0.113.10", "127.0.0.1", 39107, 39108, null, null, rules);
    Check("rules geosite provider generated", ((Dictionary<string, object>)ruleCfg["rule-providers"]!).ContainsKey("geosite-cn"));
    Check("rules sniffer generated", ruleCfg.ContainsKey("sniffer"));
    Check("rules match tail", ((string[])ruleCfg["rules"]!).Last() == "MATCH,upstream"); // 单节点形态 target=upstream
    var ruleJson = Path.Combine(outDir, "rules-full.json");
    await File.WriteAllTextAsync(ruleJson, JsonSerializer.Serialize(ruleCfg, new JsonSerializerOptions
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    }));
    // geosite/geoip 的 .mrs 快照：从仓库 Other/rule-sets 拷进校验目录（file provider 相对 -d）
    var homeRuleSet = Path.Combine(outDir, "home", "rule-set");
    Directory.CreateDirectory(homeRuleSet);
    foreach (var mrs in new[] { "geosite-cn.mrs", "geoip-cn.mrs" })
    {
        var src = Path.Combine(Environment.CurrentDirectory, "..", "Other", "rule-sets", mrs);
        if (File.Exists(src))
            File.Copy(src, Path.Combine(homeRuleSet, mrs), true);
    }

    await CheckMihomo("mihomo -t rules-full", ruleJson);

    // Protocol 维度：翻译器抛（E5 防御）
    try
    {
        MihomoRuleTranslator.Translate(new List<RouteRule>
        {
            new() { Protocol = new List<string> { "tls" }, Action = RouteRuleAction.Direct }
        });
        Check("reject protocol dimension", false, "no exception");
    }
    catch (MessageException)
    {
        Check("reject protocol dimension", true);
    }
}
catch (MessageException e)
{
    Check("rules-full", false, e.Message);
}

// ── 批量测速形态（阶段 7 前置）：socks 入站 + users + IN-USER（实测 #26 形态）──
try
{
    var probeConfig = MihomoConfig.BuildBatchProbeConfig(
        new List<(string Tag, Dictionary<string, object?> Proxy)>
        {
            ("n0", MihomoConfig.BuildProxy(new ShadowsocksServer { Hostname = "localhost", Port = 8388, EncryptMethod = "aes-256-gcm", Password = "pw" }, "203.0.113.10", "n0")),
            ("n1", MihomoConfig.BuildProxy(new ShadowsocksServer { Hostname = "localhost", Port = 8389, EncryptMethod = "aes-256-gcm", Password = "pw" }, "203.0.113.11", "n1"))
        }, 39102, "probe-secret");
    var json = Path.Combine(outDir, "batch-probe.json");
    await File.WriteAllTextAsync(json, JsonSerializer.Serialize(probeConfig, new JsonSerializerOptions
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    }));
    await CheckMihomo("mihomo -t batch-probe", json);
}
catch (MessageException e)
{
    Check("mihomo -t batch-probe", false, e.Message);
}

Console.WriteLine(failed.Any() ? $"{failed.Count} FAILURES: {string.Join(", ", failed)}" : "ALL PASS");
return failed.Any() ? 1 : 0;
