using Netch.Controllers;
using Netch.Interfaces;
using Netch.Localization;
using Netch.Models;
using Netch.Models.Modes;
using Netch.Models.Modes.ProcessMode;
using Netch.Models.Modes.TunMode;
using Netch.Services;
using Netch.Servers.Mihomo;
using Netch.Utils;

namespace Netch.Servers;

/// <summary>
///     内核三态（阶段 9 起四态）：调度与测速分桶、通道表、UI 显示共用
/// </summary>
public enum CoreKind
{
    Singbox,
    Mihomo,
    Xray,
    ExternalCli
}

/// <summary>
///     调度决策：kind + 原因词条键（ReasonKey 非默认时 UI 内核指示器显示原因）+ 是否降级
/// </summary>
/// <param name="Kind">选中的内核</param>
/// <param name="ReasonKey">非默认判定原因的词条键（如回落原因）；空串 = 默认决策无特殊原因</param>
/// <param name="Downgraded">kind 与模式/节点理想内核不一致（回落失败保持原判等）</param>
public sealed record CoreDecision(CoreKind Kind, string ReasonKey = "", bool Downgraded = false, Netch.Models.CustomCore? CustomCore = null);

/// <summary>
///     内核路由策略（2026-10-31 拍板去手选，全自动；2026-11-29 起跟随上游三核）。
///     S1 External CLI / S2 自定义内核（阶段 9）；S3 模式数据面闸门；S4 节点特性（上游决策树）；
///     S5 数据面能力校验逐级回落；S6 禁用/缺失显式报错；S7 原因落日志。
///     内核禁用闭环（R 线 §4.4）：外部资源页禁用的内核，任何路由路径都不再实例化
/// </summary>
public static class CoreSelector
{
    /// <summary>xhttp 的合法 mode 值域（VLESS 简化形态判定用，上游 Constants.XhttpMode 同款）</summary>
    private static readonly HashSet<string> XhttpModes = new(StringComparer.Ordinal)
    {
        "", "none", "auto", "packet-up", "stream-up", "stream-one"
    };

    /// <summary>节点是否使用 XHTTP 传输（VMess/VLESS/Trojan/SS + network=xhttp；上游 UsesXhttp 同款）</summary>
    public static bool UsesXhttp(Server server)
    {
        return server.GetNetwork() == "xhttp" && server is VLESSServer or VMessServer or TrojanServer or ShadowsocksServer;
    }

    /// <summary>
    ///     VLESS「简化形态」判定（§1.1 的 8 条，MihomoConfig.CanUseMihomoXhttp；extra/ECH/
    ///     VLESS encryption 字段阶段 8 引入，未配置即通过）
    /// </summary>
    internal static bool CanUseMihomoXhttp(VLESSServer server)
    {
        return MihomoConfig.CanUseMihomoXhttp(server);
    }

    /// <summary>
    ///     仅看节点特性（= 上游 SelectBuiltInCore，2026-11-29 拍板 ⑤：Xray 和上游一致只接 XHTTP）：
    ///     ① xhttp → VLESS 简化形态给 mihomo，其余给 Xray；② 命中「mihomo 表达不了」→ sing-box；
    ///     ③ 其余全部 → mihomo（默认）。SSR/xtls 维持明确报不支持
    /// </summary>
    public static CoreKind Select(Server server)
    {
        // VLESS xtls / Trojan xtls（旧 flow xtls-rprx-direct，10-31 结论维持）：明确报不再支持
        if (server is VLESSServer { TLSSecureType: "xtls" } or TrojanServer { TLSSecureType: "xtls" })
            throw new MessageException(I18N.TF("controller.serverType0NotSupported", server.Type));

        // ① xhttp 优先于安全层判定：reality+xhttp 组合仅 Xray 同时支持两种能力（sing-box 无 xhttp 传输）
        if (UsesXhttp(server))
        {
            if (server is VLESSServer vless && CanUseMihomoXhttp(vless))
                return CoreKind.Mihomo;
            return CoreKind.Xray;
        }

        // ② 上游 UsesSingbox 的「mihomo 表达不了」清单（阶段 3 现有字段可判定的子集；
        //    Naive/MASQUE/自定义 PEM/UoT/Hysteria2 增量/ShadowTLS v1/SSH client-version 随阶段 8 补入）
        if (UsesSingbox(server))
            return CoreKind.Singbox;

        // ③ 其余全部 → mihomo（默认）。tcp+http 伪装、开 V2Ray Mux 也在这里（拍板 ⑤）：
        //    由 MihomoConfig.ConfigureV2ray 的「不支持即抛」给出指向出路的明确错误，内置 Xray 不再兜底
        return CoreKind.Mihomo;
    }

