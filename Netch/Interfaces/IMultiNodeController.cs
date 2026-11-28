using Netch.Models;

namespace Netch.Interfaces;

/// <summary>
///     提供多节点实例的「出站 tag → 节点」映射（分组数据面）。
///     sing-box（selector/urltest）与 mihomo（proxy-groups）都实现；延迟回填按 tag 落到原件
/// </summary>
public interface IMultiNodeController
{
    /// <summary>出站 tag 到原始 Server 对象的映射（非克隆体，延迟回填才落得到原件）</summary>
    IReadOnlyDictionary<string, Server> OutboundTagMap { get; }

    /// <summary>当前实例是否承载多个节点（组内多节点启动后为 true）</summary>
    bool MultiNode { get; }
}
