using Netch.Models;

namespace Netch.Servers;

/// <summary>
///     ShadowQUIC 节点（阶段 8）：mihomo 独占承接；QUIC 版本/cwnd 等走 ProtoExtra
/// </summary>
public class ShadowQUICServer : Server
{
    public override string Type { get; } = "ShadowQUIC";

    public override string MaskedData()
    {
        return ProtoExtra.ShadowQuicVersions ?? "quic";
    }

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    /// <summary>TLS SNI（空=节点地址）</summary>
    public string? Host { get; set; }

    public override string? GetSni()
    {
        return string.IsNullOrWhiteSpace(Host) ? null : Host;
    }
}
