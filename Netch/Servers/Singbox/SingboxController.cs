using System.Net;
using System.Text.Json;
using Netch.Controllers;
using Netch.Interfaces;
using Netch.Models;
using Netch.Models.Modes.ProcessMode;
using Netch.Models.Modes.TunMode;
using Netch.Utils;

namespace Netch.Servers;

public class SingboxController : Guard, IServerController, IClashApiProvider, IMultiNodeController, IDnsTakeoverProvider, IDelayProbeProvider
{
    /// <summary>内置传 null；阶段 9 自定义内核（SingboxConfig 模式）传用户自己的 sing-box 路径</summary>
    public SingboxController(string? executablePath = null) : base(executablePath ?? "sing-box.exe")
    {
    }

    // 日志级别 warn（SingboxLog）下不再有 "started" 行，不能靠 StartedKeywords 判启动（等不到行=50s 超时误报）；
    // 启动判定立即放行，真实就绪校验由 TUNController（接口轮询）/Clash API 探活承接。
    // FATAL 失败检测不限启动态（Guard.ReadOutputAsync 标记 FatalAfterStart，2026-11-04 审查 C-4）：
    // 配置错误/端口冲突在放行后打出 FATAL 也能被抓住——编排层跳过看门狗重启循环直接报错
    protected override IEnumerable<string> StartedKeywords => Array.Empty<string>();

    protected override IEnumerable<string> FailedKeywords => new[] { "FATAL" };

    public override string Name => "sing-box";

    public ushort? Socks5LocalPort { get; set; }

    public string? LocalAddress { get; set; }

    /// <summary>
    ///     当前实例的节点出站 tag 到 Server 的映射（多节点模式）；
    ///     Clash API delay 测试按 tag 请求后经此回填 Server.Delay
    /// </summary>
    public IReadOnlyDictionary<string, Server> OutboundTagMap { get; protected set; } = new Dictionary<string, Server>();

    /// <summary>
    ///     进程模式的路由层规则（MainController 注入）：非空时生成 route.rules 并开启 Clash API
    /// </summary>
    public Redirector? Mode { get; set; }

    /// <summary>
    ///     TUN 模式（MainController 注入）：非空时配置追加 tun 入站（与 mixed 入站同进程合一），
    ///     路由规则/DNS 接管语义见 SingboxConfigUtils
    /// </summary>
    public TunMode? TunMode { get; set; }

    /// <summary>
    ///     Clash API 端口（一律开启：连接表观测/延迟测试/规则命中查询；仅绑 127.0.0.1 无暴露面）
    /// </summary>
    public ushort? ClashApiPort { get; protected set; }

    public bool MultiNode => OutboundTagMap.Count > 1;

    /// <summary>内核归属（IsRunningChannel 按此比较；调度决策经 CoreSelector）</summary>
    public CoreKind Kind => CoreKind.Singbox;

    /// <summary>DNS 经 SOCKS 通道交内核 dns 模块分流（hijack-dns，2026-11-18 方案）</summary>
    public DnsTakeover DnsTakeover => DnsTakeover.ViaSocks;

    public ushort? DnsListenPort => null;

    /// <summary>观测入站端口（阶段 7：运行态成员测活与单节点测试统一经此实测，127.0.0.1 only）</summary>
    public ushort? ProbePort { get; private set; }

    /// <summary>观测入站密码（每次启动随机生成，不落盘）</summary>
    public string ProbeSecret { get; private set; } = "";

    public virtual async Task<Socks5Server> StartAsync(Server s)
    {
        Dictionary<string, Server> tagMap;
        await using (var fileStream = new FileStream(Constants.TempConfig, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            SingboxConfig config;
            var groupServers = ServerHelper.CollectGroupServers(s);

            // Clash API 一律开启（EV-1）：单节点实例同样可观测连接表；
            // 只绑 127.0.0.1 空闲端口，无攻击面，每实例仅多占一个回环端口
            ClashApiPort = PortHelper.GetAvailablePort(PortType.TCP);
            (config, var map) = await SingboxConfigUtils.GenerateClientConfigAsync(groupServers, s, ClashApiPort, Mode, TunMode);
            tagMap = map;

            OutboundTagMap = tagMap;
            AddProbeInbound(config, tagMap.Keys.ToList());
            await JsonSerializer.SerializeAsync(fileStream, config, Global.NewCustomJsonSerializerOptions());
        }

        await StartGuardAsync("run -c ..\\data\\last.json");
        return new Socks5Server(IPAddress.Loopback.ToString(), this.Socks5LocalPort(), s.Hostname);
    }

    /// <summary>
    ///     观测入站（阶段 7 统一测速口径）：socks 入站 + 每节点一个用户名（密码随机不落盘），
    ///     auth_user 规则插在规则链最前（sniff 之前，匹配即直达对应出站）——
    ///     运行中任意成员随时可经主程序实测，与临时测速实例同一计时口径
    /// </summary>
    private void AddProbeInbound(SingboxConfig config, List<string> tags)
    {
        ProbePort = PortHelper.GetAvailablePort(PortType.TCP);
        ProbeSecret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

        config.Inbounds.Add(new
        {
            type = "socks",
            tag = "probe-in",
            listen = "127.0.0.1",
            listen_port = ProbePort.Value,
            users = tags.Select(tag => new { username = tag, password = ProbeSecret }).ToArray()
        });

        // 观测规则置最前（在 sniff 与用户规则之前；探测流量无需嗅探）
        var index = 0;
        foreach (var tag in tags)
        {
            config.Route.Rules.Insert(index++, new SingboxRouteRule
            {
                Inbound = new List<string> { "probe-in" },
                AuthUser = new List<string> { tag },
                Outbound = tag
            });
        }
    }
}
