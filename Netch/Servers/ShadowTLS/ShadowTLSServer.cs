using Netch.Models;

namespace Netch.Servers;

/// <summary>
///     ShadowTLS 节点（阶段 8）：v1 → sing-box（mihomo 不支持，实测 #49 v3 通过）；
///     底层是一个 SS 通道（cipher/password），shadow-tls 握手参数走 ProtoExtra
/// </summary>
public class ShadowTLSServer : Server
{
    public override string Type { get; } = "ShadowTLS";

    public override string MaskedData()
    {
        var version = ProtoExtra.ShadowTlsVersion is >= 1 and <= 3 ? $"v{ProtoExtra.ShadowTlsVersion}" : "v3";
        return $"{version} / {EncryptMethod}";
    }

    /// <summary>SS 加密方式（shadow-tls 隧道内层）</summary>
    public string EncryptMethod { get; set; } = SSGlobal.EncryptMethods[4];

    /// <summary>SS 密码（隧道内层；shadow-tls 握手密码走 ProtoExtra.ShadowTlsPassword）</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>TLS SNI（shadow-tls 握手 host；空=节点地址）</summary>
    public string? Host { get; set; }

    public override string? GetSni()
    {
        return string.IsNullOrWhiteSpace(Host) ? null : Host;
    }
}
