using Netch.Models;
using Netch.Servers;

namespace Netch.Interfaces;

public interface IServerController : IController
{
    /// <summary>内核归属（调度决策经 CoreSelector；CoreUpdater.IsRunningChannel 按此比较）</summary>
    CoreKind Kind { get; }

    public ushort? Socks5LocalPort { get; set; }

    public string? LocalAddress { get; set; }

    public Task<Socks5Server> StartAsync(Server s);
}

public static class ServerControllerExtension
{
    public static ushort Socks5LocalPort(this IServerController controller)
    {
        return controller.Socks5LocalPort ?? Global.Settings.Socks5LocalPort;
    }

    public static string LocalAddress(this IServerController controller)
    {
        return controller.LocalAddress ?? Global.Settings.LocalAddress;
    }
}