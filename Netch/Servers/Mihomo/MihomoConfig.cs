using System.Net;
using System.Net.Sockets;
using System.Text.Json.Serialization;
using Netch.Localization;
using Netch.Models;
using Netch.Models.Modes;
using Netch.Utils;

namespace Netch.Servers.Mihomo;

/// <summary>
///     mihomo 配置生成（对齐上游 MihomoConfig，数据访问走我们的字段与阶段 1 访问器）。
///     mihomo 的 -t 对未知字段一律放行（实测 E1），所以每个 ConfigureXxx 对 mihomo
///     表达不了的输入必须主动抛，一条都不能省；错误文案指向出路（拍板 ⑤，不出现内部词）
/// </summary>
public static class MihomoConfig
{
    /// <summary>
    ///     基础配置：单节点 + mixed 入站（listener name 固定 "netch"，与 MihomoController.StartedKeywords
    ///     绑死，改名两边一起改）+ Clash API（连接观测/延迟/流量分账，实测 E4 兼容）
    /// </summary>
    public static Dictionary<string, object?> Build(Server server, string upstream, string listen, ushort port, ushort clashApiPort,
        DnsConfig? dnsPolicy = null, ushort? dnsListenPort = null, List<RouteRule>? rules = null)
    {
        var config = new Dictionary<string, object?>
        {
            ["log-level"] = "info",
            ["mode"] = "rule",
            ["ipv6"] = true,
            ["external-controller"] = $"127.0.0.1:{clashApiPort}",
            ["listeners"] = new[] { new { name = "netch", type = "mixed", listen, port = port.ToString(), udp = true } },
            ["proxies"] = new[] { BuildProxy(server, upstream) },
            ["rules"] = new[] { "MATCH,upstream" }
        };
        FillDns(config, dnsPolicy, dnsListenPort);
        FillRules(config, rules, "upstream");
        return config;
    }

    /// <summary>
    ///     路由规则段（阶段 6）：翻译 RE 规则 + sniffer（首条 action=sniff 的 sing-box 对应物，实测 #70 形态）。
    ///     规则为空不生成 sniffer 与 rule-providers
    /// </summary>
    public static void FillRules(Dictionary<string, object?> config, List<RouteRule>? rules, string proxyTarget)
    {
        if (rules is not { Count: > 0 })
            return;

        var (translated, providers, needSniffer) = MihomoRuleTranslator.Translate(rules, proxyTarget);
        if (needSniffer)
        {
            config["sniffer"] = new Dictionary<string, object>
            {
                ["enable"] = true,
                ["sniff"] = new Dictionary<string, object>
                {
                    ["TLS"] = new { ports = new object[] { 443, 8443 } },
                    ["HTTP"] = new { ports = new object[] { 80, "8080-8880" }, overrideDestination = false },
                    ["QUIC"] = new { ports = new object[] { 443, 8443 } }
                }
            };
        }

        if (providers.Count > 0)
            config["rule-providers"] = providers;

        config["rules"] = translated.ToArray();
    }

    /// <summary>
    ///     mihomo dns 段（阶段 5，P1 探针定案走 dns.listen 直转）。形态按方案 5.1 对照表，
    ///     全部形态经 mihomo -t 实测通过（附录 B.1 #27/#71/#72/#85/#86）。
    ///     FilterDNS 关闭时不生成 dns 段（三种内核都不接管的既有语义）
    /// </summary>
    public static void FillDns(Dictionary<string, object?> config, DnsConfig? policy, ushort? listenPort)
    {
        if (policy == null || listenPort == null)
            return;

        var china = policy.ChinaDns.Trim();
        var remote = policy.RemoteDns.Trim();

        // 国内上游限定 IP（与 sing-box 生成器同校验：域名形式无法直连引导）
        if (!IPAddress.TryParse(china.Split(':')[0], out _))
            throw new MessageException(I18N.TF("kernel.invalidDnsServer0", policy.ChinaDns));

        var dns = new Dictionary<string, object?>
        {
            ["enable"] = true,
            ["listen"] = $"127.0.0.1:{listenPort}",
            ["ipv6"] = true,
            ["enhanced-mode"] = "redir-host",
            ["use-system-hosts"] = false,
            ["use-hosts"] = false,
            ["respect-rules"] = false
        };

        switch (policy.Policy)
        {
            case DnsPolicies.ProxyAll:
            {
                dns["nameserver"] = new[] { RemoteNameserver(remote, proxied: true) };
                break;
            }

            case DnsPolicies.DirectAll:
            {
                dns["nameserver"] = new[] { $"udp://{china}" };
                break;
            }

            case DnsPolicies.Custom when remote.StartsWith("udp://", StringComparison.OrdinalIgnoreCase):
            {
                // udp://ip:port 经节点（实测 #71/#85：nameserver 带 #组名 走代理组）
                var endpoint = remote["udp://".Length..].Trim();
                dns["nameserver"] = new[] { $"udp://{endpoint}#proxy" };
                break;
            }

            default:
            {
                // Auto 与 Custom 的 DoH 形态：国内域名走国内直连（geosite-cn rule-set 分流），其余经节点 DoH
                dns["nameserver"] = new[] { RemoteNameserver(remote, proxied: true) };
                dns["default-nameserver"] = new[] { $"udp://{china}" };
                dns["proxy-server-nameserver"] = new[] { $"udp://{china}" };
                if (MihomoGeositeCnAvailable())
                {
                    dns["nameserver-policy"] = new Dictionary<string, object>
                    {
                        ["rule-set:geosite-cn"] = new[] { $"udp://{china}" }
                    };
                    config["rule-providers"] = new Dictionary<string, object>
                    {
                        ["geosite-cn"] = MrsRuleProvider("geosite-cn", "domain")
                    };
                }

                break;
            }
        }

        config["dns"] = dns;
    }

