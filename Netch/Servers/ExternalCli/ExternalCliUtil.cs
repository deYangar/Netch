using System.Text.RegularExpressions;
using System.Web;
using Netch.Interfaces;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers;

public class ExternalCliUtil : IServerUtil
{
    public ushort Priority { get; } = 10;

    public string TypeName { get; } = "ExternalCli";

    public string FullName { get; } = "External CLI";

    public string ShortName { get; } = "CLI";

    /// <summary>无 URI scheme（不分享，防可执行路径泄露——上游同款约定）</summary>
    public string[] UriScheme { get; } = Array.Empty<string>();

    public Type ServerType { get; } = typeof(ExternalCliServer);

    public void Edit(Server s)
    {
        var dialog = Netch.Views.ServerDialog.Edit(s);
        dialog.ShowDialog();
    }

    public void Create()
    {
        var dialog = Netch.Views.ServerDialog.CreateNew(TypeName);
        dialog.ShowDialog();
    }

    public string GetShareLink(Server s)
    {
        // 上游明确不分享 CLI 节点（可执行路径泄露）
        return string.Empty;
    }

    public IEnumerable<Server> ParseUri(string text)
    {
        throw new FormatException("External CLI servers cannot be imported via share links");
    }

    public bool CheckServer(Server s)
    {
        return s is ExternalCliServer cli && !string.IsNullOrEmpty(cli.ProtoExtra.CliExecutable);
    }
}
