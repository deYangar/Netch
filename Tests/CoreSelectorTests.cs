using Microsoft.VisualStudio.TestTools.UnitTesting;
using Netch.Controllers;
using Netch.Models;
using Netch.Models.Modes;
using Netch.Models.Modes.ProcessMode;
using Netch.Models.Modes.TunMode;
using Netch.Servers;

namespace Tests;

/// <summary>
///     内核路由矩阵回归（阶段 1：行为与阶段 0 的 CreateServerController 完全一致）。
///     矩阵行 = CoreSelector.Select 的每一类判定，每行至少一个用例
/// </summary>
[TestClass]
public class CoreSelectorTests
{
    private static Redirector RedirectorMode()
    {
        return new Redirector();
    }

    private static TunMode MakeTunMode()
    {
        return new TunMode();
    }

    #region Select 路由矩阵（与阶段 0 switch 逐行对应）

    [TestMethod]
    public void VlessXhttp_RoutesToXray()
    {
        var s = new VLESSServer { TransferProtocol = "xhttp" };
        Assert.AreEqual(CoreKind.Xray, CoreSelector.Select(s));
    }

    [TestMethod]
    public void VMessXhttp_RoutesToXray()
    {
        var s = new VMessServer { TransferProtocol = "xhttp" };
        Assert.AreEqual(CoreKind.Xray, CoreSelector.Select(s));
    }

