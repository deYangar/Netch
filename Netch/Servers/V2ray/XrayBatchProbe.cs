using System.Text.Json;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers.V2ray;

/// <summary>
///     Xray 批量测速观测配置（阶段 7）：socks 观测入站（accounts=user/secret）+
///     routing 按 user 直达出站（探针 2026-11-29：xray run -test Configuration OK）。
///     出站由 V2rayConfigUtils 生成器产出（与 XrayConfig 模式同管线）
/// </summary>
public static class XrayBatchProbe
{
    public static async Task<Dictionary<string, object?>> BuildOutboundAsync(Server server, string resolvedIp, string tag)
    {
        var node = ServerDnsResolver.CloneWithHosts(server);
        node.Hostname = resolvedIp;
        var outbound = await V2rayConfigUtils.BuildOutboundForProbeAsync(node);
        var json = JsonSerializer.Serialize(outbound, Global.NewCustomJsonSerializerOptions());
        var dict = JsonSerializer.Deserialize<Dictionary<string, object?>>(json)!;
        // Outbound DTO 无 tag 字段（单出站配置默认首出站即可）；批量路由按 tag 直达，这里补进字典
        dict["tag"] = tag;
        return dict;
    }

    public static Dictionary<string, object?> BuildBatchProbeConfig(
        IReadOnlyList<(string Tag, Dictionary<string, object?> Outbound)> entries,
        ushort listenPort,
        string secret)
    {
        return new Dictionary<string, object?>
        {
            ["log"] = new Dictionary<string, object?> { ["loglevel"] = "info" },
            ["inbounds"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["tag"] = "probe-in",
                    ["port"] = listenPort,
                    ["listen"] = "127.0.0.1",
                    ["protocol"] = "socks",
                    ["settings"] = new Dictionary<string, object?>
                    {
                        ["auth"] = "password",
                        ["udp"] = true,
                        ["accounts"] = entries.Select(e => new Dictionary<string, object?>
                        {
                            ["user"] = e.Tag,
                            ["pass"] = secret
                        }).ToArray()
                    }
                }
            },
            ["outbounds"] = entries.Select(e => e.Outbound)
                .Append(new Dictionary<string, object?> { ["tag"] = "block", ["protocol"] = "blackhole" })
                .ToArray(),
            ["routing"] = new Dictionary<string, object?>
            {
                ["rules"] = entries.Select(e => new Dictionary<string, object?>
                {
                    ["type"] = "field",
                    ["inboundTag"] = new[] { "probe-in" },
                    ["user"] = new[] { e.Tag },
                    ["outboundTag"] = e.Tag
                })
                    .Append(new Dictionary<string, object?>
                    {
                        ["type"] = "field",
                        ["inboundTag"] = new[] { "probe-in" },
                        ["outboundTag"] = "block"
                    })
                    .ToArray()
            }
        };
    }
}
