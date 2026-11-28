using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Netch.Controllers;
using Netch.Interfaces;
using Netch.Localization;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers.ExternalCli;

/// <summary>
///     External CLI 控制器（阶段 9，对齐上游 ExternalCliController）：Guard 托管用户命令行 →
///     轮询 SOCKS5 握手（15 秒超时、进程一退出就报退出码）。需要本地 HTTP 桥接的场景
///     （共享模式）本阶段恒不启用（RequireLocalHttpProxy 恒 false）；临时配置文件用完即删
/// </summary>
public sealed class ExternalCliController : Guard, IServerController
{
    public ExternalCliController(string executablePath, string arguments, string? workingDirectory = null)
        : base(Path.IsPathRooted(executablePath) ? executablePath : Path.Combine(Global.NetchDir, executablePath), encoding: Encoding.UTF8)
    {
        Arguments = arguments;
        if (!string.IsNullOrEmpty(workingDirectory) && Directory.Exists(workingDirectory))
            Instance.StartInfo.WorkingDirectory = workingDirectory;
    }

    public string Arguments { get; }

    public override string Name => "external-cli";

    public CoreKind Kind => CoreKind.ExternalCli;

    public ushort? Socks5LocalPort { get; set; }

    public string? LocalAddress { get; set; }

    /// <summary>恒 false：进程模式 Redirector 走 SOCKS 即可；HTTP 桥接只在共享模式有需求时启用</summary>
    public bool RequireLocalHttpProxy => false;

    public async Task<Socks5Server> StartAsync(Server s)
    {
        if (s is not ExternalCliServer cli)
            throw new MessageException(I18N.T("customCore.notExternalCli"));

        var port = this.Socks5LocalPort();
        await StartGuardAsync(Arguments);

        // 进程一退出就报退出码（快速失败，不傻等 15 秒超时）
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            if (Instance.HasExited)
                throw new MessageException(I18N.TF("customCore.cliExited0", Instance.ExitCode));

            try
            {
                using var client = new TcpClient();
                var connect = client.ConnectAsync(IPAddress.Loopback, port);
                if (await Task.WhenAny(connect, Task.Delay(500)) == connect && client.Connected)
                {
                    var stream = client.GetStream();
                    await stream.WriteAsync(new byte[] { 5, 1, 0 });
                    var reply = new byte[2];
                    var read = await stream.ReadAsync(reply);
                    if (read == 2 && reply[0] == 5 && reply[1] == 0)
                        return new Socks5Server(IPAddress.Loopback.ToString(), port, cli.Hostname);
                }
            }
            catch (Exception)
            {
                // 未就绪，继续轮询
            }

            await Task.Delay(300);
        }

        await StopAsync();
        throw new MessageException(I18N.T("customCore.cliSocksTimeout"));
    }

    protected override void OnStartFailed()
    {
    }
}
