using System.Net;
using System.Text.Json;
using Netch.Controllers;
using Netch.Interfaces;
using Netch.Localization;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers;

/// <summary>
///     Xray 内核（2026-11-29 拍板 ⑤「Xray 和上游一致」）：内置 Xray 只接 XHTTP 节点，
///     不再兜底 tcp+http 伪装 / V2Ray Mux / mKCP / 明文 Trojan（那些归 mihomo 或明确报错）。
///     配置格式与 v2ray 同构（Xray-core 为 v2ray fork），复用 V2rayConfigUtils 生成；
///     自定义可执行文件（阶段 9 XrayConfig 模式）不受「仅 XHTTP」限制——那是 tcp+http 伪装、
///     开 Mux 节点经内置内核报错后的出路
/// </summary>
public class XrayController : Guard, IServerController
{
    private readonly bool _isCustomExecutable;

    /// <summary>内置传 null；阶段 9 自定义内核（XrayConfig 模式）传用户自己的 xray 路径</summary>
    public XrayController(string? executablePath = null) : base(executablePath ?? "xray.exe")
    {
        _isCustomExecutable = !string.IsNullOrWhiteSpace(executablePath);
    }

    protected override IEnumerable<string> StartedKeywords => new[] { "started" };

    protected override IEnumerable<string> FailedKeywords => new[] { "failed to", "not readable", "FATAL" };

    public override string Name => "Xray";

    /// <summary>内核归属（IsRunningChannel 按此比较；调度决策经 CoreSelector）</summary>
    public CoreKind Kind => CoreKind.Xray;

    public ushort? Socks5LocalPort { get; set; }

    public string? LocalAddress { get; set; }

    public virtual async Task<Socks5Server> StartAsync(Server s)
    {
        // 拍板 ⑤：与上游一致，内置 Xray 仅用于 XHTTP 节点；自定义可执行文件不受限
        if (!_isCustomExecutable && !CoreSelector.UsesXhttp(s))
            throw new MessageException(I18N.T("controller.xrayOnlyXhttp"));

        await using (var fileStream = new FileStream(Constants.TempConfig, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            await JsonSerializer.SerializeAsync(fileStream, await V2rayConfigUtils.GenerateClientConfigAsync(s), Global.NewCustomJsonSerializerOptions());
        }

        await StartGuardAsync("run -c ..\\data\\last.json");
        return new Socks5Server(IPAddress.Loopback.ToString(), this.Socks5LocalPort(), s.Hostname);
    }
}
