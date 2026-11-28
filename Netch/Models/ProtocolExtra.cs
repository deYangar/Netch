using System.Text.Json.Serialization;

namespace Netch.Models;

/// <summary>
///     协议通用扩展字段（对齐上游 ProtocolExtraItem，阶段 8）：只放通用与新增字段，
///     存量协议自有字段原位不动（TUIC 的 CongestionControl、VMess 的 AlterID 等保持协议类属性）。
///     存量 settings.json 没有该字段，反序列化即默认值零迁移；旧版本读新数据忽略未知字段
/// </summary>
public class ProtocolExtra
{
    // ── 通用（全 TLS 协议）──

    /// <summary>节点级跳过证书校验（Clash: skip-cert-verify；null = 跟随全局 V2RayConfig.AllowInsecure）</summary>
    public bool? AllowInsecure { get; set; }

    /// <summary>TLS ALPN，逗号分隔</summary>
    public string? Alpn { get; set; }

    /// <summary>uTLS 指纹（VLESS 有同名自有属性，其余协议用这里）</summary>
    public string? Fingerprint { get; set; }

    /// <summary>UDP over TCP（SOCKS5/SS；sing-box udp_over_tcp、mihomo udp-over-tcp v2）</summary>
    public bool? Uot { get; set; }

    /// <summary>自定义 PEM 证书（命中即路由 sing-box）</summary>
    public string? Cert { get; set; }

    /// <summary>ECH 配置（mihomo 无法保真，命中路由 sing-box/Xray）</summary>
    public string? EchConfigList { get; set; }

    /// <summary>ECH 查询形态（仅 Xray 级支持）</summary>
    public string? EchForceQuery { get; set; }

    // ── VLESS ──

    /// <summary>VLESS encryption（后量子值交给 mihomo/sing-box 时抛，实测 E2/E11）</summary>
    public string? VlessEncryption { get; set; }

    /// <summary>REALITY SpiderX（仅 Xray 级）</summary>
    public string? SpiderX { get; set; }

    /// <summary>REALITY 后量子验证（仅 Xray 级）</summary>
    public string? Mldsa65Verify { get; set; }

    /// <summary>xhttp extra（仅 Xray 级）</summary>
    public string? Extra { get; set; }

    // ── Hysteria2 ──

    /// <summary>混淆类型：none / salamander / gecko</summary>
    public string? Obfs { get; set; }

    /// <summary>端口跳跃范围（mihomo ports / sing-box server_ports；支持 min-max 区间写法）</summary>
    public string? Ports { get; set; }

    /// <summary>跳频间隔（&lt;5s 由 sing-box 承接，实测 B.1 #3/S29）</summary>
    public string? HopInterval { get; set; }

    /// <summary>跳频间隔上限（mihomo 不支持，命中路由 sing-box）</summary>
    public string? HopIntervalMax { get; set; }

    /// <summary>BBR profile（mihomo 不支持，命中路由 sing-box）</summary>
    public string? BbrProfile { get; set; }

    public string? GeckoMinPacketSize { get; set; }

    public string? GeckoMaxPacketSize { get; set; }

    // ── TUIC ──

    public bool? TuicReduceRtt { get; set; }

    public bool? TuicDisableSni { get; set; }

    // ── AnyTLS ──

    public int? AnyTlsIdleSessionCheckIntervalSeconds { get; set; }

    public int? AnyTlsIdleSessionTimeoutSeconds { get; set; }

    public int? AnyTlsMinIdleSession { get; set; }

    // ── WireGuard ──

    /// <summary>保留字段（3 个 0-255 值；现在是「留痕忽略」改保留，Clash 解析 reserved）</summary>
    public string? WgReserved { get; set; }

    // ── SSH ──

    public string? SshPrivateKeyPassphrase { get; set; }

    public string? SshHostKeyAlgorithms { get; set; }

    /// <summary>自定义 client version（mihomo 不支持，命中路由 sing-box）</summary>
    public string? SshClientVersion { get; set; }

    // ── NaiveProxy ──

    public int? InsecureConcurrency { get; set; }

    public bool? NaiveQuic { get; set; }

    // ── MASQUE ──

    public string? MasquePath { get; set; }

    /// <summary>每行一个 Name: Value（HTTP 协议同样用这里）</summary>
    public string? MasqueHeaders { get; set; }

    // ── ShadowTLS ──

    public int? ShadowTlsVersion { get; set; }

    public string? ShadowTlsPassword { get; set; }

    // ── TrustTunnel ──

    public bool? TrustTunnelQuic { get; set; }

    public bool? TrustTunnelHealthCheck { get; set; }

    public string? TrustTunnelNameCertVerify { get; set; }

    public int? TrustTunnelMaxConnections { get; set; }

    public int? TrustTunnelMinStreams { get; set; }

    public int? TrustTunnelMaxStreams { get; set; }

    // ── Mieru ──

    public string? MieruTransport { get; set; }

    public string? MieruPortRange { get; set; }

    public string? MieruMultiplexing { get; set; }

    public string? MieruHandshakeMode { get; set; }

    public string? MieruTrafficPattern { get; set; }

    // ── ShadowQUIC ──

    public string? ShadowQuicVersions { get; set; }

    public bool? ShadowQuicUdpOverStream { get; set; }

    public bool? ShadowQuicZeroRtt { get; set; }

    public int? ShadowQuicKeepAliveInterval { get; set; }

    public int? ShadowQuicCwnd { get; set; }

    public int? ShadowQuicMaxDatagramFrameSize { get; set; }

    public int? ShadowQuicMaxOpenStreams { get; set; }

    public int? ShadowQuicRecvWindowConn { get; set; }

    public int? ShadowQuicRecvWindow { get; set; }

    public bool? ShadowQuicDisableMtuDiscovery { get; set; }

    // ── AmneziaWG ──

    public int? AwgVersion { get; set; }

    public int? AwgJc { get; set; }

    public int? AwgJmin { get; set; }

    public int? AwgJmax { get; set; }

    public int? AwgS1 { get; set; }

    public int? AwgS2 { get; set; }

    public int? AwgS3 { get; set; }

    public int? AwgS4 { get; set; }

    public string? AwgH1 { get; set; }

    public string? AwgH2 { get; set; }

    public string? AwgH3 { get; set; }

    public string? AwgH4 { get; set; }

    public string? AwgI1 { get; set; }

    public string? AwgI2 { get; set; }

    public string? AwgI3 { get; set; }

    public string? AwgI4 { get; set; }

    public string? AwgI5 { get; set; }

    public string? AwgHeaderProtectionKey { get; set; }

    public string? AwgContentPaddingAddition { get; set; }

    public string? AwgRekeyAfterTime { get; set; }

    public string? AwgRekeyTimeout { get; set; }

    public string? AwgRejectAfterTime { get; set; }

    public string? AwgKeepaliveTimeout { get; set; }

    public string? AwgMaxHandshakeAttempts { get; set; }

    public bool? AwgRandomTrailers { get; set; }

    public bool? AwgDisableCookies { get; set; }

    // ── HTTP 协议头（新协议 HTTP 用；每行一个 Name: Value）──

    public string? HttpHeaders { get; set; }

    // ── 按协议自定义内核（阶段 9）──

    public string? CustomCoreId { get; set; }

    public string? CliExecutable { get; set; }

    public string? CliArguments { get; set; }
}
