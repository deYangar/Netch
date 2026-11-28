using System.Web;
using Netch.Interfaces;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers;

public class HttpUtil : IServerUtil
{
    public ushort Priority { get; } = 1;

    public string TypeName { get; } = "HTTP";

    public string FullName { get; } = "HTTP";

    public string ShortName { get; } = "HTTP";

    /// <summary>http/https 会与普通 URL 冲突：ShareLink 分发侧只认带 @ 的形态（上游同款约定）</summary>
    public string[] UriScheme { get; } = { "http", "https" };

    public Type ServerType { get; } = typeof(HttpServer);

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
        var server = (HttpServer)s;
        var scheme = server.TLSSecureType == "tls" ? "https" : "http";
        var auth = server.Auth() ? $"{HttpUtility.UrlEncode(server.Username)}:{HttpUtility.UrlEncode(server.Password)}@" : "";
        var query = new List<string>();
        if (!string.IsNullOrEmpty(server.Host))
            query.Add($"sni={HttpUtility.UrlEncode(server.Host)}");
        if (!string.IsNullOrEmpty(server.ProtoExtra.HttpHeaders))
            query.Add($"headers={HttpUtility.UrlEncode(server.ProtoExtra.HttpHeaders)}");
        var queryPart = query.Count > 0 ? "?" + string.Join("&", query) : "";
        return $"{scheme}://{auth}{server.Hostname}:{server.Port}{queryPart}#{HttpUtility.UrlEncode(server.Remark)}";
    }

    public IEnumerable<Server> ParseUri(string text)
    {
        // 只认带 @ 的形态（普通 URL 冲突防护，上游同款）
        var prefix = text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "https://" : "http://";
        if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !text.Contains('@'))
            throw new FormatException();

        var uri = new Uri(text);
        var data = new HttpServer
        {
            Hostname = uri.IdnHost,
            Port = (ushort)(uri.Port == -1 ? (string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) ? 443 : 80) : uri.Port),
            Remark = HttpUtility.UrlDecode(uri.Fragment.TrimStart('#'))
        };

        if (string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            data.TLSSecureType = "tls";

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            var parts = uri.UserInfo.Split(':');
            data.Username = HttpUtility.UrlDecode(parts[0]);
            if (parts.Length > 1)
                data.Password = HttpUtility.UrlDecode(parts[1]);
        }

        var query = HttpUtility.ParseQueryString(uri.Query);
        if (query.Get("sni") is { } sni)
            data.Host = sni;
        if (query.Get("headers") is { } headers)
            data.ProtoExtra.HttpHeaders = headers;
        if (query.Get("alpn") is { } alpn)
            data.ProtoExtra.Alpn = alpn;
        if (query.Get("fp") is { } fp)
            data.ProtoExtra.Fingerprint = fp;
        if (query.Get("allowInsecure") is { } allow && (allow == "1" || allow.Equals("true", StringComparison.OrdinalIgnoreCase)))
            data.ProtoExtra.AllowInsecure = true;

        return new[] { data };
    }

    public bool CheckServer(Server s)
    {
        return true;
    }
}
