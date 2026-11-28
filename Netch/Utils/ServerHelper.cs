using System.Reflection;
using Netch.Interfaces;
using Netch.Models;

namespace Netch.Utils;

public static class ServerHelper
{
    /// <summary>
    ///     同组成员收集（阶段 4 抽公共）：primary 属于订阅分组时取该组全部节点，
    ///     否则单节点。sing-box（selector/urltest）与 mihomo（proxy-groups）共用
    /// </summary>
    public static List<Server> CollectGroupServers(Server primary)
    {
        if (!primary.IsInGroup())
            return new List<Server> { primary };

        return Global.Settings.Server.Where(server => server.Group == primary.Group).ToList();
    }

    static ServerHelper()
    {
        var serversUtilsTypes = Assembly.GetExecutingAssembly()
            .GetExportedTypes()
            .Where(type => type.GetInterfaces().Contains(typeof(IServerUtil)));

        ServerUtilDictionary = serversUtilsTypes.Select(t => (IServerUtil)Activator.CreateInstance(t)!).ToDictionary(util => util.TypeName);
    }

    public static Dictionary<string, IServerUtil> ServerUtilDictionary { get; }

    public static IServerUtil GetUtilByTypeName(string typeName)
    {
        return ServerUtilDictionary.GetValueOrDefault(typeName) ?? throw new NotSupportedException("Specified server type is not supported.");
    }

    public static IServerUtil? GetUtilByUriScheme(string scheme)
    {
        return ServerUtilDictionary.Values.SingleOrDefault(i => i.UriScheme.Any(s => s.Equals(scheme)));
    }

    public static Type GetTypeByTypeName(string typeName)
    {
        return GetUtilByTypeName(typeName).ServerType;
    }
}