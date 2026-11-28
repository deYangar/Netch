using System.Text.RegularExpressions;
using System.Web;
using Netch.Interfaces;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers;

public class AmneziaWGUtil : IServerUtil
{
    public ushort Priority { get; } = 5;

    public string TypeName { get; } = "AmneziaWG";

    public string FullName { get; } = "AmneziaWG";

    public string ShortName { get; } = "AWG";

    public string[] UriScheme { get; } = { "amneziawg", "awg" };

    public Type ServerType { get; } = typeof(AmneziaWGServer);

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
        var server = (AmneziaWGServer)s;
        var query = new List<string>();
        if (!string.IsNullOrEmpty(server.PeerPublicKey))
            query.Add($"publickey={HttpUtility.UrlEncode(server.PeerPublicKey)}");
        if (!string.IsNullOrEmpty(server.ProtoExtra.WgReserved))
            query.Add($"reserved={HttpUtility.UrlEncode(server.ProtoExtra.WgReserved)}");
        var queryPart = query.Count > 0 ? "?" + string.Join("&", query) : "";
        return $"awg://{HttpUtility.UrlEncode(server.PrivateKey)}@{server.Hostname}:{server.Port}{queryPart}#{HttpUtility.UrlEncode(server.Remark)}";
    }

    public IEnumerable<Server> ParseUri(string text)
    {
        var finder = new Regex(@"^(?:amneziawg|awg)://([^@/]+)@([^:/]+):(\d+)");
        var match = finder.Match(text);
        if (!match.Success)
            throw new FormatException();

        var data = new AmneziaWGServer();
        if (text.Contains('#'))
        {
            data.Remark = HttpUtility.UrlDecode(text.Split('#')[1]);
            text = text.Split('#')[0];
        }

        data.PrivateKey = HttpUtility.UrlDecode(match.Groups[1].Value);

        if (text.Contains('?'))
        {
            var query = HttpUtility.ParseQueryString(new Uri(text).Query);
            if (query.Get("publickey") is { } publicKey)
                data.PeerPublicKey = HttpUtility.UrlDecode(publicKey);
            if (query.Get("reserved") is { } reserved)
                data.ProtoExtra.WgReserved = HttpUtility.UrlDecode(reserved);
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
