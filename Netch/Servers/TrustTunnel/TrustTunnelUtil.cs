using System.Text.RegularExpressions;
using System.Web;
using Netch.Interfaces;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers;

public class TrustTunnelUtil : IServerUtil
{
    public ushort Priority { get; } = 7;

    public string TypeName { get; } = "TrustTunnel";

    public string FullName { get; } = "TrustTunnel";

    public string ShortName { get; } = "TT";

    public string[] UriScheme { get; } = { "trusttunnel" };

    public Type ServerType { get; } = typeof(TrustTunnelServer);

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
        var server = (TrustTunnelServer)s;
        var auth = server.Username.Length > 0 ? $"{HttpUtility.UrlEncode(server.Username)}:{HttpUtility.UrlEncode(server.Password)}@" : "";
        var query = new List<string>();
        if (!string.IsNullOrEmpty(server.Host))
            query.Add($"sni={HttpUtility.UrlEncode(server.Host)}");
        if (server.ProtoExtra.TrustTunnelQuic == true)
            query.Add("quic=true");
        var queryPart = query.Count > 0 ? "?" + string.Join("&", query) : "";
        return $"trusttunnel://{auth}{server.Hostname}:{server.Port}{queryPart}#{HttpUtility.UrlEncode(server.Remark)}";
    }

    public IEnumerable<Server> ParseUri(string text)
    {
        var finder = new Regex(@"^trusttunnel://(?:([^@/]+)@)?([^:/]+):(\d+)");
        var match = finder.Match(text);
        if (!match.Success)
            throw new FormatException();

        var data = new TrustTunnelServer();
        if (text.Contains('#'))
        {
            data.Remark = HttpUtility.UrlDecode(text.Split('#')[1]);
            text = text.Split('#')[0];
        }

        if (match.Groups[1].Success)
        {
            var auth = HttpUtility.UrlDecode(match.Groups[1].Value).Split(':');
            data.Username = auth[0];
            if (auth.Length > 1)
                data.Password = auth[1];
        }

        if (text.Contains('?'))
        {
            var query = HttpUtility.ParseQueryString(new Uri(text).Query);
            if (query.Get("sni") is { } sni)
                data.Host = HttpUtility.UrlDecode(sni);
            if (query.Get("quic") == "true")
                data.ProtoExtra.TrustTunnelQuic = true;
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
