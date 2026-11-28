using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Netch.Controllers;
using Netch.Models;
using Netch.Models.Modes;
using Netch.Models.Modes.ProcessMode;
using Netch.Models.Modes.TunMode;
using Netch.Servers;

namespace Tests;

/// <summary>
///     内核路由矩阵（阶段 3 最终表，方案 §3.3；对标上游 CoreSelectorRoutesEveryProtocolAndCapabilityToExpectedCore）。
///     每行至少一个用例；TUN 回落与数据面回落单独成组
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

    #region Select 路由矩阵（阶段 3 最终表）

    [TestMethod]
    public void VlessXhttpSimpleForm_RoutesToMihomo()
    {
        // 简化形态：mode ∈ 值域、无 reality/flow/mux（extra/ECH/encryption 字段阶段 8 引入前恒通过）
        Assert.AreEqual(CoreKind.Mihomo,
            CoreSelector.Select(new VLESSServer { TransferProtocol = "xhttp", FakeType = "auto", TLSSecureType = "tls" }));
        Assert.AreEqual(CoreKind.Mihomo,
            CoreSelector.Select(new VLESSServer { TransferProtocol = "xhttp", FakeType = "stream-one", TLSSecureType = "none" }));
        Assert.AreEqual(CoreKind.Mihomo,
            CoreSelector.Select(new VLESSServer { TransferProtocol = "xhttp", FakeType = "packet-up", TLSSecureType = "tls" }));
    }

    [TestMethod]
    public void VlessXhttpNonSimpleForm_RoutesToXray()
    {
        // reality+xhttp、flow、mux、非法 mode → Xray（简化形态不成立）
        Assert.AreEqual(CoreKind.Xray,
            CoreSelector.Select(new VLESSServer { TransferProtocol = "xhttp", FakeType = "auto", TLSSecureType = "reality", RealityPublicKey = "pbk" }));
        Assert.AreEqual(CoreKind.Xray,
            CoreSelector.Select(new VLESSServer { TransferProtocol = "xhttp", FakeType = "auto", Flow = "xtls-rprx-vision" }));
        Assert.AreEqual(CoreKind.Xray,
            CoreSelector.Select(new VLESSServer { TransferProtocol = "xhttp", FakeType = "bogus" }));
        // VMess/Trojan/SS 的 xhttp 一律 Xray（上游只让 VLESS 走 mihomo 的 xhttp）
        Assert.AreEqual(CoreKind.Xray, CoreSelector.Select(new VMessServer { TransferProtocol = "xhttp" }));
        // UsesXhttp 含 Trojan/SS 形态（阶段 8 加传输层后生效）；当前无字段即不命中 → mihomo 默认
        Assert.AreEqual(CoreKind.Xray, CoreSelector.Select(new VLESSServer { TransferProtocol = "xhttp", FakeType = "stream-up", UseMux = true }));
    }

    [TestMethod]
    public void QuicTransport_RoutesToSingbox()
    {
        // 拍板 Q3 恢复：QUIC 传输带 TLS 由 sing-box 承载（实测 E10）
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new VMessServer { TransferProtocol = "quic" }));
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new VLESSServer { TransferProtocol = "quic", TLSSecureType = "tls" }));
    }

    [TestMethod]
    public void TrojanPlaintext_RoutesToSingbox()
    {
        // 明文 Trojan → sing-box（实测 T02 明文 ws 通过；拍板 ⑤ 后不再归 Xray）
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new TrojanServer { TLSSecureType = "none" }));
    }

    [TestMethod]
    public void VMessH2Plaintext_RoutesToSingbox()
    {
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new VMessServer { TransferProtocol = "h2", TLSSecureType = "none" }));
        // h2 + TLS → mihomo（实测 #55）
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new VMessServer { TransferProtocol = "h2", TLSSecureType = "tls" }));
    }

    [TestMethod]
    public void WireGuardDualStack_RoutesToSingbox()
    {
        Assert.AreEqual(CoreKind.Singbox, CoreSelector.Select(new WireGuardServer { LocalAddresses = "172.16.0.2, fdca:1::2" }));
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new WireGuardServer { LocalAddresses = "172.16.0.2" }));
    }

    [TestMethod]
    public void SsPluginQuicMode_RoutesToSingbox()
    {
        // mihomo 拒绝 mode=quic（实测 E2 #13）；sing-box 支持（生成器强制补 tls）
        Assert.AreEqual(CoreKind.Singbox,
            CoreSelector.Select(new ShadowsocksServer { Plugin = "v2ray-plugin", PluginOption = "mode=quic;tls" }));
        // 普通 v2ray-plugin/obfs 插件 → mihomo（实测 #12/#15）
        Assert.AreEqual(CoreKind.Mihomo,
            CoreSelector.Select(new ShadowsocksServer { Plugin = "v2ray-plugin", PluginOption = "mode=websocket;tls" }));
        Assert.AreEqual(CoreKind.Mihomo,
            CoreSelector.Select(new ShadowsocksServer { Plugin = "obfs-local", PluginOption = "obfs=http;obfs-host=example.com" }));
    }

    [TestMethod]
    public void SsRegular_RoutesToMihomo()
    {
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new ShadowsocksServer()));
    }

    [TestMethod]
    public void Anytls_Hysteria2_Tuic_VlessReality_RouteToMihomo()
    {
        // 新表：这些不再强制 sing-box（mihomo 生成器全支持；实测 #31/#32/#33/#36）
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new AnytlsServer()));
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new Hysteria2Server()));
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new TUICServer()));
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new VLESSServer { TLSSecureType = "reality", RealityPublicKey = "pbk" }));
    }

    [TestMethod]
    public void Ssr_Mkcp_TcpHttpCamouflage_RouteToMihomo()
    {
        // 拍板 Q2 恢复 SSR（经 mihomo）；mKCP 归 mihomo（拍板 ⑤）；tcp+http 伪装默认 mihomo 由生成器抛带出路错误
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new ShadowsocksRServer()));
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new VMessServer { TransferProtocol = "kcp" }));
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new VMessServer { TransferProtocol = "tcp", FakeType = "http" }));
    }

    [TestMethod]
    public void VlessXtls_TrojanXtls_RouteToUnsupported()
    {
        Assert.ThrowsExactly<MessageException>(
            () => CoreSelector.Select(new VLESSServer { TLSSecureType = "xtls" }));
        Assert.ThrowsExactly<MessageException>(
            () => CoreSelector.Select(new TrojanServer { TLSSecureType = "xtls" }));
    }

    [TestMethod]
    public void RegularServers_RouteToMihomo()
    {
        // Trojan TLS / VMess tcp/ws / VLESS tls / Socks5 / SSH / WireGuard 单栈 → mihomo
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new TrojanServer { TLSSecureType = "tls" }));
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new VMessServer { TransferProtocol = "ws", TLSSecureType = "tls" }));
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new VMessServer { TransferProtocol = "tcp", TLSSecureType = "tls" }));
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new VLESSServer { TLSSecureType = "tls" }));
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new Socks5Server()));
        Assert.AreEqual(CoreKind.Mihomo, CoreSelector.Select(new SSHServer()));
    }

    #endregion

    #region Decide（TUN 回落 + 数据面回落）

    [TestMethod]
    public void TunMode_MihomoCapableExpressible_FallsBackToSingbox()
    {
        // TUN 恒 sing-box：SS 可被 sing-box 表达 → 回落
        var decision = CoreSelector.Decide(new ShadowsocksServer(), MakeTunMode());
        Assert.AreEqual(CoreKind.Singbox, decision.Kind);
        Assert.IsFalse(decision.Downgraded);
    }

    [TestMethod]
    public void TunMode_MihomoCapableButInexpressible_KeepsKindAndMarksDowngraded()
    {
        // tcp+http 伪装 sing-box 表达不了 → 保持 mihomo + Downgraded（调用方断言报错）
        var decision = CoreSelector.Decide(new VMessServer { TransferProtocol = "tcp", FakeType = "http" }, MakeTunMode());
        Assert.AreEqual(CoreKind.Mihomo, decision.Kind);
        Assert.IsTrue(decision.Downgraded);
        Assert.AreNotEqual("", decision.ReasonKey);
    }

    [TestMethod]
    public void TunMode_XrayServer_KeepsKindAndMarksDowngraded()
    {
        var decision = CoreSelector.Decide(new VMessServer { TransferProtocol = "xhttp" }, MakeTunMode());
        Assert.AreEqual(CoreKind.Xray, decision.Kind);
        Assert.IsTrue(decision.Downgraded);
    }

    [TestMethod]
    public void ProcessMode_WithFilterDNS_RoutesMihomoBackToSingbox()
    {
        // 阶段 5 前：needs.Dns 的 mihomo 回落 sing-box
        var mode = new Redirector { FilterDNS = true };
        var decision = CoreSelector.Decide(new ShadowsocksServer(), mode);
        Assert.AreEqual(CoreKind.Singbox, decision.Kind);
        Assert.AreEqual("core.fallback.needDataPlane", decision.ReasonKey);
    }

    [TestMethod]
    public void ProcessMode_FilterDNSOff_KeepsMihomo()
    {
        var mode = new Redirector { FilterDNS = false };
        var decision = CoreSelector.Decide(new ShadowsocksServer(), mode);
        Assert.AreEqual(CoreKind.Mihomo, decision.Kind);
        Assert.AreEqual("", decision.ReasonKey);
    }

    [TestMethod]
    public void ProcessMode_WithPlainRules_KeepsMihomo()
    {
        // 阶段 6 收口：普通规则 mihomo 已承接（规则翻译），不再回落
        var mode = new Redirector { FilterDNS = false, Rules = new List<RouteRule> { new() { DomainSuffix = new List<string> { "example.com" } } } };
        var decision = CoreSelector.Decide(new ShadowsocksServer(), mode);
        Assert.AreEqual(CoreKind.Mihomo, decision.Kind);
        Assert.AreEqual("", decision.ReasonKey);
    }

    [TestMethod]
    public void ProcessMode_WithProtocolDimension_RoutesBackToSingbox()
    {
        // 永久回落条件：嗅探协议维度（E5）
        var mode = new Redirector { FilterDNS = false, Rules = new List<RouteRule> { new() { Protocol = new List<string> { "tls" }, Action = RouteRuleAction.Direct } } };
        var decision = CoreSelector.Decide(new ShadowsocksServer(), mode);
        Assert.AreEqual(CoreKind.Singbox, decision.Kind);
        Assert.AreEqual("core.fallback.unsupportedRules", decision.ReasonKey);
    }

    [TestMethod]
    public void ProcessMode_XrayOnlyServer_DecidesXray()
    {
        var decision = CoreSelector.Decide(new VMessServer { TransferProtocol = "xhttp", FakeType = "bogus" }, RedirectorMode());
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
        Assert.AreEqual("tcp", new TrojanServer().GetNetwork());
        Assert.AreEqual("tcp", new ShadowsocksServer().GetNetwork());
    }

    [TestMethod]
    public void GetSni_ReturnsPerProtocolHostSemantics()
    {
        var vmess = new VMessServer { ServerName = "sni.example.com", Host = "fake.example.com" };
        Assert.AreEqual("sni.example.com", vmess.GetSni());
        Assert.AreEqual("fake.example.com", vmess.GetRequestHost());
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
        // 三核通道齐全；mihomo 版本冒烟必须 -v（探针纪律：mihomo 无 version 子命令，误用会启动内核）
        Assert.IsTrue(CoreUpdater.Channels.ContainsKey("kernel.singbox"));
        Assert.IsTrue(CoreUpdater.Channels.ContainsKey("kernel.xray"));
        Assert.IsTrue(CoreUpdater.Channels.ContainsKey("kernel.mihomo"));
        Assert.AreEqual(CoreKind.Singbox, CoreUpdater.Channels["kernel.singbox"].Kind);
        Assert.AreEqual(CoreKind.Xray, CoreUpdater.Channels["kernel.xray"].Kind);
        Assert.AreEqual(CoreKind.Mihomo, CoreUpdater.Channels["kernel.mihomo"].Kind);
        Assert.AreEqual("version", CoreUpdater.Channels["kernel.singbox"].VersionArguments);
        Assert.AreEqual("version", CoreUpdater.Channels["kernel.xray"].VersionArguments);
        Assert.AreEqual("-v", CoreUpdater.Channels["kernel.mihomo"].VersionArguments);
        // mihomo 包内文件名不是 mihomo.exe
        Assert.AreEqual("mihomo-windows-amd64-v1.exe", CoreUpdater.Channels["kernel.mihomo"].ArchiveExeName);
    }

    #endregion

    #region 显示名

    [TestMethod]
    public void GetDisplayName_MapsSupportedKindsAndDashForUnsupported()
    {
        Assert.AreEqual("mihomo", CoreSelector.GetDisplayName(new ShadowsocksServer()));
        Assert.AreEqual("Xray", CoreSelector.GetDisplayName(new VMessServer { TransferProtocol = "xhttp" }));
        Assert.AreEqual("sing-box", CoreSelector.GetDisplayName(new TrojanServer { TLSSecureType = "none" }));
        Assert.AreEqual("—", CoreSelector.GetDisplayName(new VLESSServer { TLSSecureType = "xtls" }));
    }

    #endregion
}
