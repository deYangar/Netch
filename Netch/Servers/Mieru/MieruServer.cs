using Netch.Models;

namespace Netch.Servers;

/// <summary>
///     Mieru 节点（阶段 8）：mihomo 独占承接；传输 TCP/UDP、端口范围等走 ProtoExtra
/// </summary>
public class MieruServer : Server
{
    public override string Type { get; } = "Mieru";

    public override string MaskedData()
    {
        return ProtoExtra.MieruTransport ?? "TCP";
    }

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;
}