    /// <summary>
    ///     上游 UsesSingbox 触发条件（逐条都是 mihomo 缺的能力；实测依据见附录 B）：
    ///     阶段 3 实现现有字段可判定的子集，其余随阶段 8 的新字段/新协议补入
    /// </summary>
    private static bool UsesSingbox(Server server)
    {
        switch (server)
        {
            // QUIC 传输带 TLS 由 sing-box 承载（实测 E10：sing-box 1.14.4 支持 transport quic；
            // 裸 QUIC 无 TLS 两核都不支持——生成器 sing-box 侧报 TLS required）
            case VMessServer or VLESSServer or TrojanServer when server.GetNetwork() == "quic":
                return true;

            // 明文 Trojan：非 sing-box 经典支持形态之外的由 mihomo 接（实测 T02：sing-box 支持明文 ws Trojan）
            case TrojanServer { TLSSecureType: "none" }:
                return true;

            // VMess h2 且无 TLS：sing-box 支持明文 http 传输（实测 T05），mihomo 的 h2 走 TLS 才有意义
            case VMessServer { TransferProtocol: "h2", TLSSecureType: "none" }:
                return true;

            // WireGuard 双栈接口地址（上游：混用 v4+v6 → sing-box）
            case WireGuardServer wg:
                return HasDualStackInterfaceAddress(wg);

            // SS 插件 mode=quic：mihomo 拒绝（实测 E2 #13），sing-box 支持且生成时强制补 tls（§3.4 第 10 条）
            case ShadowsocksServer { PluginOption: { } pluginOptions }:
                return pluginOptions.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Any(option => option.Equals("mode=quic", StringComparison.OrdinalIgnoreCase));

            // ShadowTLS v1：mihomo 不支持（上游同款拒绝），sing-box 支持（实测 S24）
            case ShadowTLSServer { ProtoExtra.ShadowTlsVersion: 1 }:
                return true;

            // NaiveProxy 独占 sing-box（libcronet 随官方包自带，P3 实测）；MASQUE 需 sing-box ≥1.15 alpha（拍板 Q7）
            case NaiveServer or MasqueServer:
                return true;

            // HTTP 多值 header / 多值 ALPN / 指纹：sing-box 支持多值 headers（实测 S26）
            case HttpServer http when http.ProtoExtra.HttpHeaders != null:
            {
                var headerCount = http.ProtoExtra.HttpHeaders
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
                var headerMultiValue = http.ProtoExtra.HttpHeaders
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Any(line => line.Split(':', 2) is { Length: 2 } parts && parts[1].Contains(','));
                return headerMultiValue || headerCount > 3 ||
                       (http.GetAlpn() is { Count: > 1 }) ||
                       !string.IsNullOrEmpty(http.GetFingerprint());
            }

            // mKCP、grpc、明文 VMess 等其余 mihomo 全部承接（实测 #20/#21/#54 等）
            default:
                return false;
        }
    }

    private static bool HasDualStackInterfaceAddress(WireGuardServer server)
    {
        var addresses = server.LocalAddresses?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (addresses == null)
            return false;

        var hasV4 = false;
        var hasV6 = false;
        foreach (var address in addresses)
        {
            var candidate = address.Split('/')[0];
            if (System.Net.IPAddress.TryParse(candidate, out var ip))
            {
                hasV4 |= ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;
                hasV6 |= ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
            }
        }

        return hasV4 && hasV6;
    }

    /// <summary>
    ///     mihomo 回落 sing-box 的前提：节点能被 sing-box 表达（SingboxConfigUtils 能生成）。
    ///     不能表达返回 false——TUN 场景保持原判标 Downgraded（断言报错）；
    ///     DNS/规则场景直接抛错说明原因，不静默（§3.1 S5）
    /// </summary>
    private static bool SingboxExpressible(Server server)
    {
        return server switch
        {
            // sing-box 生成器不承接的：SSR（阶段 8 恢复也只经 mihomo）、tcp+http 伪装、mkcp、quic 传输（生成器阶段 8 补）
            ShadowsocksRServer => false,
            VMessServer { TransferProtocol: "tcp", FakeType: "http" } => false,
            VMessServer { TransferProtocol: "kcp" } => false,
            VMessServer { TransferProtocol: "quic" } => false,
            VLESSServer { TransferProtocol: "quic" } => false,

            // 其余 sing-box 现有生成器全量覆盖（SS/Trojan TLS/VMess 常规/VLESS 常规与 reality/AnyTLS/Hy2/TUIC/SOCKS/SSH/WireGuard）
            ShadowsocksServer or TrojanServer or VMessServer or VLESSServer or AnytlsServer
                or Hysteria2Server or TUICServer or Socks5Server or SSHServer or WireGuardServer => true,

            _ => false
        };
    }

