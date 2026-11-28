using System.Text.RegularExpressions;
using System.Web;
using Netch.Interfaces;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers;

public class MasqueUtil : IServerUtil
{
    public ushort Priority { get; } = 2;

    public string TypeName { get; } = "MASQUE";

    public string FullName { get; } = "MASQUE";

    public string ShortName { get; } = "MASQ";

    public string[] UriScheme { get; } = { "masque" };

    public Type ServerType { get; } = typeof(MasqueServer);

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
        var server = (MasqueServer)s;
        var query = new List<string>();
        if (!string.IsNullOrEmpty(server.Host))
            query.Add($"sni={HttpUtility.UrlEncode(server.Host)}");
        if (!string.IsNullOrEmpty(server.ProtoExtra.MasquePath))
            query.Add($"path={HttpUtility.UrlEncode(server.ProtoExtra.MasquePath)}");
        var queryPart = query.Count > 0 ? "?" + string.Join("&", query) : "";
        return $"masque://{HttpUtility.UrlEncode(server.Username)}:{HttpUtility.UrlEncode(server.Password)}@{server.Hostname}:{server.Port}{queryPart}#{HttpUtility.UrlEncode(server.Remark)}";
    }

    public IEnumerable<Server> ParseUri(string text)
    {
        var finder = new Regex(@"^masque://([^@/]+)@([^:/]+):(\d+)");
        var match = finder.Match(text);
        if (!match.Success)
            throw new FormatException();

        var data = new MasqueServer();
        if (text.Contains('#'))
        {
            data.Remark = HttpUtility.UrlDecode(text.Split('#')[1]);
            text = text.Split('#')[0];
        }

        var auth = HttpUtility.UrlDecode(match.Groups[1].Value).Split(':');
        data.Username = auth[0];
        if (auth.Length > 1)
            data.Password = auth[1];

        if (text.Contains('?'))
        {
            var query = HttpUtility.ParseQueryString(new Uri(text).Query);
            if (query.Get("sni") is { } sni)
                data.Host = HttpUtility.UrlDecode(sni);
            if (query.Get("path") is { } path)
                data.ProtoExtra.MasquePath = HttpUtility.UrlDecode(path);
            text = text.Split('?')[0];
        }

        data.Hostname = match.Groups[2].Value;
        data.Port = ushort.Parse(match.Groups[3].Value);
        return new[] { data };
    }

    public bool CheckServer(Server s)
    {
        return true;
    }
}