    /// <summary>远程上游 → mihomo nameserver 串：DoH 域名/IP 补 /dns-query；udp:// 前缀原样</summary>
    private static string RemoteNameserver(string remote, bool proxied)
    {
        if (remote.StartsWith("udp://", StringComparison.OrdinalIgnoreCase))
            return proxied ? $"{remote}#proxy" : remote;

        // 与 sing-box 生成器同口径：默认 DoH 443
        var host = remote.Split(':')[0];
        var portPart = remote.Contains(':') ? $":{remote.Split(':')[1]}" : "";
        return $"https://{host}{portPart}/dns-query{(proxied ? "#proxy" : "")}";
    }

    /// <summary>mihomo 侧 geosite-cn 是否可用：内置规则集总开关开 + 单条未禁用 + 随包快照在</summary>
    public static bool MihomoGeositeCnAvailable()
    {
        var definition = BuiltInRuleSets.Find("geosite-cn");
        if (definition?.MihomoInitialPath == null)
            return false;

        return File.Exists(Path.Combine(Global.NetchDir, "bin", definition.MihomoInitialPath));
    }

    /// <summary>mihomo rule-provider 定义（type: file 离线预置，P4 探针实测 13ms）</summary>
    public static Dictionary<string, object> MrsRuleProvider(string tag, string behavior)
    {
        var definition = BuiltInRuleSets.Find(tag);
        // path 相对 -d 目录（data\mihomo）；控制器启动前把 bin\rule-set 的 .mrs 拷过去，统一正斜杠
        var relative = (definition?.MihomoInitialPath ?? $"rule-set\\{tag}.mrs").Replace('\\', '/');
        return new Dictionary<string, object>
        {
            ["type"] = "file",
            ["format"] = "mrs",
            ["behavior"] = behavior,
            ["path"] = relative
        };
    }

    /// <summary>
    ///     分组多节点配置（阶段 4）：proxy 承载 sing-box 的 selector、auto 承载 urltest（实测 E8：
    ///     331 节点 -t 212ms；P2 探针：lazy 启动零探测，此后 ~2/s 顺序补测，interval 到期不重测）。
    ///     生成失败的节点跳过并记日志（与 SingboxConfigUtils 同语义）；primary 失败抛错不静默。
    ///     select 组默认选第一项，proxies 数组把「该选中的那项」放第一个（Kernel.GroupAutoSelect 开→auto）
    /// </summary>
    public static (Dictionary<string, object?> Config, IReadOnlyDictionary<string, Server> TagMap) BuildMulti(
        IReadOnlyList<Server> servers, Server primary, string listen, ushort port, ushort clashApiPort,
        IReadOnlyDictionary<Server, string> resolved, DnsConfig? dnsPolicy = null, ushort? dnsListenPort = null,
        List<RouteRule>? rules = null)
    {
        var tagMap = new Dictionary<string, Server>();
        var proxies = new List<Dictionary<string, object?>>();
        var groupMembers = new List<string>();

        foreach (var server in servers)
        {
            var tag = $"node-{tagMap.Count}";
            try
            {
                // 预解析结果按节点对象索引（同机多端口成员 Hostname 相同，Hostname 键会互相覆盖）
                var upstream = resolved.TryGetValue(server, out var ip) ? ip : server.Hostname;
                var proxy = BuildProxy(server, upstream, tag);
                proxies.Add(proxy);
                tagMap[tag] = server;
                groupMembers.Add(tag);
            }
            catch (MessageException e) when (server != primary)
            {
                // 组内个别节点表达不了：跳过（UI 列表照常显示，它们在别的内核才能用）
                Log.Warning("Skip group member {Remark} for mihomo instance: {Message}", server.Remark, e.Message);
            }
        }

        if (!tagMap.ContainsValue(primary))
            throw new MessageException(I18N.TF("controller.serverType0NotSupported", primary.Type));

        // mihomo select 组默认选第一项：把「该选中的那项」排到最前
        var primaryTag = tagMap.First(kv => ReferenceEquals(kv.Value, primary)).Key;
        var selectMembers = new List<string> { primaryTag };
        selectMembers.AddRange(groupMembers.Where(tag => tag != primaryTag));

        var autoGroup = new Dictionary<string, object?>
        {
            ["name"] = "auto",
            ["type"] = "url-test",
            ["proxies"] = groupMembers.ToArray(),
            ["url"] = ClashApiClient.EffectiveDelayTestUrl(),
            ["interval"] = 300,
            ["tolerance"] = 50,
            ["lazy"] = true
        };
        var selectGroup = new Dictionary<string, object?>
        {
            ["name"] = "proxy",
            ["type"] = "select",
            ["proxies"] = Global.Settings.Kernel.GroupAutoSelect
                ? selectMembers.Prepend("auto").ToArray()
                : selectMembers.ToArray()
        };

        var config = new Dictionary<string, object?>
        {
            ["log-level"] = "info",
            ["mode"] = "rule",
            ["ipv6"] = true,
            ["external-controller"] = $"127.0.0.1:{clashApiPort}",
            ["listeners"] = new[] { new { name = "netch", type = "mixed", listen, port = port.ToString(), udp = true } },
            ["proxies"] = proxies.ToArray(),
            ["proxy-groups"] = groupMembers.Count > 1
                ? new object[] { autoGroup, selectGroup }
                : new object[] { selectGroup },
            ["rules"] = new[] { "MATCH,proxy" }
        };
        FillDns(config, dnsPolicy, dnsListenPort);
        FillRules(config, rules, "proxy");

        return (config, tagMap);
    }

    /// <summary>批量测速用（阶段 7）：socks 入站 + users + IN-USER 规则（实测 #26 通过）</summary>
    public static Dictionary<string, object?> BuildBatchProbeConfig(
        IReadOnlyList<(string Tag, Dictionary<string, object?> Proxy)> entries,
        ushort listenPort,
        string secret)
    {
        return new Dictionary<string, object?>
        {
            ["log-level"] = "info",
            ["mode"] = "rule",
            ["ipv6"] = true,
            ["listeners"] = new[]
            {
                new
                {
                    name = "probe",
                    type = "socks",
                    listen = "127.0.0.1",
                    port = listenPort,
                    udp = false,
                    users = entries.Select(e => new { username = e.Tag, password = secret }).ToArray()
                }
            },
            ["proxies"] = entries.Select(e => e.Proxy).ToArray(),
            ["rules"] = entries.Select(e => $"IN-USER,{e.Tag},{e.Tag}").Append("MATCH,REJECT").ToArray()
        };
    }

