using Netch.Models;

namespace Netch.Servers;

/// <summary>
///     TrustTunnel 节点（阶段 8）：mihomo 独占承接（sing-box 无此协议）
/// </summary>
public class TrustTunnelServer : Server
{
    public override string Type { get; } = "TrustTunnel";

    public override string MaskedData()
    {
        return Username.Length > 0 ? "auth" : ProtoExtra.TrustTunnelQuic == true ? "quic" : "tcp";
    }

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    /// <summary>TLS SNI（空=节点地址）</summary>
    public string? Host { get; set; }

    /// <summary>PEM 证书（TrustTunnel 支持 name-cert-verify 语义下的自定义证书）</summary>
    public string? Cert { get; set; }

    public override string? GetSni()
    {
        return string.IsNullOrWhiteSpace(Host) ? null : Host;
    }

    public override string GetTlsSecurity()
    {
        return "tls";
    }
}
