using Netch.Localization;
using Netch.Models;
using Netch.Models.Modes;
using Netch.Servers;
using Netch.Utils;

namespace Netch.Servers.Mihomo;

/// <summary>
///     RE 规则体系 → mihomo 规则翻译（阶段 6.2，方案对照表；纯函数化，单测覆盖每个维度与组合）。
///     输入为展开后的 RouteRule（调用方先过 ValidateRouteRule + LocalRuleSetExpand.Expand，
///     与 sing-box 侧同管线）；Protocol 维度与自定义远程 .srs 不可表达（调度 S3 已回落，此处抛为防御）。
///     实测依据：DOMAIN-REGEX(#57)/AND 嵌套(#58/#59)/DST-PORT 范围(#60)/IP-CIDR6 no-resolve(#61)/
///     RULE-SET mrs(#65) 全部 -t 通过
/// </summary>
public static class MihomoRuleTranslator
{
    /// <summary>
    ///     翻译展开后的规则列表。返回 mihomo rules 数组（含末尾 MATCH,proxy）与 rule-providers 定义。
    ///     规则集引用摘除语义与 sing-box 侧一致（R 线 §4.4）：被禁用/停用的 tag 摘除，
    ///     纯规则集规则摘光后整条跳过
    /// </summary>
    public static (List<string> Rules, Dictionary<string, object> RuleProviders, bool NeedSniffer) Translate(
        IEnumerable<RouteRule> rules, string proxyTarget = "proxy")
    {
        var mihomoRules = new List<string>();
        var providers = new Dictionary<string, object>();
        var needSniffer = false;

        foreach (var rule in rules)
        {
            // Protocol 维度已在调度回落 sing-box；翻译器遇到即抛（防御，E5：mihomo 不按嗅探协议路由）
            if (rule.Protocol is { Count: > 0 })
                throw new MessageException(I18N.T("mihomo.protocolDimensionNotSupported"));

            // 规则集引用摘除（R 线 §4.4 同语义）
            var effectiveRuleSets = rule.RuleSet?
                .Where(tag => IsMihomoExpressibleRuleSet(tag))
                .ToList();

            var matchers = new List<string>();
            matchers.AddRange(BuildDimensionMatchers("DOMAIN-SUFFIX", rule.DomainSuffix));
            matchers.AddRange(BuildDimensionMatchers("DOMAIN", rule.Domain));
            matchers.AddRange(BuildDimensionMatchers("DOMAIN-KEYWORD", rule.DomainKeyword));
            matchers.AddRange(BuildDimensionMatchers("DOMAIN-REGEX", rule.DomainRegex));
            matchers.AddRange(BuildIpCidrMatchers(rule.IpCidr));
            matchers.AddRange(BuildPortMatchers(rule.Port));
            matchers.AddRange(effectiveRuleSets?.Select(tag =>
            {
                providers[tag] = MihomoConfig.MrsRuleProvider(tag, BehaviorOf(tag));
                return $"RULE-SET,{tag}";
            }) ?? Enumerable.Empty<string>());

            if (matchers.Count == 0)
                continue;

            var target = rule.Action switch
            {
                RouteRuleAction.Direct => "DIRECT",
                RouteRuleAction.Block => "REJECT",
                _ => proxyTarget
            };

            // 单 matcher → 直排；多 matcher → AND,((...),(...))（维度间 AND；实测 #58/#59）
            mihomoRules.Add(matchers.Count == 1
                ? $"{matchers[0]},{target}"
                : $"AND,(({string.Join("),(", matchers)})),{target}");

            needSniffer = true;
        }

        mihomoRules.Add($"MATCH,{proxyTarget}");
        return (mihomoRules, providers, needSniffer);
    }

    /// <summary>
    ///     模式的 mihomo 规则可表达性（Decide S3 用）：Protocol 维度或引用自定义远程 .srs → 不可表达
    ///     （恒 sing-box，永久保留的回落条件；Local 集已在展开阶段消化）
    /// </summary>
    public static bool NeedsSingboxFallback(IEnumerable<RouteRule> rules)
    {
        foreach (var rule in rules)
        {
            if (rule.Protocol is { Count: > 0 })
                return true;

            if (rule.RuleSet != null && rule.RuleSet.Any(tag => BuiltInRuleSets.Find(tag) == null &&
                                                                !BuiltInRuleSets.IsRegistered(tag) &&
                                                                Global.Settings.RuleSets.Any(r => r.Tag == tag && r.Type == RuleSetKind.Remote)))
                return true;
        }

        return false;
    }

    /// <summary>mihomo 可表达的规则集：内置（有 .mrs 产物）或自定义远程被摘除；其余（Remote .srs）不可表达</summary>
    private static bool IsMihomoExpressibleRuleSet(string tag)
    {
        var builtIn = BuiltInRuleSets.Find(tag);
        if (builtIn != null)
            return builtIn.MihomoInitialPath != null;

        if (BuiltInRuleSets.IsRegistered(tag))
            return false;

        // 自定义远程 .srs 是 sing-box 专有格式（方案 6.2），mihomo 不承接
        return !Global.Settings.RuleSets.Any(r => r.Tag == tag && r.Type == RuleSetKind.Remote);
    }

    private static string BehaviorOf(string tag)
    {
        // 内置清单只有 domain/ipcidr 两类行为（geosite-cn / geoip-cn）
        return tag.StartsWith("geoip", StringComparison.Ordinal) ? "ipcidr" : "domain";
    }

    private static IEnumerable<string> BuildDimensionMatchers(string keyword, List<string>? values)
    {
        if (values == null)
            return Enumerable.Empty<string>();

        return values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => $"{keyword},{v}");
    }

    private static IEnumerable<string> BuildIpCidrMatchers(List<string>? values)
    {
        if (values == null)
            return Enumerable.Empty<string>();

        // 含 : 用 IP-CIDR6（实测 #61）；no-resolve 防 DNS 回环（与 sing-box 侧生成语义对齐）
        return values.Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Contains(':') ? $"IP-CIDR6,{v},no-resolve" : $"IP-CIDR,{v},no-resolve");
    }

    private static IEnumerable<string> BuildPortMatchers(List<string>? values)
    {
        if (values == null)
            return Enumerable.Empty<string>();

        // DST-PORT 范围的 : 换 -（实测 #60：范围与单端口都过）
        return values.Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => $"DST-PORT,{v.Replace(':', '-')}");
    }
}
