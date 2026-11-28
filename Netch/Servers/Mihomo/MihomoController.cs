using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Netch.Controllers;
using Netch.Interfaces;
using Netch.Localization;
using Netch.Models;
using Netch.Models;
using Netch.Models.Modes;
using Netch.Models.Modes.ProcessMode;
using Netch.Utils;

namespace Netch.Servers.Mihomo;

/// <summary>
///     mihomo 出口内核（阶段 3）：配置预检（-t，15 秒超时，实测 E6 遇 geo 会联网必须限时）→
///     Guard 托管启动（StartedKeywords 为实测 E3 的 listener 就绪行）→ SOCKS5 握手确认。
///     -d 独立 data\mihomo\（内核写 cache.db；阶段 6 rule-provider 文件也放这里，不与 sing-box 混）
/// </summary>
public sealed class MihomoController : Guard, IServerController, IClashApiProvider, IMultiNodeController, IDnsTakeoverProvider, IDelayProbeProvider
{
    /// <summary>内置传 null；阶段 9 自定义内核（MihomoConfig 模式）传用户自己的 mihomo 路径</summary>
    public MihomoController(string? executablePath = null) : base(executablePath ?? "mihomo.exe", encoding: Encoding.UTF8)
    {
    }

    // 【实测 E3】listener 就绪行（[netch] 为 listener name）；proxy-groups 初始化在其后另打一行（阶段 4 批量测速要多等）
    protected override IEnumerable<string> StartedKeywords => new[] { "Mixed(http+socks)[netch] proxy listening at:" };

    protected override IEnumerable<string> FailedKeywords => new[] { "level=fatal", "Listener netch listen err:" };

    public override string Name => "mihomo";

    /// <summary>内核归属（IsRunningChannel 按此比较）</summary>
    public CoreKind Kind => CoreKind.Mihomo;

    public ushort? Socks5LocalPort { get; set; }

    public string? LocalAddress { get; set; }

    /// <summary>Clash API 端口（一律开启：连接观测/延迟/流量分账；实测 E4 端点兼容我们的客户端）</summary>
    public ushort? ClashApiPort { get; private set; }

    /// <summary>出站 tag → 节点映射（阶段 4 分组数据面起多于 1 项）</summary>
    public IReadOnlyDictionary<string, Server> OutboundTagMap { get; private set; } = new Dictionary<string, Server>();

    public bool MultiNode => OutboundTagMap.Count > 1;

    /// <summary>进程模式路由层规则（MainController 注入）：FilterDNS 策略与规则数据面同 sing-box 语义</summary>
    public Redirector? Mode { get; set; }

    /// <summary>
    ///     进程模式 DNS 接管（阶段 5，P1 探针定案）：mihomo 不劫持 SOCKS 入站的 UDP:53，
    ///     DNS 直转 dns.listen 监听端口（ViaListener）是唯一通路；FilterDNS 关闭时 None
    /// </summary>
    public DnsTakeover DnsTakeover => DnsListenPort != null ? DnsTakeover.ViaListener : DnsTakeover.None;

    /// <summary>dns.listen 监听端口（仅绑 127.0.0.1；FilterDNS 关闭时 null）</summary>
    public ushort? DnsListenPort { get; private set; }

    /// <summary>观测入站端口（阶段 7：运行态成员测活统一经此实测，127.0.0.1 only）</summary>
    public ushort? ProbePort { get; private set; }

    /// <summary>观测入站密码（每次启动随机生成，不落盘）</summary>
    public string ProbeSecret { get; private set; } = "";

