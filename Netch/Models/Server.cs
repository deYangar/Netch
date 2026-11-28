using System.Net.Sockets;
using System.Text.Json.Serialization;
using Netch.Enums;
using Netch.Localization;
using Netch.Utils;

namespace Netch.Models;

public abstract class Server : ICloneable
{
    /// <summary>
    ///     延迟
    /// </summary>
    [JsonIgnore]
    public int Delay { get; private set; } = -1;

    /// <summary>
    ///     延迟的测量来源（TCPing 与 Clash API 数值语义不同）
    /// </summary>
    [JsonIgnore]
    public DelaySource DelaySource { get; private set; } = DelaySource.None;

    /// <summary>
    ///     组
    /// </summary>
    public string Group { get; set; } = Constants.DefaultGroup;

    /// <summary>
    ///     地址
    /// </summary>
    public string Hostname { get; set; } = string.Empty;

    /// <summary>
    ///     端口
    /// </summary>
    public ushort Port { get; set; }

    /// <summary>
    ///     倍率
    /// </summary>
    public double Rate { get; } = 1.0;

    /// <summary>
    ///     备注
    /// </summary>
    public string Remark { get; set; } = "";

    /// <summary>
    ///     代理类型
    /// </summary>
    [JsonPropertyOrder(int.MinValue)]
    public abstract string Type { get; }

    /// <summary>
    ///     协议通用扩展字段（阶段 8）：P0/P1 增量与新协议专属字段统一落位；存量数据零迁移
    /// </summary>
    public ProtocolExtra ProtoExtra { get; set; } = new();

    /// <summary>
    ///     Hosts 映射前的原始域名（8.4：CloneWithHosts 改写 Hostname 时记录；SNI 回退与
    ///     ws/h2 Host 头用原域名，不把映射目标 IP 当 SNI）
    /// </summary>
    [JsonIgnore]
    public string? OriginalHostname { get; set; }

    #region 规范化访问器（内核调度与三核配置生成只读访问器，不直接读协议类字段）

    /// <summary>传输层小写名；空/tcp/raw 归一为 tcp，splithttp 归一为 xhttp</summary>
    public virtual string GetNetwork()
    {
        return "tcp";
    }

    /// <summary>TLS SNI；无显式 SNI 返回 null（生成器按内核约定回退节点地址）</summary>
    public virtual string? GetSni()
    {
        return null;
    }

    /// <summary>TLS ALPN 列表；未配置返回 null（TUIC 用自有 Alpn 属性，其余协议读 ProtoExtra.Alpn）</summary>
    public virtual List<string>? GetAlpn()
    {
        if (string.IsNullOrWhiteSpace(ProtoExtra.Alpn))
            return null;

        return ProtoExtra.Alpn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    /// <summary>节点级跳过证书校验；null = 跟随全局 V2RayConfig.AllowInsecure</summary>
    public virtual bool? GetAllowInsecure()
    {
        return ProtoExtra.AllowInsecure;
    }

    /// <summary>非 VLESS 协议的 uTLS 指纹（ProtoExtra.Fingerprint；VLESS 有同名自有属性并 override）</summary>
    public virtual string? GetFingerprint()
    {
        return string.IsNullOrWhiteSpace(ProtoExtra.Fingerprint) ? null : ProtoExtra.Fingerprint;
    }

    /// <summary>V2Ray 流控（如 xtls-rprx-vision）；未配置返回 null</summary>
    public virtual string? GetFlow()
    {
        return null;
    }

    /// <summary>传输层伪装域名（ws/h2/grpc 的 Host 头）；未配置返回 null</summary>
    public virtual string? GetRequestHost()
    {
        return null;
    }

    /// <summary>传输路径（ws path / grpc serviceName）；未配置返回 null</summary>
    public virtual string? GetPath()
    {
        return null;
    }

    /// <summary>底层传输安全：none / tls / reality</summary>
    public virtual string GetTlsSecurity()
    {
        return "none";
    }

    #endregion

    public object Clone()
    {
        return MemberwiseClone();
    }

    /// <summary>
    ///     获取备注
    /// </summary>
    /// <returns>备注</returns>
    public override string ToString()
    {
        var remark = string.IsNullOrWhiteSpace(Remark) ? $"{Hostname}:{Port}" : Remark;

        var shortName = ServerHelper.GetUtilByTypeName(Type).ShortName;

        return $"[{shortName}][{Group}] {remark}";
    }

    public abstract string MaskedData();

    /// <summary>
    ///     回填测速结果（Clash API delay 测试经出站实测后写入）
    /// </summary>
    public void SetDelay(int delay)
    {
        Delay = delay;
        DelaySource = DelaySource.ClashApi;
    }

    /// <summary>
    ///     测试延迟
    /// </summary>
    /// <returns>延迟</returns>
    public async Task<int> PingAsync()
    {
        try
        {
            var destination = await ServerDnsResolver.ResolveAsync(this);
            if (destination == null)
                return RecordTcpingDelay(-2);

            var list = new Task<int>[3];
            for (var i = 0; i < 3; i++)
            {
                Task<int> PingCoreAsync()
                {
                    try
                    {
                        return Global.Settings.ServerTCPing ? Utils.Utils.TCPingAsync(destination, Port) : Utils.Utils.ICMPingAsync(destination);
                    }
                    catch (Exception)
                    {
                        return Task.FromResult(-4);
                    }
                }

                list[i] = PingCoreAsync();
            }

            var resTask = await Task.WhenAny(list[0], list[1], list[2]);

            return RecordTcpingDelay(await resTask);
        }
        catch (Exception)
        {
            return RecordTcpingDelay(-4);
        }
    }

    private int RecordTcpingDelay(int delay)
    {
        Delay = delay;
        DelaySource = DelaySource.TCPing;
        return delay;
    }
}

public static class ServerExtension
{
    /// <summary>
    ///     解析节点连接地址（订阅级 Hosts 映射/DoH 在此生效，见 ServerDnsResolver）；
    ///     全链路失败显式报错（旧实现对 null 直接 ! 解引用 NRE，无从排查）
    /// </summary>
    public static async Task<string> AutoResolveHostnameAsync(this Server server, AddressFamily inet = AddressFamily.Unspecified)
    {
        var address = await ServerDnsResolver.ResolveAsync(server, inet);
        if (address == null)
            throw new MessageException(I18N.TF("kernel.serverHostnameResolveFailed0", server.Hostname));

        return address.ToString();
    }

    public static bool IsInGroup(this Server server)
    {
        return server.Group is not Constants.DefaultGroup;
    }
}