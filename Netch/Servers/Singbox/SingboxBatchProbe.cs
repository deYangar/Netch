using System.Net;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers.Singbox;

/// <summary>
///     sing-box 批量测速观测配置（阶段 7，上游 SingboxController.BuildBatchProbeConfig 对齐）：
///     socks 观测入站（users=tag/secret）+ 全节点出站平铺 + auth_user 路由直达（探针 2026-11-29 实测形态）。
///     动态 Dictionary 形态（sing-box 严格校验，未知字段 FATAL——生成器自律，实测 E9）
/// </summary>
public static class SingboxBatchProbe
{
    /// <summary>单节点出站（连接目标用解析后的 IP；观测 Host 语义由生成器内 SNI/Host 保留原域名）</summary>
    public static async Task<Dictionary<string, object?>> BuildOutboundAsync(Server server, string resolvedIp, string tag)
    {
        var node = ServerDnsResolver.CloneWithHosts(server);
        node.Hostname = resolvedIp;
        var outbound = await SingboxConfigUtils.BuildOutboundForProbeAsync(node);
        switch (outbound)
        {
            case SingboxOutbound o:
                o.Tag = tag;
                break;
            case SingboxWireGuardEndpoint e:
                e.Tag = tag;
                break;
        }

        return ToDict(outbound);
    }

    /// <summary>强类型出站 → JSON 命名形态字典（JsonPropertyName 生效；WireGuard endpoint 与普通出站同管线）</summary>
    private static Dictionary<string, object?> ToDict(object outbound)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(outbound, Global.NewCustomJsonSerializerOptions());
        return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object?>>(json)!;
    }

    /// <summary>批量观测配置：入站 users + auth_user 规则（与 MihomoConfig.BuildBatchProbeConfig 同构）</summary>
    public static Dictionary<string, object?> BuildBatchProbeConfig(
        IReadOnlyList<(string Tag, Dictionary<string, object?> Outbound)> entries,
        ushort listenPort,
        string secret)
    {
        var outbounds = entries.Select(e => e.Outbound).ToList();
        outbounds.Add(new Dictionary<string, object?> { ["type"] = "block", ["tag"] = "block" });

        return new Dictionary<string, object?>
        {
            ["log"] = new Dictionary<string, object?> { ["level"] = "info" },
            ["inbounds"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "socks",
                    ["tag"] = "probe-in",
                    ["listen"] = "127.0.0.1",
                    ["listen_port"] = listenPort,
                    ["users"] = entries.Select(e => new Dictionary<string, object?>
                    {
                        ["username"] = e.Tag,
                        ["password"] = secret
                    }).ToArray()
                }
            },
            ["dns"] = new Dictionary<string, object?>
            {
                ["servers"] = new[] { new Dictionary<string, object?> { ["type"] = "local", ["tag"] = "bootstrap" } }
            },
            ["outbounds"] = outbounds,
            ["route"] = new Dictionary<string, object?>
            {
                ["auto_detect_interface"] = true,
                ["default_domain_resolver"] = "bootstrap",
                ["rules"] = entries.Select(e => new Dictionary<string, object?>
                {
                    ["inbound"] = new[] { "probe-in" },
                    ["auth_user"] = new[] { e.Tag },
                    ["outbound"] = e.Tag
                })
                    .Append(new Dictionary<string, object?> { ["outbound"] = "block" })
                    .ToArray()
            }
        };
    }
}
