using System.Text.RegularExpressions;
using System.Web;
using Netch.Interfaces;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers;

public class MieruUtil : IServerUtil
{
    public ushort Priority { get; } = 8;

    public string TypeName { get; } = "Mieru";

    public string FullName { get; } = "Mieru";

    public string ShortName { get; } = "Mieru";

    public string[] UriScheme { get; } = { "mierus" };

    public Type ServerType { get; } = typeof(MieruServer);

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
        var server = (MieruServer)s;
        var auth = $"{HttpUtility.UrlEncode(server.Username)}:{HttpUtility.UrlEncode(server.Password)}@";
        var query = new List<string>();
        if (!string.IsNullOrEmpty(server.ProtoExtra.MieruTransport))
            query.Add($"transport={HttpUtility.UrlEncode(server.ProtoExtra.MieruTransport)}");
        if (!string.IsNullOrEmpty(server.ProtoExtra.MieruPortRange))
            query.Add($"port-range={HttpUtility.UrlEncode(server.ProtoExtra.MieruPortRange)}");
        var queryPart = query.Count > 0 ? "?" + string.Join("&", query) : "";
        return $"mierus://{auth}{server.Hostname}:{server.Port}{queryPart}#{HttpUtility.UrlEncode(server.Remark)}";
    }

    public IEnumerable<Server> ParseUri(string text)
    {
        var finder = new Regex(@"^mierus://([^@/]+)@([^:/]+):(\d+)");
        var match = finder.Match(text);
        if (!match.Success)
            throw new FormatException();

        var data = new MieruServer();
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
            if (query.Get("transport") is { } transport)
                data.ProtoExtra.MieruTransport = HttpUtility.UrlDecode(transport);
            if (query.Get("port-range") is { } portRange)
                data.ProtoExtra.MieruPortRange = HttpUtility.UrlDecode(portRange);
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
