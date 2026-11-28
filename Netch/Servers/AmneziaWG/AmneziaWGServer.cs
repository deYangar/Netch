using Netch.Models;

namespace Netch.Servers;

/// <summary>
///     AmneziaWG 节点（阶段 8）：mihomo 独占承接（amnezia-wg-option）；混淆参数走 ProtoExtra.Awg*
/// </summary>
public class AmneziaWGServer : WireGuardServer
{
    public new string Type => "AmneziaWG";
}
