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

/// <summary>
///     运行态主实例的观测入站（阶段 7 统一测速口径）：只绑 127.0.0.1 的 socks 入站，
///     每节点一个用户名（密码每次启动随机、不落盘），按用户名直达对应出站
/// </summary>
public interface IDelayProbeProvider
{
    /// <summary>观测入站端口（127.0.0.1；未开启为 null——单节点 Xray 实例无观测面）</summary>
    ushort? ProbePort { get; }

    /// <summary>观测入站密码（每次启动随机生成，不落盘）</summary>
    string ProbeSecret { get; }
}
