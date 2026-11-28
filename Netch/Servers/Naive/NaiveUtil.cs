using System.Text.RegularExpressions;
using System.Web;
using Netch.Interfaces;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers;

public class NaiveUtil : IServerUtil
{
    public ushort Priority { get; } = 2;

    public string TypeName { get; } = "Naive";

    public string FullName { get; } = "NaiveProxy";

    public string ShortName { get; } = "Naive";

    public string[] UriScheme { get; } = { "naive+https" };

    public Type ServerType { get; } = typeof(NaiveServer);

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
        var server = (NaiveServer)s;
        var query = new List<string>();
        if (!string.IsNullOrEmpty(server.Host))
            query.Add($"sni={HttpUtility.UrlEncode(server.Host)}");
        if (server.ProtoExtra.NaiveQuic == true)
            query.Add("quic=true");
        var queryPart = query.Count > 0 ? "?" + string.Join("&", query) : "";
        return $"naive+https://{HttpUtility.UrlEncode(server.Username)}:{HttpUtility.UrlEncode(server.Password)}@{server.Hostname}:{server.Port}{queryPart}#{HttpUtility.UrlEncode(server.Remark)}";
    }

    public IEnumerable<Server> ParseUri(string text)
    {
        var finder = new Regex(@"^naive\+https://([^@/]+)@([^:/]+):(\d+)");
        var match = finder.Match(text);
        if (!match.Success)
            throw new FormatException();

        var data = new NaiveServer();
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
            if (query.Get("quic") == "true")
                data.ProtoExtra.NaiveQuic = true;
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
