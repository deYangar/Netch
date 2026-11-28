using Netch.Models;

namespace Netch.Servers;

public class TrojanServer : Server
{
    private string _tlsSecureType = VLESSGlobal.TLSSecure[1];

    public override string Type { get; } = "Trojan";

    public override string MaskedData()
    {
        return "";
    }

    /// <summary>
    ///     密码
    /// </summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>
    ///     传输协议（阶段 8：空/tcp / ws / grpc / h2；Host 在 Trojan 语义为 SNI，伪装域名另起 RequestHost）
    /// </summary>
    public string? TransferProtocol { get; set; }

    /// <summary>grpc serviceName / ws path</summary>
    public string? Path { get; set; }

    /// <summary>传输层伪装域名（ws Host 头 / h2 host；空=用 SNI）</summary>
    public string? RequestHost { get; set; }

    /// <summary>
    ///     TLS SNI（历史字段：Trojan 无传输层时代 Host 即 SNI；语义保留）
    /// </summary>
    public string? Host { get; set; }

    /// <summary>
    ///     TLS 底层传输安全
    /// </summary>
    public string TLSSecureType
    {
        get => _tlsSecureType;
        set
        {
            if (value == "")
                value = VLESSGlobal.TLSSecure[1];

            _tlsSecureType = value;
        }
    }

    // Host 在 Trojan 语义为 TLS SNI（伪装域名字段随阶段 8 传输层支持另起 RequestHost）
    public override string? GetSni()
    {
        return string.IsNullOrWhiteSpace(Host) ? null : Host;
    }

    public override string GetNetwork()
    {
        if (string.IsNullOrWhiteSpace(TransferProtocol))
            return "tcp";

        return TransferProtocol switch
        {
            "" or "tcp" or "raw" => "tcp",
            "splithttp" => "xhttp",
            _ => TransferProtocol.ToLowerInvariant()
        };
    }

    public override string? GetRequestHost()
    {
        return string.IsNullOrWhiteSpace(RequestHost) ? null : RequestHost;
    }

    public override string? GetPath()
    {
        return string.IsNullOrWhiteSpace(Path) ? null : Path;
    }

    public override string GetTlsSecurity()
    {
        return TLSSecureType switch
        {
            "tls" => "tls",
            "reality" => "reality",
            _ => "none"
        };
    }
}