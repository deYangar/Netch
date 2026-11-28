using Netch.Models;

namespace Netch.Servers;

/// <summary>
///     External CLI 节点（阶段 9）：任意第三方能开本地 SOCKS5 的命令行程序；
///     可执行文件与参数走 ProtoExtra.CliExecutable/CliArguments；分享链接上游明确不提供（防路径泄露）
/// </summary>
public class ExternalCliServer : Server
{
    public override string Type { get; } = "ExternalCli";

    public override string MaskedData()
    {
        return string.IsNullOrEmpty(ProtoExtra.CliExecutable) ? "not-configured" : "cli";
    }

    /// <summary>本地 SOCKS5 监听端口（默认 1080）</summary>
    public ushort CliPort { get; set; } = 1080;
}
