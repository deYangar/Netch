using System.Text.RegularExpressions;
using System.Web;
using Netch.Interfaces;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers;

public class ShadowQUICUtil : IServerUtil
{
    public ushort Priority { get; } = 8;

    public string TypeName { get; } = "ShadowQUIC";

    public string FullName { get; } = "ShadowQUIC";

    public string ShortName { get; } = "SQ";

    public string[] UriScheme { get; } = { "shadowquic" };

    public Type ServerType { get; } = typeof(ShadowQUICServer);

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
        var server = (ShadowQUICServer)s;
        var auth = $"{HttpUtility.UrlEncode(server.Username)}:{HttpUtility.UrlEncode(server.Password)}@";
        var query = new List<string>();
        if (!string.IsNullOrEmpty(server.Host))
            query.Add($"sni={HttpUtility.UrlEncode(server.Host)}");
        if (!string.IsNullOrEmpty(server.ProtoExtra.ShadowQuicVersions))
            query.Add($"versions={HttpUtility.UrlEncode(server.ProtoExtra.ShadowQuicVersions)}");
        var queryPart = query.Count > 0 ? "?" + string.Join("&", query) : "";
        return $"shadowquic://{auth}{server.Hostname}:{server.Port}{queryPart}#{HttpUtility.UrlEncode(server.Remark)}";
    }

    public IEnumerable<Server> ParseUri(string text)
    {
        var finder = new Regex(@"^shadowquic://([^@/]+)@([^:/]+):(\d+)");
        var match = finder.Match(text);
        if (!match.Success)
            throw new FormatException();

        var data = new ShadowQUICServer();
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
            if (query.Get("versions") is { } versions)
                data.ProtoExtra.ShadowQuicVersions = HttpUtility.UrlDecode(versions);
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