    /// <summary>
    ///     全量决策（§3.1 S1~S7）。S1/S2 阶段 9；S3 数据面闸门：TUN 恒 sing-box（可表达则回落，
    ///     不可表达保持原判标 Downgraded 由调用方断言）；DNS/规则需求时 mihomo 回落 sing-box
    ///     （阶段 5/6 逐步拆掉）
    /// </summary>
    public static CoreDecision Decide(Server primary, Mode? mode)
    {
        // S1: ExternalCliServer → ExternalCli
        if (primary is ExternalCliServer)
        {
            var cliDecision = new CoreDecision(CoreKind.ExternalCli);
            Log.Debug("Core decision: {Kind}", cliDecision.Kind);
            return cliDecision;
        }

        // S2: 自定义内核解析链（节点级 → 订阅级 → 协议默认；__builtin__ 表示强制内置）
        var customCore = CustomCoreHelper.ResolveForServer(primary);
        var forcedBuiltin = CustomCoreHelper.IsBuiltInCoreId(primary.ProtoExtra.CustomCoreId);
        if (customCore != null && !forcedBuiltin)
        {
            // decision.Kind 取自启动模式（MihomoConfig→Mihomo 等，方案 9.3）；数据面闸门按此 Kind 正常跑
            var customKind = customCore.Mode switch
            {
                CustomCoreMode.MihomoConfig => CoreKind.Mihomo,
                CustomCoreMode.SingboxConfig => CoreKind.Singbox,
                CustomCoreMode.XrayConfig => CoreKind.Xray,
                CustomCoreMode.CliArguments => CoreKind.ExternalCli,
                _ => CoreKind.Singbox
            };

            var customReason = "";
            var customDowngraded = false;
            if (mode is TunMode && customKind != CoreKind.Singbox)
            {
                // TUN 恒 sing-box：*Config 模式换的只是二进制，配置生成能力同内置——回落安全
                if (customKind is CoreKind.Mihomo or CoreKind.Xray)
                {
                    customKind = CoreKind.Singbox;
                    customReason = "core.fallback.tunNeedsSingbox";
                }
                else
                {
                    customDowngraded = true;
                    customReason = "core.fallback.tunNeedsSingbox";
                }
            }

            var customDecision = new CoreDecision(customKind, customReason, customDowngraded, customCore);
            if (customDecision.ReasonKey.Length > 0)
                Log.Information("Core decision: {Kind} ({Reason}) custom={Name}", customDecision.Kind, customDecision.ReasonKey, customCore.Name);
            else
                Log.Debug("Core decision: {Kind} custom={Name}", customDecision.Kind, customCore.Name);
            return customDecision;
        }

        var kind = Select(primary);
        var reason = "";
        var downgraded = false;

        // S3: 模式数据面闸门（阶段 6 收口：Dns/Rules mihomo 已承接，只剩两个永久回落条件）
        if (mode != null && kind == CoreKind.Mihomo)
        {
            if (mode is TunMode)
            {
                // TUN 恒 sing-box；能表达则回落，不能则保持原判（调用方断言报「TUN 仅支持 sing-box 可表达的节点」）
                if (SingboxExpressible(primary))
                {
                    kind = CoreKind.Singbox;
                    reason = "core.fallback.tunNeedsSingbox";
                }
                else
                {
                    reason = "core.fallback.tunNeedsSingbox";
                    downgraded = true;
                }
            }
            else if (mode is Redirector { Rules: { Count: > 0 } } rulesMode && MihomoRuleTranslator.NeedsSingboxFallback(rulesMode.Rules))
            {
                // 永久回落条件（方案 6.3）：嗅探协议维度（E5：mihomo 不按嗅探协议路由）或
                // 自定义远程 .srs 规则集（sing-box 专有格式）
                if (SingboxExpressible(primary))
                {
                    kind = CoreKind.Singbox;
                    reason = "core.fallback.unsupportedRules";
                }
                else
                {
                    downgraded = true;
                }
            }
        }
        else if (mode is TunMode && kind != CoreKind.Singbox)
        {
            // 非 mihomo 判定（Xray 等）+ TUN：保持原判，调用方断言（行为与阶段 1 一致）
            reason = "core.fallback.tunNeedsSingbox";
            downgraded = true;
        }

        // S4: 节点特性调度（Select 已含）
        // S5: 数据面能力校验逐级回落（Mihomo→Singbox 见 S3；Xray 不承接数据面，显式拒绝在编排层）

        var decision = new CoreDecision(kind, reason, downgraded);

        // S7: 原因落日志
        if (decision.ReasonKey.Length > 0)
            Log.Information("Core decision: {Kind} ({Reason}), downgraded={Downgraded}", decision.Kind, decision.ReasonKey, decision.Downgraded);
        else
            Log.Debug("Core decision: {Kind}", decision.Kind);

        return decision;
    }

