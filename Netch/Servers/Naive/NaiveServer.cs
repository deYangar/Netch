using Netch.Models;

namespace Netch.Servers;

/// <summary>
///     NaiveProxy 节点（阶段 8）：sing-box 独占承接（libcronet 随官方包自带，P3 实测）
/// </summary>
public class NaiveServer : Server
{
    public override string Type { get; } = "Naive";

    public override string MaskedData()
    {
        return ProtoExtra.NaiveQuic == true ? "quic" : "https";
    }

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    /// <summary>TLS SNI（空=节点地址）</summary>
    public string? Host { get; set; }

    public override string? GetSni()
    {
        return string.IsNullOrWhiteSpace(Host) ? null : Host;
    }

    public override string GetTlsSecurity()
    {
        return "tls";
    }
}
