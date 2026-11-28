namespace Netch.Interfaces;

/// <summary>
///     内核如何接管进程模式捕获到的 DNS 查询（Redirector 侧按此分派转发机制）
/// </summary>
public enum DnsTakeover
{
    /// <summary>不接管：Redirector 按用户设置直转上游（显式标记「DNS 未分流」）</summary>
    None,

    /// <summary>DNS 经 SOCKS 通道交内核 dns 模块分流（sing-box hijack-dns 形态）</summary>
    ViaSocks,

    /// <summary>DNS 直转内核 dns.listen 监听端口（mihomo 形态，P1 探针定案）</summary>
    ViaListener
}

public interface IDnsTakeoverProvider
{
    DnsTakeover DnsTakeover { get; }

    /// <summary>仅 DnsTakeover == ViaListener 时有效：dns.listen 的监听端口</summary>
    ushort? DnsListenPort { get; }
}