    /// <summary>单个节点 → mihomo proxy 对象；不支持的输入主动抛（E1：-t 会放行未知字段）</summary>
    public static Dictionary<string, object?> BuildProxy(Server server, string upstream, string name = "upstream")
    {
        var proxy = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["type"] = ProxyType(server),
            ["server"] = upstream,
            ["port"] = server.Port
        };

        // UDP：除 SSH 外全开（mihomo 侧 TCP 型协议不认 udp 键的部分内核会忽略，实测无害）
        if (server is not SSHServer)
            proxy["udp"] = true;

        switch (server)
        {
            case Socks5Server socks5:
                proxy["type"] = "socks5";
                if (!string.IsNullOrEmpty(socks5.Username)) proxy["username"] = socks5.Username;
                if (!string.IsNullOrEmpty(socks5.Password)) proxy["password"] = socks5.Password;
                if (socks5.ProtoExtra.Uot == true) proxy["udp-over-tcp"] = true;
                break;

            case ShadowsocksServer ss:
                ConfigureShadowsocks(proxy, ss);
                break;

            case ShadowsocksRServer ssr:
                proxy["type"] = "ssr";
                proxy["cipher"] = ssr.EncryptMethod;
                proxy["password"] = ssr.Password;
                proxy["protocol"] = ssr.Protocol;
                proxy["protocol-param"] = ssr.ProtocolParam ?? "";
                proxy["obfs"] = ssr.OBFS;
                proxy["obfs-param"] = ssr.OBFSParam ?? "";
                break;

            case VLESSServer or VMessServer or TrojanServer:
                ConfigureV2ray(proxy, server);
                break;

            case WireGuardServer wg:
                ConfigureWireGuard(proxy, wg);
                break;

            case Hysteria2Server hysteria2:
                ConfigureTls(proxy, hysteria2, "sni", required: true);
                ConfigureHysteria(proxy, hysteria2);
                break;

            case TUICServer tuic:
                ConfigureTls(proxy, tuic, "sni", required: true);
                if (!proxy.ContainsKey("alpn")) proxy["alpn"] = Array.Empty<string>();
                proxy["uuid"] = tuic.Uuid;
                proxy["password"] = tuic.Password;
                proxy["udp-relay-mode"] = tuic.UdpRelayMode;
                proxy["congestion-controller"] = tuic.CongestionControl;
                if (tuic.ReduceRtt == true) proxy["reduce-rtt"] = true;
                if (tuic.DisableSni == true) proxy["disable-sni"] = true;
                break;

            case AnytlsServer anytls:
                ConfigureTls(proxy, anytls, "sni", required: true);
                proxy["password"] = anytls.Password;
                var anyExtra = anytls.ProtoExtra;
                if (anyExtra.AnyTlsIdleSessionCheckIntervalSeconds is { } checkInterval) proxy["idle-session-check-interval"] = checkInterval;
                if (anyExtra.AnyTlsIdleSessionTimeoutSeconds is { } idleTimeout) proxy["idle-session-timeout"] = idleTimeout;
                if (anyExtra.AnyTlsMinIdleSession is { } minIdle) proxy["min-idle-session"] = minIdle;
                break;

            case SSHServer ssh:
                ConfigureSsh(proxy, ssh);
                break;

            case ShadowTLSServer shadowTls:
                ConfigureShadowTls(proxy, shadowTls);
                break;

            case HttpServer http:
                ConfigureHttp(proxy, http);
                break;

            case TrustTunnelServer trustTunnel:
                ConfigureTrustTunnel(proxy, trustTunnel);
                break;

            case MieruServer mieru:
                ConfigureMieru(proxy, mieru);
                break;

            case ShadowQUICServer shadowQuic:
                ConfigureShadowQuic(proxy, shadowQuic);
                break;

            default:
                throw new MessageException(I18N.TF("mihomo.nodeTypeNotSupported0", server.Type));
        }

