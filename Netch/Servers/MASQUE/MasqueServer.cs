using Netch.Models;

namespace Netch.Servers;

/// <summary>
///     MASQUE 节点（阶段 8）：sing-box ≥1.15 alpha 才支持（stable 1.14.x 启动明确报错，
///     拍板 Q7 默认：不为此引入预发布下载通道）
/// </summary>
public class MasqueServer : Server
{
    public override string Type { get; } = "MASQUE";

    public override string MaskedData()
    {
        return ProtoExtra.MasquePath ?? "/";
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
