using Netch.Models;
using Netch.Servers;
using Netch.Utils;

namespace Netch.Controls.DataForm;

/// <summary>
///     11 协议字段清单（06§A3：每条平移自旧 XxxForm 构造函数的 Create* 调用，旧文件删除前已逐条对照）。
///     Key 直接用旧控件 name（serverForm.&lt;key&gt; 词表 en=旧 remark 文案）。
/// </summary>
public static class ServerFormRegistry
{
    /// <summary>基类三字段：备注 / 地址:端口（同行）</summary>
    public static IEnumerable<FieldDescriptor> Common(Server _) =>
    [
        F.Text("remark", s => s.Remark, (s, v) => s.Remark = v as string ?? ""),
        F.Text("hostname", s => s.Hostname, (s, v) => s.Hostname = v as string ?? "", v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
        F.Text("port", s => s.Port.ToString(), (s, v) => s.Port = ushort.Parse(v as string ?? "0"), F.ValidatePort, 0.4),
    ];

    public static IReadOnlyDictionary<string, ServerFormDefinition> All { get; } = new Dictionary<string, ServerFormDefinition>
    {
        ["ExternalCli"] = Def<ExternalCliServer>("ExternalCli", s =>
        [
            ..Common(s),
            F.Text("externalCli.executable", x => ((ExternalCliServer)x).ProtoExtra.CliExecutable, (x, v) => ((ExternalCliServer)x).ProtoExtra.CliExecutable = v as string ?? "",
                v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
            F.Text("externalCli.arguments", x => ((ExternalCliServer)x).ProtoExtra.CliArguments, (x, v) => ((ExternalCliServer)x).ProtoExtra.CliArguments = v as string ?? ""),
            F.Text("externalCli.cliPort", x => ((ExternalCliServer)x).CliPort, (x, v) => ((ExternalCliServer)x).CliPort = v as ushort? ?? 1080),
        ]),

        ["SS"] = Def<ShadowsocksServer>("Shadowsocks", s =>
        [
            ..Common(s),
            F.Password("ss.password", x => ((ShadowsocksServer)x).Password, (x, v) => ((ShadowsocksServer)x).Password = v as string ?? "",
                v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
            F.Select("ss.encryptMethod", x => ((ShadowsocksServer)x).EncryptMethod, (x, v) => ((ShadowsocksServer)x).EncryptMethod = v as string ?? "",
                SSGlobal.EncryptMethods),
            F.Text("ss.plugin", x => ((ShadowsocksServer)x).Plugin, (x, v) => ((ShadowsocksServer)x).Plugin = v as string ?? ""),
            F.Text("ss.pluginOptions", x => ((ShadowsocksServer)x).PluginOption, (x, v) => ((ShadowsocksServer)x).PluginOption = v as string ?? ""),
        ]),

        ["SSR"] = Def<ShadowsocksRServer>("ShadowsocksR", s =>
        [
            ..Common(s),
            F.Password("ssr.password", x => ((ShadowsocksRServer)x).Password, (x, v) => ((ShadowsocksRServer)x).Password = v as string ?? "",
                v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
            F.Select("ssr.encryptMethod", x => ((ShadowsocksRServer)x).EncryptMethod, (x, v) => ((ShadowsocksRServer)x).EncryptMethod = v as string ?? "",
                SSRGlobal.EncryptMethods),
            F.Select("ssr.protocol", x => ((ShadowsocksRServer)x).Protocol, (x, v) => ((ShadowsocksRServer)x).Protocol = v as string ?? "",
                SSRGlobal.Protocols),
            F.Text("ssr.protocolParam", x => ((ShadowsocksRServer)x).ProtocolParam, (x, v) => ((ShadowsocksRServer)x).ProtocolParam = v as string ?? ""),
            F.Select("ssr.obfs", x => ((ShadowsocksRServer)x).OBFS, (x, v) => ((ShadowsocksRServer)x).OBFS = v as string ?? "",
                SSRGlobal.OBFSs),
            F.Text("ssr.obfsParam", x => ((ShadowsocksRServer)x).OBFSParam, (x, v) => ((ShadowsocksRServer)x).OBFSParam = v as string ?? ""),
        ]),

        ["SOCKS"] = Def<Socks5Server>("Socks5", s =>
        [
            ..Common(s),
            F.Text("socks5.username", x => ((Socks5Server)x).Username.ValueOrDefault(), (x, v) => ((Socks5Server)x).Username = v as string),
            F.Password("socks5.password", x => ((Socks5Server)x).Password.ValueOrDefault(), (x, v) => ((Socks5Server)x).Password = v as string),
            F.Select("socks5.version", x => ((Socks5Server)x).Version, (x, v) => ((Socks5Server)x).Version = v as string ?? "",
                SOCKSGlobal.Versions),
            F.Text("socks5.remoteHostname", x => ((Socks5Server)x).RemoteHostname.ValueOrDefault(), (x, v) => ((Socks5Server)x).RemoteHostname = v as string),
        ]),

        ["AmneziaWG"] = Def<AmneziaWGServer>("AmneziaWG", s =>
        [
            ..Common(s),
            F.Password("awg.privateKey", x => ((AmneziaWGServer)x).PrivateKey, (x, v) => ((AmneziaWGServer)x).PrivateKey = v as string ?? "",
                v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
            F.Text("awg.peerPublicKey", x => ((AmneziaWGServer)x).PeerPublicKey, (x, v) => ((AmneziaWGServer)x).PeerPublicKey = v as string ?? ""),
            F.Text("awg.preSharedKey", x => ((AmneziaWGServer)x).PreSharedKey, (x, v) => ((AmneziaWGServer)x).PreSharedKey = v as string ?? ""),
            F.Text("awg.localAddresses", x => ((AmneziaWGServer)x).LocalAddresses, (x, v) => ((AmneziaWGServer)x).LocalAddresses = v as string ?? "172.16.0.2"),
            F.Text("awg.reserved", x => ((AmneziaWGServer)x).ProtoExtra.WgReserved, (x, v) => ((AmneziaWGServer)x).ProtoExtra.WgReserved = v as string ?? ""),
            F.Text("awg.jc", x => ((AmneziaWGServer)x).ProtoExtra.AwgJc, (x, v) => ((AmneziaWGServer)x).ProtoExtra.AwgJc = v as int? ?? 0),
            F.Text("awg.jmin", x => ((AmneziaWGServer)x).ProtoExtra.AwgJmin, (x, v) => ((AmneziaWGServer)x).ProtoExtra.AwgJmin = v as int? ?? 0),
            F.Text("awg.jmax", x => ((AmneziaWGServer)x).ProtoExtra.AwgJmax, (x, v) => ((AmneziaWGServer)x).ProtoExtra.AwgJmax = v as int? ?? 0),
            F.Text("awg.s1", x => ((AmneziaWGServer)x).ProtoExtra.AwgS1, (x, v) => ((AmneziaWGServer)x).ProtoExtra.AwgS1 = v as int? ?? 0),
            F.Text("awg.s2", x => ((AmneziaWGServer)x).ProtoExtra.AwgS2, (x, v) => ((AmneziaWGServer)x).ProtoExtra.AwgS2 = v as int? ?? 0),
        ]),

        ["Naive"] = Def<NaiveServer>("Naive", s =>
        [
            ..Common(s),
            F.Text("naive.username", x => ((NaiveServer)x).Username, (x, v) => ((NaiveServer)x).Username = v as string ?? ""),
            F.Password("naive.password", x => ((NaiveServer)x).Password, (x, v) => ((NaiveServer)x).Password = v as string ?? ""),
            F.Text("naive.host", x => ((NaiveServer)x).Host, (x, v) => ((NaiveServer)x).Host = v as string ?? ""),
            F.Check("naive.quic", x => ((NaiveServer)x).ProtoExtra.NaiveQuic, (x, v) => ((NaiveServer)x).ProtoExtra.NaiveQuic = v as bool? ?? false),
        ]),

        ["MASQUE"] = Def<MasqueServer>("MASQUE", s =>
        [
            ..Common(s),
            F.Text("masque.username", x => ((MasqueServer)x).Username, (x, v) => ((MasqueServer)x).Username = v as string ?? ""),
            F.Password("masque.password", x => ((MasqueServer)x).Password, (x, v) => ((MasqueServer)x).Password = v as string ?? ""),
            F.Text("masque.host", x => ((MasqueServer)x).Host, (x, v) => ((MasqueServer)x).Host = v as string ?? ""),
            F.Text("masque.path", x => ((MasqueServer)x).ProtoExtra.MasquePath, (x, v) => ((MasqueServer)x).ProtoExtra.MasquePath = v as string ?? ""),
            F.Text("masque.headers", x => ((MasqueServer)x).ProtoExtra.MasqueHeaders, (x, v) => ((MasqueServer)x).ProtoExtra.MasqueHeaders = v as string ?? ""),
        ]),

        ["Mieru"] = Def<MieruServer>("Mieru", s =>
        [
            ..Common(s),
            F.Text("mieru.username", x => ((MieruServer)x).Username, (x, v) => ((MieruServer)x).Username = v as string ?? "",
                v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
            F.Password("mieru.password", x => ((MieruServer)x).Password, (x, v) => ((MieruServer)x).Password = v as string ?? "",
                v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
            F.Select("mieru.transport", x => ((MieruServer)x).ProtoExtra.MieruTransport, (x, v) => ((MieruServer)x).ProtoExtra.MieruTransport = v as string ?? "TCP",
                new List<string> { "TCP", "UDP" }),
            F.Text("mieru.portRange", x => ((MieruServer)x).ProtoExtra.MieruPortRange, (x, v) => ((MieruServer)x).ProtoExtra.MieruPortRange = v as string ?? ""),
            F.Select("mieru.multiplexing", x => ((MieruServer)x).ProtoExtra.MieruMultiplexing, (x, v) => ((MieruServer)x).ProtoExtra.MieruMultiplexing = v as string ?? "",
                new List<string> { "", "XTCP", "MULTIPLEX", "SMUX" }),
            F.Select("mieru.handshakeMode", x => ((MieruServer)x).ProtoExtra.MieruHandshakeMode, (x, v) => ((MieruServer)x).ProtoExtra.MieruHandshakeMode = v as string ?? "",
                new List<string> { "", "SINGLE_PORT_HANDSHAKE", "RANGE_PORT_HANDSHAKE" }),
            F.Text("mieru.trafficPattern", x => ((MieruServer)x).ProtoExtra.MieruTrafficPattern, (x, v) => ((MieruServer)x).ProtoExtra.MieruTrafficPattern = v as string ?? ""),
        ]),

        ["ShadowQUIC"] = Def<ShadowQUICServer>("ShadowQUIC", s =>
        [
            ..Common(s),
            F.Text("shadowquic.username", x => ((ShadowQUICServer)x).Username, (x, v) => ((ShadowQUICServer)x).Username = v as string ?? "",
                v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
            F.Password("shadowquic.password", x => ((ShadowQUICServer)x).Password, (x, v) => ((ShadowQUICServer)x).Password = v as string ?? "",
                v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
            F.Text("shadowquic.host", x => ((ShadowQUICServer)x).Host, (x, v) => ((ShadowQUICServer)x).Host = v as string ?? ""),
            F.Text("shadowquic.alpn", x => ((ShadowQUICServer)x).ProtoExtra.Alpn, (x, v) => ((ShadowQUICServer)x).ProtoExtra.Alpn = v as string ?? ""),
            F.Text("shadowquic.versions", x => ((ShadowQUICServer)x).ProtoExtra.ShadowQuicVersions, (x, v) => ((ShadowQUICServer)x).ProtoExtra.ShadowQuicVersions = v as string ?? ""),
            F.Check("shadowquic.udpOverStream", x => ((ShadowQUICServer)x).ProtoExtra.ShadowQuicUdpOverStream, (x, v) => ((ShadowQUICServer)x).ProtoExtra.ShadowQuicUdpOverStream = v as bool? ?? false),
            F.Check("shadowquic.zeroRtt", x => ((ShadowQUICServer)x).ProtoExtra.ShadowQuicZeroRtt, (x, v) => ((ShadowQUICServer)x).ProtoExtra.ShadowQuicZeroRtt = v as bool? ?? false),
        ]),

        ["TrustTunnel"] = Def<TrustTunnelServer>("TrustTunnel", s =>
        [
            ..Common(s),
            F.Text("trusttunnel.username", x => ((TrustTunnelServer)x).Username, (x, v) => ((TrustTunnelServer)x).Username = v as string ?? ""),
            F.Password("trusttunnel.password", x => ((TrustTunnelServer)x).Password, (x, v) => ((TrustTunnelServer)x).Password = v as string ?? ""),
            F.Text("trusttunnel.host", x => ((TrustTunnelServer)x).Host, (x, v) => ((TrustTunnelServer)x).Host = v as string ?? ""),
            F.Text("trusttunnel.alpn", x => ((TrustTunnelServer)x).ProtoExtra.Alpn, (x, v) => ((TrustTunnelServer)x).ProtoExtra.Alpn = v as string ?? ""),
            F.Text("trusttunnel.cert", x => ((TrustTunnelServer)x).Cert, (x, v) => ((TrustTunnelServer)x).Cert = v as string ?? ""),
            F.Check("trusttunnel.quic", x => ((TrustTunnelServer)x).ProtoExtra.TrustTunnelQuic, (x, v) => ((TrustTunnelServer)x).ProtoExtra.TrustTunnelQuic = v as bool? ?? false),
            F.Check("trusttunnel.healthCheck", x => ((TrustTunnelServer)x).ProtoExtra.TrustTunnelHealthCheck, (x, v) => ((TrustTunnelServer)x).ProtoExtra.TrustTunnelHealthCheck = v as bool? ?? false),
            F.Text("trusttunnel.maxConnections", x => ((TrustTunnelServer)x).ProtoExtra.TrustTunnelMaxConnections, (x, v) => ((TrustTunnelServer)x).ProtoExtra.TrustTunnelMaxConnections = v as int? ?? 0),
            F.Text("trusttunnel.minStreams", x => ((TrustTunnelServer)x).ProtoExtra.TrustTunnelMinStreams, (x, v) => ((TrustTunnelServer)x).ProtoExtra.TrustTunnelMinStreams = v as int? ?? 0),
            F.Text("trusttunnel.maxStreams", x => ((TrustTunnelServer)x).ProtoExtra.TrustTunnelMaxStreams, (x, v) => ((TrustTunnelServer)x).ProtoExtra.TrustTunnelMaxStreams = v as int? ?? 0),
        ]),

        ["SSH"] = Def<SSHServer>("SSH", s =>
        [
            ..Common(s),
            F.Text("ssh.user", x => ((SSHServer)x).User, (x, v) => ((SSHServer)x).User = v as string ?? ""),
            F.Password("ssh.password", x => ((SSHServer)x).Password, (x, v) => ((SSHServer)x).Password = v as string ?? ""),
            F.Password("ssh.privateKey", x => ((SSHServer)x).PrivateKey, (x, v) => ((SSHServer)x).PrivateKey = v as string ?? ""),
            F.Text("ssh.publicKey", x => ((SSHServer)x).PublicKey, (x, v) => ((SSHServer)x).PublicKey = v as string ?? ""),
        ]),

        ["Trojan"] = Def<TrojanServer>("Trojan", s =>
        [
            ..Common(s),
            F.Password("trojan.password", x => ((TrojanServer)x).Password, (x, v) => ((TrojanServer)x).Password = v as string ?? ""),
            F.Text("trojan.host", x => ((TrojanServer)x).Host, (x, v) => ((TrojanServer)x).Host = v as string ?? ""),
            F.Select("trojan.tlsSecure", x => ((TrojanServer)x).TLSSecureType, (x, v) => ((TrojanServer)x).TLSSecureType = v as string ?? "",
                VLESSGlobal.TLSSecure),
        ]),

        ["TUIC"] = Def<TUICServer>("TUIC", s =>
        [
            ..Common(s),
            F.Text("tuic.uuid", x => ((TUICServer)x).Uuid, (x, v) => ((TUICServer)x).Uuid = v as string ?? "",
                v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
            F.Password("tuic.password", x => ((TUICServer)x).Password, (x, v) => ((TUICServer)x).Password = v as string ?? ""),
            F.Text("tuic.host", x => ((TUICServer)x).Host, (x, v) => ((TUICServer)x).Host = v as string ?? ""),
            F.Select("tuic.congestionControl", x => ((TUICServer)x).CongestionControl, (x, v) => ((TUICServer)x).CongestionControl = v as string ?? "",
                TUICGlobal.CongestionControls),
            F.Select("tuic.udpRelayMode", x => ((TUICServer)x).UdpRelayMode, (x, v) => ((TUICServer)x).UdpRelayMode = v as string ?? "",
                TUICGlobal.UdpRelayModes),
            F.Text("tuic.alpn", x => ((TUICServer)x).Alpn, (x, v) => ((TUICServer)x).Alpn = v as string ?? ""),
        ]),

        ["VLESS"] = Def<VLESSServer>("VLESS", s =>
        [
            ..Common(s),
            ..VlessVmessCommon<VLESSServer>("vless.", x => (VLESSServer)(object)x),
        ]),

        ["VMess"] = Def<VMessServer>("VMess", s =>
        [
            ..Common(s),
            ..VlessVmessCommon<VMessServer>("vmess.", x => (VMessServer)(object)x),
                    F.Notice("vmess.muxNotice"),
        ]),

        ["WireGuard"] = Def<WireGuardServer>("WireGuard", s =>
        [
            ..Common(s),
            F.Text("wg.localAddresses", x => ((WireGuardServer)x).LocalAddresses, (x, v) => ((WireGuardServer)x).LocalAddresses = v as string ?? ""),
            F.Text("wg.peerPublicKey", x => ((WireGuardServer)x).PeerPublicKey, (x, v) => ((WireGuardServer)x).PeerPublicKey = v as string ?? ""),
            F.Password("wg.privateKey", x => ((WireGuardServer)x).PrivateKey, (x, v) => ((WireGuardServer)x).PrivateKey = v as string ?? ""),
            F.Text("wg.preSharedKey", x => ((WireGuardServer)x).PreSharedKey, (x, v) => ((WireGuardServer)x).PreSharedKey = v as string ?? ""),
            F.Text("wg.mtu", x => ((WireGuardServer)x).MTU.ToString(), (x, v) => ((WireGuardServer)x).MTU = int.Parse(v as string ?? "0"), F.ValidateInt, 0.4),
        ]),

        ["AnyTLS"] = Def<AnytlsServer>("AnyTLS", s =>
        [
            ..Common(s),
            F.Password("anytls.password", x => ((AnytlsServer)x).Password, (x, v) => ((AnytlsServer)x).Password = v as string ?? "",
                v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
            F.Text("anytls.host", x => ((AnytlsServer)x).Host, (x, v) => ((AnytlsServer)x).Host = v as string ?? ""),
        ]),

        ["ShadowTLS"] = Def<ShadowTLSServer>("ShadowTLS", s =>
        [
            ..Common(s),
            F.Password("shadowtls.password", x => ((ShadowTLSServer)x).Password, (x, v) => ((ShadowTLSServer)x).Password = v as string ?? "",
                v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
            F.Select("shadowtls.encryptMethod", x => ((ShadowTLSServer)x).EncryptMethod, (x, v) => ((ShadowTLSServer)x).EncryptMethod = v as string ?? "",
                SSGlobal.EncryptMethods),
            F.Text("shadowtls.host", x => ((ShadowTLSServer)x).Host, (x, v) => ((ShadowTLSServer)x).Host = v as string ?? ""),
            F.Select("shadowtls.version", x => ((ShadowTLSServer)x).ProtoExtra.ShadowTlsVersion?.ToString() ?? "3",
                (x, v) => ((ShadowTLSServer)x).ProtoExtra.ShadowTlsVersion = int.TryParse(v as string, out var sv) ? sv : 3,
                new List<string> { "2", "3" }),
            F.Text("shadowtls.tlsPassword", x => ((ShadowTLSServer)x).ProtoExtra.ShadowTlsPassword, (x, v) => ((ShadowTLSServer)x).ProtoExtra.ShadowTlsPassword = v as string ?? ""),
        ]),

        ["HTTP"] = Def<HttpServer>("HTTP", s =>
        [
            ..Common(s),
            F.Text("http.username", x => ((HttpServer)x).Username, (x, v) => ((HttpServer)x).Username = v as string ?? ""),
            F.Password("http.password", x => ((HttpServer)x).Password, (x, v) => ((HttpServer)x).Password = v as string ?? ""),
            F.Select("http.tls", x => ((HttpServer)x).TLSSecureType, (x, v) => ((HttpServer)x).TLSSecureType = v as string ?? "none",
                new List<string> { "none", "tls" }),
            F.Text("http.host", x => ((HttpServer)x).Host, (x, v) => ((HttpServer)x).Host = v as string ?? ""),
            F.Text("http.headers", x => ((HttpServer)x).ProtoExtra.HttpHeaders, (x, v) => ((HttpServer)x).ProtoExtra.HttpHeaders = v as string ?? ""),
            F.Text("http.alpn", x => ((HttpServer)x).ProtoExtra.Alpn, (x, v) => ((HttpServer)x).ProtoExtra.Alpn = v as string ?? ""),
            F.Text("http.fingerprint", x => ((HttpServer)x).ProtoExtra.Fingerprint, (x, v) => ((HttpServer)x).ProtoExtra.Fingerprint = v as string ?? ""),
            F.Check("http.allowInsecure", x => ((HttpServer)x).ProtoExtra.AllowInsecure, (x, v) => ((HttpServer)x).ProtoExtra.AllowInsecure = v as bool? ?? false),
        ]),

        ["Hysteria2"] = Def<Hysteria2Server>("Hysteria2", s =>
        [
            ..Common(s),
            F.Password("hy2.password", x => ((Hysteria2Server)x).Password, (x, v) => ((Hysteria2Server)x).Password = v as string ?? "",
                v => v.IsNullOrWhiteSpace() ? F.ErrorRequired : null),
            F.Text("hy2.host", x => ((Hysteria2Server)x).Host, (x, v) => ((Hysteria2Server)x).Host = v as string ?? ""),
            F.Text("hy2.upMbps", x => ((Hysteria2Server)x).UpMbps, (x, v) => ((Hysteria2Server)x).UpMbps = int.TryParse(v as string, out var up) ? up : 0,
                v => v is string su && (su.Length == 0 || int.TryParse(su, out _)) ? null : F.ErrorInt, 0.4),
            F.Text("hy2.downMbps", x => ((Hysteria2Server)x).DownMbps, (x, v) => ((Hysteria2Server)x).DownMbps = int.TryParse(v as string, out var down) ? down : 0,
                v => v is string sd && (sd.Length == 0 || int.TryParse(sd, out _)) ? null : F.ErrorInt, 0.4),
            F.Password("hy2.obfsPassword", x => ((Hysteria2Server)x).ObfsPassword, (x, v) => ((Hysteria2Server)x).ObfsPassword = v as string ?? ""),
        ]),
    };

    /// <summary>VLESS/VMess 共有字段组（两协议同名属性、选项表同源 VMessGlobal）</summary>
    private static IEnumerable<FieldDescriptor> VlessVmessCommon<TServer>(string prefix, Func<Server, TServer> cast) where TServer : VMessServer
    {
        yield return F.Text(prefix + "sni", x => cast(x).ServerName, (x, v) => cast(x).ServerName = v as string ?? "");

        var isVless = typeof(TServer) == typeof(VLESSServer);
        if (isVless)
        {
            yield return F.Text("vless.uuid", x => ((VLESSServer)(object)cast(x)).UserID,
                (x, v) => ((VLESSServer)(object)cast(x)).UserID = v as string ?? "");
            yield return F.Select("vless.flow", x => ((VLESSServer)(object)cast(x)).Flow,
                (x, v) => ((VLESSServer)(object)cast(x)).Flow = v as string ?? "", VLESSGlobal.FlowTypes);
            yield return F.Text("vless.fingerprint", x => ((VLESSServer)(object)cast(x)).Fingerprint,
                (x, v) => ((VLESSServer)(object)cast(x)).Fingerprint = v as string ?? "");
            yield return F.Text("vless.realityPublicKey", x => ((VLESSServer)(object)cast(x)).RealityPublicKey,
                (x, v) => ((VLESSServer)(object)cast(x)).RealityPublicKey = v as string ?? "");
            yield return F.Text("vless.realityShortId", x => ((VLESSServer)(object)cast(x)).RealityShortId,
                (x, v) => ((VLESSServer)(object)cast(x)).RealityShortId = v as string ?? "");
            yield return F.Text("vless.encryptMethod", x => ((VLESSServer)(object)cast(x)).EncryptMethod,
                (x, v) => ((VLESSServer)(object)cast(x)).EncryptMethod = string.IsNullOrWhiteSpace(v as string) ? "none" : v as string ?? "none");
        }
        else
        {
            yield return F.Text("vmess.userId", x => cast(x).UserID, (x, v) => cast(x).UserID = v as string ?? "");
            yield return F.Text("vmess.alterId", x => cast(x).AlterID.ToString(),
                (x, v) => cast(x).AlterID = int.Parse(v as string ?? "0"), F.ValidateInt, 0.4);
            yield return F.Select("vmess.encryptMethod", x => cast(x).EncryptMethod,
                (x, v) => cast(x).EncryptMethod = v as string ?? "", VMessGlobal.EncryptMethods);
        }

        yield return F.Select(prefix + "transferProtocol", x => cast(x).TransferProtocol,
            (x, v) => cast(x).TransferProtocol = v as string ?? "", VMessGlobal.TransferProtocols);
        yield return F.Select(prefix + "packetEncoding", x => cast(x).PacketEncoding,
            (x, v) => cast(x).PacketEncoding = v as string ?? "", VMessGlobal.PacketEncodings);
        yield return F.Select(prefix + "fakeType", x => cast(x).FakeType,
            (x, v) => cast(x).FakeType = v as string ?? "", VMessGlobal.FakeTypes);
        yield return F.Text(prefix + "host", x => cast(x).Host, (x, v) => cast(x).Host = v as string ?? "");
        yield return F.Text(prefix + "path", x => cast(x).Path, (x, v) => cast(x).Path = v as string ?? "");
        yield return F.Select(prefix + "quicSecurity", x => cast(x).QUICSecure,
            (x, v) => cast(x).QUICSecure = v as string ?? "", VMessGlobal.QUIC);
        yield return F.Text(prefix + "quicSecret", x => cast(x).QUICSecret, (x, v) => cast(x).QUICSecret = v as string ?? "");
        yield return F.Select(prefix + "useMux", x => cast(x).UseMux switch { null => "", true => "true", false => "false" },
            (x, v) => cast(x).UseMux = (v as string) switch { "true" => true, "false" => false, _ => null },
            new[] { "", "true", "false" });
        yield return F.Select(prefix + "tlsSecure", x => cast(x).TLSSecureType,
            (x, v) => cast(x).TLSSecureType = v as string ?? "", isVless ? VLESSGlobal.TLSSecure : VMessGlobal.TLSSecure);
    }

    private static ServerFormDefinition Def<T>(string type, Func<Server, IEnumerable<FieldDescriptor>> build) where T : Server
        => new() { ProtocolType = type, Fields = build(null!).ToList() };
}