        return proxy;
    }

    private static string ProxyType(Server server)
    {
        return server switch
        {
            Socks5Server => "socks5",
            ShadowsocksServer => "ss",
            ShadowsocksRServer => "ssr",
            VLESSServer => "vless",
            VMessServer => "vmess",
            TrojanServer => "trojan",
            Hysteria2Server => "hysteria2",
            TUICServer => "tuic",
            AnytlsServer => "anytls",
            SSHServer => "ssh",
            WireGuardServer => "wireguard",
            _ => throw new MessageException(I18N.TF("mihomo.nodeTypeNotSupported0", server.Type))
        };
    }

    private static void ConfigureV2ray(Dictionary<string, object?> proxy, Server server)
    {
        // 拍板 ⑤：tcp+http 伪装、开 V2Ray Mux 的节点不再由内置 Xray 兜底，到这里给出指向出路的明确报错
        if (server is VMessServer { TransferProtocol: "tcp", FakeType: "http" })
            throw new MessageException(I18N.T("mihomo.tcpHttpCamouflageNotSupported"));
        if (server is VMessServer or VLESSServer)
        {
            var nodeMux = server switch
            {
                VLESSServer vless => vless.UseMux,
                VMessServer vmess => vmess.UseMux,
                _ => null
            };
            if (nodeMux ?? Global.Settings.V2RayConfig.UseMux)
                throw new MessageException(I18N.T("mihomo.v2rayMuxNotSupported"));
        }

        switch (server)
        {
            case TrojanServer trojan:
            {
                if (!string.IsNullOrEmpty(trojan.Password))
                    proxy["password"] = trojan.Password;
                break;
            }

            case VLESSServer vless:
            {
                if (string.IsNullOrWhiteSpace(vless.UserID))
                    throw new MessageException(I18N.TF("mihomo.missingUuid0", server.Type));
                proxy["uuid"] = Guid.TryParse(vless.UserID, out var id) ? id.ToString() : vless.UserID.GenerateUUIDv5();
                if (!string.IsNullOrEmpty(vless.GetFlow()))
                    proxy["flow"] = vless.Flow;
                if (!string.IsNullOrEmpty(vless.ProtoExtra.VlessEncryption) && vless.ProtoExtra.VlessEncryption != "none")
                    // 后量子 encryption mihomo 不认（实测 E2 #48 拒绝）；调度已进 Xray，这里防御
                    throw new MessageException(I18N.T("mihomo.vlessEncryptionNotSupported"));
                if (!string.IsNullOrEmpty(vless.ProtoExtra.EchConfigList))
                    // mihomo 的 ech-opts 无法保真 ECH 配置（实测 #56 校验放行但运行未验证，跟随上游抛）
                    throw new MessageException(I18N.T("mihomo.echNotPreservable"));
                break;
            }

            case VMessServer vmess:
            {
                if (string.IsNullOrWhiteSpace(vmess.UserID))
                    throw new MessageException(I18N.TF("mihomo.missingUuid0", server.Type));
                proxy["uuid"] = Guid.TryParse(vmess.UserID, out var id) ? id.ToString() : vmess.UserID.GenerateUUIDv5();
                proxy["cipher"] = vmess.EncryptMethod;
                proxy["alterId"] = vmess.AlterID;
                break;
            }
        }

        ConfigureTls(proxy, server, server is TrojanServer ? "sni" : "servername", server is TrojanServer);

        var network = server.GetNetwork();
        var host = server.GetRequestHost();
        var path = server switch
        {
            VLESSServer { Path: { } p } => string.IsNullOrEmpty(p) ? "/" : p,
            VMessServer { Path: { } p } => string.IsNullOrEmpty(p) ? "/" : p,
            TrojanServer { Path: { } tp } => string.IsNullOrEmpty(tp) ? "/" : tp,
            _ => "/"
        };
        var authority = $"{ProxyUriHost(server.Hostname)}:{server.Port}";

        switch (network)
        {
            case "tcp":
                // tcp 裸传（伪装 header 的 tcp+http 已在开头拒绝，其余 FakeType 值是 kcp 专用）
                break;

            case "ws":
            case "httpupgrade":
                proxy["network"] = "ws";
                var httpupgrade = network == "httpupgrade";
                var defaultHost = httpupgrade && server.GetTlsSecurity() is "tls" or "reality"
                    ? !string.IsNullOrEmpty(server.GetSni()) ? server.GetSni()! : server.Hostname
                    : authority;
                var ws = new Dictionary<string, object?>
                {
                    ["path"] = path,
                    ["headers"] = new Dictionary<string, string> { ["Host"] = string.IsNullOrEmpty(host) ? defaultHost : host }
                };
                if (httpupgrade)
                    ws["v2ray-http-upgrade"] = true;
                else
                {
                    var earlyData = path.IndexOf("?ed=", StringComparison.Ordinal);
                    if (earlyData >= 0 && int.TryParse(path[(earlyData + 4)..], out var size) && size > 0)
                    {
                        ws["path"] = path[..earlyData];
                        ws["max-early-data"] = size;
                        ws["early-data-header-name"] = "Sec-WebSocket-Protocol";
                    }
                }

                proxy["ws-opts"] = ws;
                break;

            case "h2":
                proxy["network"] = "h2";
                proxy["h2-opts"] = new
                {
                    host = string.IsNullOrWhiteSpace(host) ? new[] { authority } : new[] { host },
                    path
                };
                break;

            case "grpc":
                // mihomo 不支持 grpc multi 模式（gun 以外的 Frame 模式）；host 伪装域名同理
                if (!string.IsNullOrEmpty(host))
                    throw new MessageException(I18N.T("mihomo.grpcHostNotSupported"));
                proxy["network"] = "grpc";
                proxy["grpc-opts"] = new Dictionary<string, string> { ["grpc-service-name"] = server switch
                {
                    VMessServer { Path: { } gp } when gp.Length > 0 => gp,
                    VLESSServer { Path: { } vp } when vp.Length > 0 => vp,
                    TrojanServer { Path: { } tp2 } when tp2.Length > 0 => tp2,
                    _ => ""
                } };
                break;

            case "kcp":
                // 实测 #20：VMess mkcp 校验通过；参数取全局 KcpConfig（与 Xray 生成器同源）
                var kcp = Global.Settings.V2RayConfig.KcpConfig;
                proxy["network"] = "mkcp";
                proxy["mkcp-opts"] = new Dictionary<string, object?>
                {
                    ["mtu"] = kcp.mtu,
                    ["tti"] = kcp.tti,
                    ["uplink-capacity"] = kcp.uplinkCapacity,
                    ["downlink-capacity"] = kcp.downlinkCapacity,
                    ["congestion"] = kcp.congestion,
                    ["read-buffer"] = kcp.readBufferSize,
                    ["write-buffer"] = kcp.writeBufferSize,
                    ["seed"] = server switch
                    {
                        VMessServer { Path: { } kp } when kp.Length > 0 => kp,
                        VLESSServer { Path: { } vp2 } when vp2.Length > 0 => vp2,
                        _ => ""
                    },
                    ["header"] = server is VMessServer v ? v.FakeType ?? "none" : "none"
                };
                break;

            case "xhttp":
                // 上游只让 VLESS 走 mihomo 的 xhttp（实测 #24/#50：VMess xhttp 校验放行但行为未验证，跟随上游）
                if (server is not VLESSServer)
                    throw new MessageException(I18N.T("mihomo.xhttpOnlyVless"));
                proxy["network"] = "xhttp";
                var vlessXhttp = (VLESSServer)server;
                var xhttpSni = server.GetSni();
                var xhttpHost = !string.IsNullOrEmpty(xhttpSni) && server.GetTlsSecurity() == "tls"
                    ? xhttpSni
                    : server.Hostname;
                var xhttpMode = XhttpModes.Contains(vlessXhttp.FakeType ?? "") ? vlessXhttp.FakeType ?? "auto" : "auto";
                proxy["xhttp-opts"] = new
                {
                    path,
                    host = !string.IsNullOrEmpty(host) ? host : ProxyUriHost(xhttpHost),
                    mode = string.IsNullOrEmpty(xhttpMode) ? "auto" : xhttpMode
                };
                break;

            default:
                throw new MessageException(I18N.TF("mihomo.transportNotSupported0", network));
        }
    }

    /// <summary>上游 Constants.XhttpMode 同款值域（简化形态的 mode）</summary>
    private static readonly HashSet<string> XhttpModes = new(StringComparer.Ordinal)
    {
        "", "none", "auto", "packet-up", "stream-up", "stream-one"
    };

    /// <summary>
    ///     VLESS「简化形态」判定（§1.1 的 8 条，本阶段字段受限版：extra/ECH/VLESS encryption 字段
    ///     阶段 8 才有，未配置即通过）。不满足 → 路由 Xray
    /// </summary>
    public static bool CanUseMihomoXhttp(VLESSServer server)
    {
        // ① 无 extra：字段阶段 8 引入，恒满足
        // ② mode ∈ 值域
        if (!XhttpModes.Contains(server.FakeType ?? ""))
            return false;
        // ③ 安全层 ∈ {空, none, tls}（reality → Xray）
        var security = server.GetTlsSecurity();
        if (security is not ("none" or "tls"))
            return false;
        // ④ 无自定义证书与指纹：阶段 8 字段，恒满足
        // ⑤ 无 ECH：阶段 8 字段，恒满足
        // ⑥ ALPN 只含 h2/http/1.1：阶段 8 字段，恒满足
        // ⑦ 无 flow
        if (!string.IsNullOrEmpty(server.GetFlow()))
            return false;
        // ⑧ 无 VLESS encryption（阶段 8 字段，恒满足）
        // + 未开 Mux
        if (server.UseMux == true)
            return false;
        return true;
    }

    /// <summary>节点是否使用 XHTTP 传输（VMess/VLESS/Trojan/SS + network=xhttp；上游 UsesXhttp 同款）</summary>
    internal static bool UsesXhttp(Server server)
    {
        return server.GetNetwork() == "xhttp" && server is VLESSServer or VMessServer or TrojanServer or ShadowsocksServer;
    }

    private static void ConfigureShadowsocks(Dictionary<string, object?> proxy, ShadowsocksServer server)
    {
        proxy["type"] = "ss";
        proxy["cipher"] = server.EncryptMethod;
        proxy["password"] = server.Password;
        if (server.ProtoExtra.Uot == true)
        {
            proxy["udp-over-tcp"] = true;
            proxy["udp-over-tcp-version"] = 2;
        }

        var plugin = server.Plugin?.Trim();
        var options = server.PluginOption?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? Array.Empty<string>();
        string? Option(string key) => options.LastOrDefault(option => option.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..];
        var pluginHost = Option("obfs-host") ?? Option("host") ?? server.Hostname;

        switch (plugin)
        {
            case null or "":
                break;

            case "obfs-local" or "simple-obfs":
                proxy["plugin"] = "obfs";
                proxy["plugin-opts"] = new { mode = Option("obfs") ?? "http", host = pluginHost };
                break;

            case "v2ray-plugin" when Option("mode") is null or "websocket":
                if (Option("certRaw") != null)
                    throw new MessageException(I18N.T("mihomo.ssPluginCertRequired"));
                proxy["plugin"] = "v2ray-plugin";
                proxy["plugin-opts"] = new Dictionary<string, object?>
                {
                    ["mode"] = "websocket",
                    ["host"] = Option("host") ?? pluginHost,
                    ["path"] = Option("path") ?? "/",
                    ["tls"] = options.Contains("tls"),
                    // 全局跳过证书校验（阶段 8 前无节点级 AllowInsecure）
                    ["skip-cert-verify"] = Global.Settings.V2RayConfig.AllowInsecure,
                    ["mux"] = int.TryParse(Option("mux"), out var mux) && mux > 0
                };
                break;

            case "shadow-tls":
                // 实测 #49：shadow-tls 插件 v3 校验通过；完整 ShadowTLS 节点阶段 8 以独立协议承接
                proxy["plugin"] = "shadow-tls";
                proxy["plugin-opts"] = new Dictionary<string, object?>
                {
                    ["version"] = int.TryParse(Option("v"), out var v) ? v : 2,
                    ["password"] = Option("password") ?? server.Password,
                    ["host"] = pluginHost
                };
                break;

            default:
                throw new MessageException(I18N.TF("mihomo.ssPluginNotSupported0", plugin));
        }
    }

    private static void ConfigureWireGuard(Dictionary<string, object?> proxy, WireGuardServer server)
    {
        proxy["type"] = "wireguard";

        var addresses = server.LocalAddresses?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (addresses is not { Count: > 0 })
            throw new MessageException(I18N.T("mihomo.wgMissingAddress"));

        foreach (var address in addresses)
        {
            if (!IPAddress.TryParse(address.Split('/')[0], out var ip))
                throw new MessageException(I18N.T("mihomo.wgInvalidAddress"));
            proxy[ip.AddressFamily == AddressFamily.InterNetwork ? "ip" : "ipv6"] = address;
        }

        proxy["private-key"] = server.PrivateKey;
        proxy["public-key"] = server.PeerPublicKey;
        if (!string.IsNullOrEmpty(server.PreSharedKey))
            proxy["pre-shared-key"] = server.PreSharedKey;
        proxy["mtu"] = server.MTU > 0 ? server.MTU : 1280;

        // AmneziaWG 混淆参数（阶段 8；上游同款 amnezia-wg-option 形态）
        if (server is AmneziaWGServer amnezia)
        {
            var awgExtra = amnezia.ProtoExtra;
            var awgOption = new Dictionary<string, object?>();
            if (awgExtra.AwgVersion is > 0) awgOption["version"] = awgExtra.AwgVersion.Value;
            if (awgExtra.AwgJc is >= 0) awgOption["jc"] = awgExtra.AwgJc.Value;
            if (awgExtra.AwgJmin is >= 0) awgOption["jmin"] = awgExtra.AwgJmin.Value;
            if (awgExtra.AwgJmax is >= 0) awgOption["jmax"] = awgExtra.AwgJmax.Value;
            if (awgExtra.AwgS1 is >= 0) awgOption["s1"] = awgExtra.AwgS1.Value;
            if (awgExtra.AwgS2 is >= 0) awgOption["s2"] = awgExtra.AwgS2.Value;
            if (awgExtra.AwgS3 is >= 0) awgOption["s3"] = awgExtra.AwgS3.Value;
            if (awgExtra.AwgS4 is >= 0) awgOption["s4"] = awgExtra.AwgS4.Value;
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgH1)) awgOption["h1"] = awgExtra.AwgH1.Trim();
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgH2)) awgOption["h2"] = awgExtra.AwgH2.Trim();
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgH3)) awgOption["h3"] = awgExtra.AwgH3.Trim();
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgH4)) awgOption["h4"] = awgExtra.AwgH4.Trim();
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgI1)) awgOption["i1"] = awgExtra.AwgI1;
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgI2)) awgOption["i2"] = awgExtra.AwgI2;
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgI3)) awgOption["i3"] = awgExtra.AwgI3;
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgI4)) awgOption["i4"] = awgExtra.AwgI4;
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgI5)) awgOption["i5"] = awgExtra.AwgI5;
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgHeaderProtectionKey)) awgOption["header-protection-key"] = awgExtra.AwgHeaderProtectionKey.Trim();
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgContentPaddingAddition)) awgOption["content-padding-addition"] = awgExtra.AwgContentPaddingAddition.Trim();
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgRekeyAfterTime)) awgOption["rekey-after-time"] = awgExtra.AwgRekeyAfterTime.Trim();
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgRekeyTimeout)) awgOption["rekey-timeout"] = awgExtra.AwgRekeyTimeout.Trim();
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgRejectAfterTime)) awgOption["reject-after-time"] = awgExtra.AwgRejectAfterTime.Trim();
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgKeepaliveTimeout)) awgOption["keepalive-timeout"] = awgExtra.AwgKeepaliveTimeout.Trim();
            if (!string.IsNullOrWhiteSpace(awgExtra.AwgMaxHandshakeAttempts)) awgOption["max-handshake-attempts"] = awgExtra.AwgMaxHandshakeAttempts.Trim();
            if (awgExtra.AwgRandomTrailers == true) awgOption["random-trailers"] = true;
            if (awgExtra.AwgDisableCookies == true) awgOption["disable-cookies"] = true;
            if (awgOption.Count > 0)
                proxy["amnezia-wg-option"] = awgOption;
        }

        if (!string.IsNullOrEmpty(server.ProtoExtra.WgReserved))
        {
            var reserved = server.ProtoExtra.WgReserved.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (reserved.Length != 3 || reserved.Any(value => !byte.TryParse(value, out _)))
                throw new MessageException(I18N.T("mihomo.wgReservedInvalid"));
            proxy["reserved"] = reserved.Select(int.Parse).ToArray();
        }
    }

    private static void ConfigureHysteria(Dictionary<string, object?> proxy, Hysteria2Server server)
    {
        var extra = server.ProtoExtra;
        if (!string.IsNullOrEmpty(extra.HopIntervalMax) || !string.IsNullOrEmpty(extra.BbrProfile))
            // mihomo 静默丢未知字段（实测 E1 #4/#8），增量选项必须主程序侧拦——调度已进 sing-box，这里防御
            throw new MessageException(I18N.T("mihomo.hysteriaIncrementalNotSupported"));

        proxy["password"] = server.Password;
        if (server.UpMbps > 0) proxy["up"] = $"{server.UpMbps} Mbps";
        if (server.DownMbps > 0) proxy["down"] = $"{server.DownMbps} Mbps";

        if (!string.IsNullOrEmpty(server.Ports))
        {
            proxy["ports"] = string.Join(",", server.Ports.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => x.Replace(':', '-')));
            var interval = server.HopInterval;
            proxy["hop-interval"] = string.IsNullOrEmpty(interval)
                ? "5"
                : int.TryParse(interval, out var seconds) && seconds >= 5
                    ? seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : throw new MessageException(I18N.T("mihomo.hopIntervalTooShort"));
        }

        if (!string.IsNullOrEmpty(server.ObfsPassword))
        {
            var obfsType = string.Equals(extra.Obfs, "gecko", StringComparison.OrdinalIgnoreCase) ? "gecko" : "salamander";
            proxy["obfs"] = obfsType;
            proxy["obfs-password"] = server.ObfsPassword;
            if (obfsType == "gecko")
            {
                if (int.TryParse(extra.GeckoMinPacketSize, out var min)) proxy["obfs-min-packet-size"] = min;
                if (int.TryParse(extra.GeckoMaxPacketSize, out var max)) proxy["obfs-max-packet-size"] = max;
            }
        }
    }

    private static void ConfigureTls(Dictionary<string, object?> proxy, Server server, string sniKey, bool required = false)
    {
        var security = server.GetTlsSecurity();
        if (security is not ("none" or "tls" or "reality"))
            throw new MessageException(I18N.TF("mihomo.tlsTypeNotSupported0", security));

        var reality = security == "reality";
        if (!required && !reality && security != "tls")
            return;

        // 8.4：无显式 SNI 且连接目标被 Hosts 映射成 IP 时，SNI 用映射前的原始域名
        proxy[sniKey] = server.GetSni() ?? (server.OriginalHostname is { } original && !IPAddress.TryParse(original, out _)
            ? original
            : server.Hostname);
        if (server is VMessServer or VLESSServer)
            proxy["tls"] = true;

        var alpn = server.GetAlpn();
        if (alpn is { Count: > 0 })
            proxy["alpn"] = alpn;

        var fingerprint = server.GetFingerprint();

        if (reality)
        {
            if (server is not VLESSServer vlessReality || string.IsNullOrWhiteSpace(vlessReality.RealityPublicKey))
                throw new MessageException(I18N.T("mihomo.realityNotPreservable"));
            proxy["reality-opts"] = new Dictionary<string, string>
            {
                ["public-key"] = vlessReality.RealityPublicKey,
                ["short-id"] = vlessReality.RealityShortId ?? ""
            };
            if (string.IsNullOrEmpty(fingerprint) || fingerprint == "none")
                fingerprint = "chrome";
        }
        else
            proxy["skip-cert-verify"] = server.GetAllowInsecure() ?? Global.Settings.V2RayConfig.AllowInsecure;

        if (!string.IsNullOrEmpty(fingerprint) && fingerprint != "none" && server is VMessServer or VLESSServer or TrojanServer or AnytlsServer)
            proxy["client-fingerprint"] = fingerprint;
    }

    private static void ConfigureSsh(Dictionary<string, object?> proxy, SSHServer server)
    {
        if (!string.IsNullOrEmpty(server.ProtoExtra.SshClientVersion))
            // mihomo 不支持自定义 client version（上游同款拒绝；该节点调度进 sing-box）
            throw new MessageException(I18N.T("mihomo.sshClientVersionNotSupported"));

        proxy["type"] = "ssh";
        proxy["username"] = server.User;
        if (!string.IsNullOrEmpty(server.Password))
            proxy["password"] = server.Password;
        if (!string.IsNullOrEmpty(server.PrivateKey))
            proxy["private-key"] = server.PrivateKey;
        if (!string.IsNullOrEmpty(server.ProtoExtra.SshPrivateKeyPassphrase))
            proxy["private-key-passphrase"] = server.ProtoExtra.SshPrivateKeyPassphrase;
        if (!string.IsNullOrEmpty(server.ProtoExtra.SshHostKeyAlgorithms))
            proxy["host-key-algorithms"] = server.ProtoExtra.SshHostKeyAlgorithms
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static void ConfigureTrustTunnel(Dictionary<string, object?> proxy, TrustTunnelServer server)
    {
        var extra = server.ProtoExtra;
        if (extra.TrustTunnelMaxConnections is > 0 && extra.TrustTunnelMaxStreams is > 0)
            throw new MessageException(I18N.T("mihomo.ttMaxConflicts"));

        proxy["type"] = "trusttunnel";
        if (server.Username.Length > 0)
            proxy["username"] = server.Username;
        if (server.Password.Length > 0)
            proxy["password"] = server.Password;

        proxy["sni"] = server.GetSni() ?? server.Hostname;
        var alpn = server.GetAlpn();
        if (alpn is { Count: > 0 })
            proxy["alpn"] = alpn;
        proxy["skip-cert-verify"] = string.IsNullOrEmpty(server.Cert) &&
            (server.GetAllowInsecure() ?? Global.Settings.V2RayConfig.AllowInsecure);
        if (!string.IsNullOrEmpty(extra.TrustTunnelNameCertVerify))
            proxy["name-cert-verify"] = extra.TrustTunnelNameCertVerify.Trim();
        if (!string.IsNullOrEmpty(server.Cert))
            proxy["certificate"] = server.Cert.Replace("\r\n", "\n").Replace('\r', '\n');
        if (!string.IsNullOrEmpty(extra.EchConfigList))
        {
            proxy["ech-opts"] = new Dictionary<string, object?>
            {
                ["enable"] = true,
                ["config"] = extra.EchConfigList.Trim()
            };
        }

        if (extra.TrustTunnelHealthCheck is { } healthCheck)
            proxy["health-check"] = healthCheck;
        if (extra.TrustTunnelQuic == true)
        {
            proxy["quic"] = true;
            if (!string.IsNullOrEmpty(extra.TrustTunnelNameCertVerify))
                proxy["name-cert-verify"] = extra.TrustTunnelNameCertVerify.Trim();
        }

        if (extra.TrustTunnelMaxConnections is > 0)
            proxy["max-connections"] = extra.TrustTunnelMaxConnections.Value;
        if (extra.TrustTunnelMinStreams is > 0)
            proxy["min-streams"] = extra.TrustTunnelMinStreams.Value;
        if (extra.TrustTunnelMaxStreams is > 0)
            proxy["max-streams"] = extra.TrustTunnelMaxStreams.Value;
    }

    private static void ConfigureMieru(Dictionary<string, object?> proxy, MieruServer server)
    {
        if (string.IsNullOrWhiteSpace(server.Username) || string.IsNullOrEmpty(server.Password))
            throw new MessageException(I18N.T("mihomo.requiredFieldsCheck"));

        var transport = (server.ProtoExtra.MieruTransport ?? "TCP").Trim().ToUpperInvariant();
        if (transport is not ("TCP" or "UDP"))
            throw new MessageException(I18N.T("mihomo.mieruTransportInvalid"));

        proxy["type"] = "mieru";
        proxy["username"] = server.Username;
        proxy["password"] = server.Password;
        proxy["transport"] = transport;

        if (!string.IsNullOrWhiteSpace(server.ProtoExtra.MieruPortRange))
        {
            proxy.Remove("port");
            proxy["port-range"] = server.ProtoExtra.MieruPortRange.Trim().Replace(':', '-');
        }
        if (!string.IsNullOrWhiteSpace(server.ProtoExtra.MieruMultiplexing))
            proxy["multiplexing"] = server.ProtoExtra.MieruMultiplexing.Trim().ToUpperInvariant();
        if (!string.IsNullOrWhiteSpace(server.ProtoExtra.MieruHandshakeMode))
            proxy["handshake-mode"] = server.ProtoExtra.MieruHandshakeMode.Trim().ToUpperInvariant();
        if (!string.IsNullOrWhiteSpace(server.ProtoExtra.MieruTrafficPattern))
            proxy["traffic-pattern"] = server.ProtoExtra.MieruTrafficPattern.Trim();
    }

    private static void ConfigureShadowQuic(Dictionary<string, object?> proxy, ShadowQUICServer server)
    {
        if (string.IsNullOrWhiteSpace(server.Username) || string.IsNullOrEmpty(server.Password))
            throw new MessageException(I18N.T("mihomo.requiredFieldsCheck"));

        var extra = server.ProtoExtra;
        proxy["type"] = "shadowquic";
        proxy["username"] = server.Username;
        proxy["password"] = server.Password;

        if (!string.IsNullOrEmpty(server.GetSni()))
            proxy["sni"] = server.GetSni()!.Trim();
        var alpn = server.GetAlpn();
        if (alpn is { Count: > 0 })
            proxy["alpn"] = alpn;
        if (!string.IsNullOrWhiteSpace(extra.ShadowQuicVersions))
            proxy["quic-versions"] = extra.ShadowQuicVersions.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(v => v.Trim().ToLowerInvariant()).ToArray();
        if (extra.ShadowQuicUdpOverStream == true)
            proxy["udp-over-stream"] = true;
        if (extra.ShadowQuicZeroRtt == true)
            proxy["zero-rtt"] = true;
        if (extra.ShadowQuicKeepAliveInterval is > 0)
            proxy["keep-alive-interval"] = extra.ShadowQuicKeepAliveInterval.Value;
        if (extra.ShadowQuicCwnd is > 0)
            proxy["cwnd"] = extra.ShadowQuicCwnd.Value;
        if (extra.ShadowQuicMaxDatagramFrameSize is > 0)
            proxy["max-datagram-frame-size"] = extra.ShadowQuicMaxDatagramFrameSize.Value;
        if (extra.ShadowQuicMaxOpenStreams is > 0)
            proxy["max-open-streams"] = extra.ShadowQuicMaxOpenStreams.Value;
        if (extra.ShadowQuicRecvWindowConn is > 0)
            proxy["recv-window-conn"] = extra.ShadowQuicRecvWindowConn.Value;
        if (extra.ShadowQuicRecvWindow is > 0)
            proxy["recv-window"] = extra.ShadowQuicRecvWindow.Value;
        if (extra.ShadowQuicDisableMtuDiscovery == true)
            proxy["disable-mtu-discovery"] = true;
    }

    private static void ConfigureShadowTls(Dictionary<string, object?> proxy, ShadowTLSServer server)
    {
        var extra = server.ProtoExtra;
        var version = extra.ShadowTlsVersion is >= 1 and <= 3 ? extra.ShadowTlsVersion.Value : 3;
        if (version == 1)
            // mihomo 不支持 ShadowTLS v1（实测 #49 只有 v3 过；上游同样抛）——调度已进 sing-box，这里防御
            throw new MessageException(I18N.T("mihomo.shadowTlsV1NotSupported"));
        if (string.IsNullOrEmpty(extra.ShadowTlsPassword))
            throw new MessageException(I18N.T("mihomo.shadowTlsPasswordRequired"));

        proxy["type"] = "ss";
        proxy["cipher"] = server.EncryptMethod;
        proxy["password"] = server.Password;
        if (extra.Uot == true)
        {
            proxy["udp-over-tcp"] = true;
            proxy["udp-over-tcp-version"] = 2;
        }

        var pluginOpts = new Dictionary<string, object?>
        {
            ["version"] = version,
            ["password"] = extra.ShadowTlsPassword,
            ["host"] = server.GetSni() ?? server.Hostname
        };
        var alpn = server.GetAlpn();
        if (alpn is { Count: > 0 })
            pluginOpts["alpn"] = alpn;
        if (server.GetAllowInsecure() ?? Global.Settings.V2RayConfig.AllowInsecure)
            pluginOpts["skip-cert-verify"] = true;

        proxy["plugin"] = "shadow-tls";
        proxy["plugin-opts"] = pluginOpts;

        var fp = server.GetFingerprint();
        if (!string.IsNullOrEmpty(fp) && fp != "none")
            proxy["client-fingerprint"] = fp;
    }

    private static void ConfigureHttp(Dictionary<string, object?> proxy, HttpServer server)
    {
        if (!string.IsNullOrEmpty(server.Username)) proxy["username"] = server.Username;
        if (!string.IsNullOrEmpty(server.Password)) proxy["password"] = server.Password;
        if (!string.IsNullOrEmpty(server.ProtoExtra.HttpHeaders))
        {
            var headers = server.ProtoExtra.HttpHeaders
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => line.Split(':', 2))
                .Where(parts => parts.Length == 2)
                .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim());
            if (headers.Count > 0)
                proxy["headers"] = headers;
        }

        ConfigureTls(proxy, server, "sni");

        // 多值 header / 多值 ALPN / 指纹 → sing-box（上游 UsesSingbox 触发条件）
        var alpn = server.GetAlpn();
        var headerCount = server.ProtoExtra.HttpHeaders?
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length ?? 0;
        if (alpn is { Count: > 1 } || headerCount > 3 || !string.IsNullOrEmpty(server.GetFingerprint()))
            throw new MessageException(I18N.T("mihomo.httpIncrementalNotSupported"));
    }

    /// <summary>IPv6 安全的 host 提取（上游 ProxyUri.Host 同款；阶段 8 随 ProxyUri 工具类统一）</summary>
    private static string ProxyUriHost(string address)
    {
        return IPAddress.TryParse(address, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{address}]"
            : address;
    }


}
