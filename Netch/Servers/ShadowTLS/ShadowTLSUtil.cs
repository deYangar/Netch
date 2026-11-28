using System.Globalization;
using System.Text.RegularExpressions;
using System.Web;
using Netch.Interfaces;
using Netch.Models;
using Netch.Utils;

namespace Netch.Servers;

public class ShadowTLSUtil : IServerUtil
{
    public ushort Priority { get; } = 6;

    public string TypeName { get; } = "ShadowTLS";

    public string FullName { get; } = "ShadowTLS";

    public string ShortName { get; } = "ST";

    // 上游明确不分享 ShadowTLS（防插件参数丢失产生不可用链接）；导入走 Clash/手工
    public string[] UriScheme { get; } = Array.Empty<string>();

    public Type ServerType { get; } = typeof(ShadowTLSServer);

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
        // shadow-tls 分享链接上游明确不提供（插件参数序列化易损），返回空串
        return string.Empty;
    }

    public IEnumerable<Server> ParseUri(string text)
    {
        // Clash 形态的 ss+shadow-tls 插件由 ClashConfigParser 承接；这里支持上游 shadowtls:// 简式
        var finder = new Regex(@"^shadowtls://(?<password>.+?)@(?<server>.+):(?<port>\d+)");
        var match = finder.Match(text);
        if (!match.Success)
            throw new FormatException();

        var data = new ShadowTLSServer();
        if (text.Contains('#'))
        {
            data.Remark = HttpUtility.UrlDecode(text.Split('#')[1]);
            text = text.Split('#')[0];
        }

        if (text.Contains('?'))
        {
            var query = HttpUtility.ParseQueryString(new Uri(text).Query);
            if (query.Get("sni") is { } sni)
                data.Host = HttpUtility.UrlDecode(sni);
            if (byte.TryParse(query.Get("v"), out var version) && version is >= 1 and <= 3)
                data.ProtoExtra.ShadowTlsVersion = version;
            if (query.Get("password") is { } tlsPassword)
                data.ProtoExtra.ShadowTlsPassword = HttpUtility.UrlDecode(tlsPassword);
            if (query.Get("method") is { } method)
                data.EncryptMethod = HttpUtility.UrlDecode(method);

            text = text.Split('?')[0];
        }

        data.ProtoExtra.ShadowTlsPassword ??= HttpUtility.UrlDecode(match.Groups["password"].Value);
        data.Hostname = match.Groups["server"].Value;
        data.Port = ushort.Parse(match.Groups["port"].Value, CultureInfo.InvariantCulture);

        return new[] { data };
    }

    public bool CheckServer(Server s)
    {
        return true;
    }
}