    /// <summary>
    ///     禁用检查 + 实例化（S6）。资源禁用抛 external.kernelBlocked0；内核文件缺失由
    ///     阶段 2 的 EnvironmentChecker 预检（Guard 启动兜底报错仍在）
    /// </summary>
    public static IServerController CreateController(CoreDecision decision, Server? server = null)
    {
        // ExternalCli：查用户自己的可执行文件（阶段 2 的 EnvironmentChecker 接口预留在此落地）
        if (decision.Kind == CoreKind.ExternalCli)
            return CreateExternalCliController(decision, server);

        var resourceKey = decision.Kind switch
        {
            CoreKind.Singbox => "kernel.singbox",
            CoreKind.Xray => "kernel.xray",
            CoreKind.Mihomo => "kernel.mihomo",
            _ => null
        };

        if (resourceKey != null && IsResourceDisabled(resourceKey))
            throw new MessageException(I18N.TF("external.kernelBlocked0", DisplayName(decision.Kind)));

        // 自定义核心（*Config 模式）：换的只是二进制，配置生成/观测接口与内置一致（方案 9.1）；
        // 生成器的「不支持即抛」是内核能力边界，不因自定义而放开（上游同款）
        var customPath = decision.CustomCore?.ExecutablePath;
        return decision.Kind switch
        {
            CoreKind.Singbox => new SingboxController(customPath),
            CoreKind.Xray => new XrayController(customPath),
            CoreKind.Mihomo => new MihomoController(customPath),
            _ => throw new MessageException(I18N.TF("controller.serverType0NotSupported", decision.Kind.ToString()))
        };
    }

    /// <summary>ExternalCli 控制器：CliArguments 模式的参数模板渲染 + 轮询 SOCKS5 握手</summary>
    private static IServerController CreateExternalCliController(CoreDecision decision, Server? server)
    {
        var custom = decision.CustomCore;
        if (server is ExternalCliServer cli)
        {
            // ExternalCli 节点本体：ProtoExtra.CliExecutable/CliArguments
            var executable = CustomCoreHelper.ResolveExecutablePath(cli.ProtoExtra.CliExecutable);
            return new ExternalCli.ExternalCliController(executable, cli.ProtoExtra.CliArguments ?? "");
        }

        if (custom == null)
            throw new MessageException(I18N.TF("controller.serverType0NotSupported", "ExternalCli"));

        // 普通节点 + CliArguments 模式的自定义核心
        var exe = CustomCoreHelper.ResolveExecutablePath(custom.ExecutablePath);
        var arguments = custom.ArgumentsTemplate;
        if (custom.ConfigTemplate.Length > 0)
        {
            // 配置模板落临时文件（{config_file} 占位渲染路径）；用完即删由控制器 StopAsync 链路负责
            var ext = CustomCoreHelper.NormalizeConfigExtension(custom.ConfigFileExtension);
            var configPath = Path.Combine(Global.NetchDir, "data", $"custom-core-{Guid.NewGuid():N}{ext}");
            var rendered = CustomCoreHelper.RenderConfigTemplate(custom.ConfigTemplate, ext, server!, Global.Settings.LocalAddress, Global.Settings.LocalAddress, Global.Settings.Socks5LocalPort);
            Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
            File.WriteAllText(configPath, rendered);
            arguments = CustomCoreHelper.RenderArguments(arguments, server!, server!.Hostname, Global.Settings.LocalAddress, Global.Settings.Socks5LocalPort, configPath);
        }
        else
        {
            arguments = CustomCoreHelper.RenderArguments(arguments, server!, server?.Hostname ?? "", Global.Settings.LocalAddress, Global.Settings.Socks5LocalPort);
        }

        return new ExternalCli.ExternalCliController(exe, arguments);
    }

    /// <summary>测速分桶用（阶段 7）：节点测速时用哪个内核实例</summary>
    public static CoreKind ResolveProbeCore(Server server)
    {
        return Select(server);
    }

    /// <summary>节点列表「内核」显示用（阶段 8 全量对齐上游）；不支持的节点返回「—」</summary>
    public static string GetDisplayName(Server server)
    {
        try
        {
            return DisplayName(Select(server));
        }
        catch (MessageException)
        {
            return "—";
        }
    }

    public static string DisplayName(CoreKind kind)
    {
        return kind switch
        {
            CoreKind.Singbox => "sing-box",
            CoreKind.Mihomo => "mihomo",
            CoreKind.Xray => "Xray",
            CoreKind.ExternalCli => "External CLI",
            _ => kind.ToString()
        };
    }

    private static bool IsResourceDisabled(string key)
    {
        var resource = ExternalResourceService.Find(key);
        return resource != null && ExternalResourceService.IsDisabled(resource);
    }
}