    [TestMethod]
    public void Anytls_Hysteria2_Tuic_RouteToSingbox()
    {
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new AnytlsServer()));
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new Hysteria2Server()));
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new TUICServer()));
    }

    [TestMethod]
    public void VlessReality_RoutesToSingbox()
    {
        var s = new VLESSServer { TLSSecureType = "reality" };
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(s));
    }

    [TestMethod]
    public void Ssr_RoutesToUnsupported()
    {
        // 阶段 1 维持 10-31 拍板 A（SSR 抛不支持）；阶段 8 恢复时改 Mihomo
        var s = new ShadowsocksRServer();
        Assert.ThrowsExactly<MessageException>(() => CoreSelector.Select(s));
    }

    [TestMethod]
    public void VlessXtls_TrojanXtls_VMessQuic_RouteToUnsupported()
    {
        Assert.ThrowsExactly<MessageException>(
            () => CoreSelector.Select(new VLESSServer { TLSSecureType = "xtls" }));
        Assert.ThrowsExactly<MessageException>(
            () => CoreSelector.Select(new TrojanServer { TLSSecureType = "xtls" }));
        Assert.ThrowsExactly<MessageException>(
            () => CoreSelector.Select(new VMessServer { TransferProtocol = "quic" }));
    }

    [TestMethod]
    public void VMessTcpHttpCamouflage_RoutesToXray()
    {
        var s = new VMessServer { TransferProtocol = "tcp", FakeType = "http" };
        Assert.AreEqual(CoreKind.Xray, CoreSelector.Select(s));
    }

    [TestMethod]
    public void VMessKcp_RoutesToXray()
    {
        var s = new VMessServer { TransferProtocol = "kcp" };
        Assert.AreEqual(CoreKind.Xray, CoreSelector.Select(s));
    }

    [TestMethod]
    public void TrojanPlaintext_RoutesToXray()
    {
        var s = new TrojanServer { TLSSecureType = "none" };
        Assert.AreEqual(CoreKind.Xray, CoreSelector.Select(s));
    }

    [TestMethod]
    public void RegularServers_RouteToSingbox()
    {
        // SS / Trojan TLS / VMess ws / VLESS tls / Socks5 / SSH / WireGuard 兜底 sing-box
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new ShadowsocksServer()));
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new TrojanServer { TLSSecureType = "tls" }));
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new VMessServer { TransferProtocol = "ws" }));
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new VLESSServer { TLSSecureType = "tls" }));
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new Socks5Server()));
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new SSHServer()));
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new WireGuardServer()));
    }

    #endregion

    #region Decide（阶段 1：S3 只处理 TUN）

    [TestMethod]
    public void TunMode_WithSingboxExpressibleServer_DecidesSingbox()
    {
        var decision = CoreSelector.Decide(new ShadowsocksServer(), MakeTunMode());
        Assert.AreEqual(CoreKind.Singbox, decision.Kind);
    }

    [TestMethod]
    public void TunMode_WithXrayOnlyServer_KeepsKindAndMarksDowngraded()
    {
        // TUN 恒 sing-box：不可回落时保持原判 + Downgraded（调用方断言 Singbox 报错，行为与阶段 0 一致）
        var decision = CoreSelector.Decide(new VMessServer { TransferProtocol = "kcp" }, MakeTunMode());
        Assert.AreEqual(CoreKind.Xray, decision.Kind);
        Assert.IsTrue(decision.Downgraded);
        Assert.AreNotEqual("", decision.ReasonKey);
    }

    [TestMethod]
    public void ProcessMode_RegularServer_DecidesSingboxWithoutReason()
    {
        var decision = CoreSelector.Decide(new ShadowsocksServer(), RedirectorMode());
        Assert.AreEqual(CoreKind.Singbox, decision.Kind);
        Assert.AreEqual("", decision.ReasonKey);
        Assert.IsFalse(decision.Downgraded);
    }

    [TestMethod]
    public void ProcessMode_XrayOnlyServer_DecidesXray()
    {
        var decision = CoreSelector.Decide(new VMessServer { TransferProtocol = "xhttp" }, RedirectorMode());
        Assert.AreEqual(CoreKind.Xray, decision.Kind);
        Assert.IsFalse(decision.Downgraded);
    }

    #endregion

    #region 访问器

    [TestMethod]
    public void GetNetwork_NormalizesTcpAndSplithttp()
    {
        Assert.AreEqual("tcp", new VMessServer().GetNetwork());
        Assert.AreEqual("tcp", new VMessServer { TransferProtocol = "tcp" }.GetNetwork());
        Assert.AreEqual("xhttp", new VMessServer { TransferProtocol = "xhttp" }.GetNetwork());
        Assert.AreEqual("ws", new VMessServer { TransferProtocol = "ws" }.GetNetwork());
        // 非 VMess/VLESS 协议默认 tcp（Trojan/SS 等现无传输层字段）
        Assert.AreEqual("tcp", new TrojanServer().GetNetwork());
        Assert.AreEqual("tcp", new ShadowsocksServer().GetNetwork());
    }

    [TestMethod]
    public void GetSni_ReturnsPerProtocolHostSemantics()
    {
        // VMess/VLESS：ServerName 是 SNI，Host 是伪装域名
        var vmess = new VMessServer { ServerName = "sni.example.com", Host = "fake.example.com" };
        Assert.AreEqual("sni.example.com", vmess.GetSni());
        Assert.AreEqual("fake.example.com", vmess.GetRequestHost());
        // Trojan/AnyTLS/TUIC/Hysteria2：Host 即 SNI
        Assert.AreEqual("host.example.com", new TrojanServer { Host = "host.example.com" }.GetSni());
        Assert.IsNull(new TrojanServer { Host = "" }.GetSni());
        Assert.AreEqual("a.example.com", new AnytlsServer { Host = "a.example.com" }.GetSni());
    }

    [TestMethod]
    public void GetTlsSecurity_MapsSecurityLayer()
    {
        Assert.AreEqual("none", new VMessServer().GetTlsSecurity());
        Assert.AreEqual("tls", new VMessServer { TLSSecureType = "tls" }.GetTlsSecurity());
        Assert.AreEqual("reality", new VLESSServer { TLSSecureType = "reality" }.GetTlsSecurity());
        // Trojan 默认 tls；AnyTLS/TUIC/Hysteria2 恒 tls
        Assert.AreEqual("tls", new TrojanServer().GetTlsSecurity());
        Assert.AreEqual("tls", new AnytlsServer().GetTlsSecurity());
        Assert.AreEqual("none", new ShadowsocksServer().GetTlsSecurity());
    }

    [TestMethod]
    public void GetAlpn_SplitsTuicAlpn()
    {
        Assert.IsNull(new TUICServer { Alpn = null }.GetAlpn());
        var list = new TUICServer { Alpn = "h3,h3-29" }.GetAlpn();
        Assert.IsNotNull(list);
        Assert.AreEqual(2, list.Count);
        Assert.AreEqual("h3", list[0]);
        Assert.AreEqual("h3-29", list[1]);
    }

    [TestMethod]
    public void GetFlow_ReturnsVlessFlowOrNull()
    {
        Assert.IsNull(new VLESSServer { Flow = "" }.GetFlow());
        Assert.AreEqual("xtls-rprx-vision", new VLESSServer { Flow = "xtls-rprx-vision" }.GetFlow());
        Assert.IsNull(new VMessServer().GetFlow());
    }

    #endregion

    #region 内核通道

    [TestMethod]
    public void Channels_TableIsCompleteAndConsistent()
    {
        // 通道表登记完整（阶段 3 加 mihomo：Kind=Mihomo、VersionArguments=-v）
        Assert.IsTrue(CoreUpdater.Channels.ContainsKey("kernel.singbox"));
        Assert.IsTrue(CoreUpdater.Channels.ContainsKey("kernel.xray"));
        Assert.AreEqual(CoreKind.Singbox, CoreUpdater.Channels["kernel.singbox"].Kind);
        Assert.AreEqual(CoreKind.Xray, CoreUpdater.Channels["kernel.xray"].Kind);
        // 版本冒烟参数：sing-box/xray 用 version 子命令（mihomo 落地时必须是 -v，探针纪律）
        Assert.AreEqual("version", CoreUpdater.Channels["kernel.singbox"].VersionArguments);
        Assert.AreEqual("version", CoreUpdater.Channels["kernel.xray"].VersionArguments);
    }

    [TestMethod]
    public void GetDisplayName_MapsSupportedKindsAndDashForUnsupported()
    {
        Assert.AreEqual("sing-box", CoreSelector.GetDisplayName(new ShadowsocksServer()));
        Assert.AreEqual("Xray", CoreSelector.GetDisplayName(new VMessServer { TransferProtocol = "kcp" }));
        Assert.AreEqual("—", CoreSelector.GetDisplayName(new ShadowsocksRServer()));
    }

    #endregion
}
