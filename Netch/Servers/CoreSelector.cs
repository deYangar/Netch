using Netch.Controllers;
using Netch.Interfaces;
using Netch.Localization;
using Netch.Models;
using Netch.Models.Modes;
using Netch.Models.Modes.TunMode;
using Netch.Services;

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
public sealed record CoreDecision(CoreKind Kind, string ReasonKey = "", bool Downgraded = false);

/// <summary>
///     内核路由策略（2026-10-31 拍板去手选，全自动；2026-11-29 起跟随上游三核）。
///     S1 External CLI / S2 自定义内核（阶段 9）；S3 模式数据面闸门；S4 节点特性（上游决策树）；
///     S5 数据面能力校验逐级回落；S6 禁用/缺失显式报错；S7 原因落日志。
///     内核禁用闭环（R 线 §4.4）：外部资源页禁用的内核，任何路由路径都不再实例化
/// </summary>
public static class CoreSelector
{
    /// <summary>
    ///     仅看节点特性（= 上游 SelectBuiltInCore）。阶段 1 为现有双核规则的平移（行为不变硬要求）；
    ///     阶段 3 换成三核最终路由表（上游决策树）
    /// </summary>
    public static CoreKind Select(Server server)
    {
        switch (server)
        {
            // xhttp 优先于安全层判定：reality+xhttp 组合仅 Xray 同时支持两种能力（sing-box 无 xhttp 传输）
            case VLESSServer { TransferProtocol: "xhttp" }:
            case VMessServer { TransferProtocol: "xhttp" }:
                return CoreKind.Xray;

            case AnytlsServer or Hysteria2Server or TUICServer:
            case VLESSServer { TLSSecureType: "reality" }:
                return CoreKind.Singbox;

            // SSR 是 v2ray-sn 自建改造版私有能力，随槽位退役（2026-10-31 拍板 A：明确报不再支持）
            case ShadowsocksRServer:
            // 旧 XTLS flow（xtls-rprx-direct）Xray 1.8+ 已删除，服务端生态已死：明确报不再支持
            case VLESSServer { TLSSecureType: "xtls" }:
            case TrojanServer { TLSSecureType: "xtls" }:
            // 裸 QUIC 传输双死：sing-box 从未实现；随包 Xray 26.10.21 已删除该传输
            // （实测 xray run -test 原文「QUIC transport … has been removed」，2026-10-31 施工探针）
            case VMessServer { TransferProtocol: "quic" }:
                throw new MessageException(I18N.TF("controller.serverType0NotSupported", server.Type));

            // 协议语义在 sing-box 无等价实现，自动兜底 Xray（复用 V2rayConfigUtils 生成器）
            // （tcp+http 伪装 / mKCP 传输 sing-box 均未实现或无法表达；明文 Trojan 非 sing-box 支持形态）
            case VMessServer { TransferProtocol: "tcp", FakeType: "http" }:
            case VMessServer { TransferProtocol: "kcp" }:
            case TrojanServer { TLSSecureType: "none" }:
                return CoreKind.Xray;

            default:
                return CoreKind.Singbox;
        }
    }

    /// <summary>
    ///     全量决策（§3.1 S1~S7）。阶段 1：S1/S2 空实现；S3 只处理 TUN（不可回落保持原判 +
    ///     Downgraded 标记，调用方断言 Singbox——阶段 1 行为不变硬要求，阶段 3 起闸门完整接管）
    /// </summary>
    public static CoreDecision Decide(Server primary, Mode? mode)
    {
        // S1: ExternalCliServer → ExternalCli（阶段 9）
        // S2: 自定义内核解析链（阶段 9）

        var kind = Select(primary);
        var reason = "";
        var downgraded = false;

        // S3: 模式数据面闸门。TUN 恒 sing-box（长期规则）；needs.Dns/Rules 的回落条件随阶段 5/6 接管
        if (mode is TunMode && kind != CoreKind.Singbox)
        {
            reason = "core.fallback.tunNeedsSingbox";
            downgraded = true;
        }

        // S4: 节点特性调度（Select 已含）
        // S5: 数据面能力校验逐级回落（阶段 3 起 mihomo 参与后完整实现）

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
    public static IServerController CreateController(CoreDecision decision)
    {
        var resourceKey = decision.Kind switch
        {
            CoreKind.Singbox => "kernel.singbox",
            CoreKind.Xray => "kernel.xray",
            // 阶段 3 随 ExternalResourceService 注册启用；阶段 1 不会路由到 mihomo
            CoreKind.Mihomo => "kernel.mihomo",
            _ => null
        };

        if (resourceKey != null && IsResourceDisabled(resourceKey))
            throw new MessageException(I18N.TF("external.kernelBlocked0", DisplayName(decision.Kind)));

        return decision.Kind switch
        {
            CoreKind.Singbox => new SingboxController(),
            CoreKind.Xray => new XrayController(),
            // 阶段 3 接入 MihomoController；阶段 9 接入 ExternalCliController
            _ => throw new MessageException(I18N.TF("controller.serverType0NotSupported", decision.Kind.ToString()))
        };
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