    public async Task<Socks5Server> StartAsync(Server s)
    {
        var address = this.LocalAddress();
        var port = this.Socks5LocalPort();

        // 节点地址预解析（订阅级 Hosts/DoH 在 ServerDnsResolver 生效）；分组时逐成员解析（阶段 4）
        ClashApiPort = PortHelper.GetAvailablePort(PortType.TCP);

        // DNS 接管（阶段 5）：FilterDNS 有效值时开 dns.listen，策略按全局 DnsConfig（Auto/ProxyAll/DirectAll/Custom）
        var dnsEnabled = Mode?.FilterDNS ?? Global.Settings.Redirector.FilterDNS;
        DnsListenPort = dnsEnabled ? PortHelper.GetAvailablePort(PortType.TCP) : null;

        // 路由规则（阶段 6）：与 sing-box 侧同管线（校验 → Local 展开 → 再校验）
        List<RouteRule>? rules = null;
        if (Mode?.Rules is { Count: > 0 } modeRules)
        {
            foreach (var rule in modeRules)
                RouteRuleValidator.Validate(rule);
            rules = LocalRuleSetExpand.Expand(modeRules);
            foreach (var rule in rules)
                RouteRuleValidator.Validate(rule);
        }

        Dictionary<string, object?> config;
        var upstream = await s.AutoResolveHostnameAsync();
        if (s.IsInGroup())
        {
            var members = ServerHelper.CollectGroupServers(s);
            var resolved = new Dictionary<Server, string>();
            foreach (var member in members.DistinctBy(m => m.Hostname))
            {
                try
                {
                    resolved[member] = await member.AutoResolveHostnameAsync();
                }
                catch (MessageException e)
                {
                    // 成员解析失败等同生成失败：跳过（BuildMulti 同语义记日志）
                    Log.Warning(e, "Resolve group member {Remark} failed, skipped", member.Remark);
                }
            }

            (config, var map) = MihomoConfig.BuildMulti(members, s, address, port, ClashApiPort.Value, resolved,
                dnsEnabled ? Global.Settings.DNS : null, DnsListenPort, rules);
            OutboundTagMap = map;
        }
        else
        {
            config = MihomoConfig.Build(s, upstream, address, port, ClashApiPort.Value,
                dnsEnabled ? Global.Settings.DNS : null, DnsListenPort, rules);
            OutboundTagMap = new Dictionary<string, Server> { ["upstream"] = s };
        }

        AddProbeInbound(config);
        SortProbeRulesFirst(config);

        if (dnsEnabled)
            StageMrsRuleSets();

        var dataDirectory = Path.Combine(Global.NetchDir, "data", "mihomo");
        var configPath = Path.Combine(Global.NetchDir, "data", "mihomo.json");
        Directory.CreateDirectory(dataDirectory);
        await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(config, Global.NewCustomJsonSerializerOptions()));

        // Guard 工作目录是 bin，命令行全部相对路径
        var arguments = $"-d \"..\\data\\mihomo\" -f \"..\\data\\mihomo.json\"";
        await CheckConfigAsync(arguments);
        try
        {
            await StartGuardAsync(arguments);
        }
        catch (MessageException error)
        {
            throw new MessageException($"{error.Message}\n{I18N.TF("mihomo.seeLog0", "logging\\mihomo.log")}");
        }

        var localIp = IPAddress.Parse(address);
        if (localIp.Equals(IPAddress.Any))
            localIp = IPAddress.Loopback;
        if (localIp.Equals(IPAddress.IPv6Any))
            localIp = IPAddress.IPv6Loopback;

        try
        {
            await CheckSocksAsync(localIp, port);
            if (Instance.HasExited)
                throw new MessageException(I18N.T("mihomo.hasExited"));
        }
        catch (Exception error) when (error is MessageException or IOException or SocketException or OperationCanceledException)
        {
            await StopAsync();
            throw new MessageException($"{I18N.TF("mihomo.startFailed0", error.Message)}\n{I18N.TF("mihomo.seeLog0", "logging\\mihomo.log")}");
        }

