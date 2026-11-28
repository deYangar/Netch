using Netch.Models;

namespace Netch.Servers;

/// <summary>
///     HTTP 代理节点（阶段 8）：默认 mihomo；多值 header/ALPN/指纹 → sing-box
/// </summary>
public class HttpServer : Server
{
    public override string Type { get; } = "HTTP";

    public override string MaskedData()
    {
        return Username.Length > 0 ? "auth" : TLSSecureType == "tls" ? "https" : "http";
    }

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    /// <summary>TLS SNI（https 形态；空=节点地址）</summary>
    public string? Host { get; set; }

    /// <summary>https / none</summary>
    public string TLSSecureType { get; set; } = "none";

    public bool Auth()
    {
        return Username.Length > 0;
    }

    public override string? GetSni()
    {
        return string.IsNullOrWhiteSpace(Host) ? null : Host;
    }

    public override string GetTlsSecurity()
    {
        return TLSSecureType == "tls" ? "tls" : "none";
    }
}
