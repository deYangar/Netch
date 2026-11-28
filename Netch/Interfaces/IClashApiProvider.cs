namespace Netch.Interfaces;

/// <summary>
///     提供本机 Clash API 端口（连接观测 / 延迟测试 / 流量分账）。
///     sing-box 与 mihomo 都实现（三核统一观测面）；调用方不再直接判控制器类型
/// </summary>
public interface IClashApiProvider
{
    /// <summary>Clash API 只绑 127.0.0.1 的空闲端口；未就绪/未开启为 null</summary>
    ushort? ClashApiPort { get; }
}