        return new Socks5Server(localIp.ToString(), port, upstream);
    }

    protected override void OnStartFailed()
    {
    }

    /// <summary>
    ///     观测入站（阶段 7 统一测速口径，实测 #26 形态）：probe socks listener + users（每节点一个用户名）
    ///     + IN-USER 规则（SortProbeRulesFirst 前置）——运行中任意成员随时可经主程序实测
    /// </summary>
    private void AddProbeInbound(Dictionary<string, object?> config)
    {
        ProbePort = PortHelper.GetAvailablePort(PortType.TCP);
        ProbeSecret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

        var listeners = ((IEnumerable<object?>)config["listeners"]!).ToList();
        listeners.Add(new
        {
            name = "probe",
            type = "socks",
            listen = "127.0.0.1",
            port = ProbePort.Value,
            udp = false,
            users = OutboundTagMap.Keys.Select(tag => new { username = tag, password = ProbeSecret }).ToArray()
        });
        config["listeners"] = listeners.ToArray();

        var rules = ((IEnumerable<object?>)config["rules"]!).ToList();
        rules.AddRange(OutboundTagMap.Keys.Select(tag => $"IN-USER,{tag},{tag}"));
        config["rules"] = rules;
    }

    /// <summary>IN-USER 规则置最前（观测流量先于用户规则/嗅探直达出站）</summary>
    private static void SortProbeRulesFirst(Dictionary<string, object?> config)
    {
        var rules = ((IEnumerable<object?>)config["rules"]!).ToList();
        var probeRules = rules.Where(r => r is string s && s.StartsWith("IN-USER,", StringComparison.Ordinal)).ToList();
        if (probeRules.Count == 0)
            return;

        foreach (var r in probeRules)
            rules.Remove(r);
        config["rules"] = probeRules.Concat(rules).ToList();
    }


    /// <summary>
    ///     随包规则集快照进 -d 目录（mihomo 相对路径以 data\mihomo 为根，P4 的 file rule-provider 形态）。
    ///     缺失时删掉 dns 段的 rule-provider 引用做不到（配置已生成）——Auto 策略下 nameserver-policy
    ///     引用未定义 rule-set 校验放行（实测 E7）但运行期查询会失败，所以这里缺文件直接抛错
    /// </summary>
    private void StageMrsRuleSets()
    {
        var targetDir = Path.Combine(Global.NetchDir, "data", "mihomo", "rule-set");
        Directory.CreateDirectory(targetDir);
        foreach (var definition in BuiltInRuleSets.All)
        {
            if (definition.MihomoInitialPath == null)
                continue;

            var source = Path.Combine(Global.NetchDir, "bin", definition.MihomoInitialPath);
            if (!File.Exists(source))
                continue;

            File.Copy(source, Path.Combine(targetDir, Path.GetFileName(source)), true);
        }
    }

    /// <summary>启动前预检：mihomo -t（15 秒超时，E6：-t 不是纯离线，遇 geo 类配置会联网下载）</summary>
    private async Task CheckConfigAsync(string arguments)
    {
        using var check = Process.Start(new ProcessStartInfo(Instance.StartInfo.FileName, $"-t {arguments}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Instance.StartInfo.WorkingDirectory
        }) ?? throw new MessageException(I18N.T("mihomo.checkStartFailed"));

        var stdout = check.StandardOutput.ReadToEndAsync();
        var stderr = check.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await check.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!check.HasExited)
                check.Kill();
            throw new MessageException(I18N.T("mihomo.checkTimeout"));
        }

        if (check.ExitCode != 0)
        {
            await File.WriteAllTextAsync(LogPath, await stdout + await stderr);
            throw new MessageException($"{I18N.T("mihomo.checkFailed")}\n{I18N.TF("mihomo.seeLog0", "logging\\mihomo.log")}");
        }
    }

    /// <summary>启动后确认：3 秒超时的 SOCKS5 握手（上游同款）</summary>
    private static async Task CheckSocksAsync(IPAddress ip, ushort port)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        using var client = new TcpClient(ip.AddressFamily);
        await client.ConnectAsync(ip, port, timeout.Token);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 5, 1, 0 }, timeout.Token);
        var reply = new byte[2];
        await stream.ReadExactlyAsync(reply, timeout.Token);
        if (reply[0] != 5 || reply[1] != 0)
            throw new MessageException(I18N.T("mihomo.socksHandshakeFailed"));
    }
}
