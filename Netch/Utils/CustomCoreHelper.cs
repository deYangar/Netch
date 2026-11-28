using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Netch.Localization;
using Netch.Models;
using Netch.Servers;

namespace Netch.Utils;

/// <summary>
///     按协议自定义内核（阶段 9，对齐上游 CustomCoreHelper）：渲染引擎（条件块/回退链/
     ///     转义）原样移植；BuildTokenMap 改读阶段 1 的访问器与 ProtoExtra。
///     语法：占位符 {address}；回退链 {sni|host}（依次取首个非空，末段不是标识符则为字面量默认值）；
///     条件块 {?sni:--sni {sni}}（token 非空才渲染）；配置文件占位 {config_file}
/// </summary>
public static class CustomCoreHelper
{
    public const string BuiltInCoreId = "__builtin__";

    public static readonly string[] SupportedConfigExtensions = [".json", ".yaml", ".toml", ".conf", ".txt"];

    /// <summary>协议 × 模式可用范围（上游 SupportsMode 同款；Protocol 为 Server.Type 字符串）</summary>
    public static bool SupportsMode(string protocol, CustomCoreMode mode)
    {
        if (protocol == "ExternalCli")
            return false;

        return mode switch
        {
            CustomCoreMode.CliArguments => true,
            CustomCoreMode.MihomoConfig => protocol is not ("Naive" or "MASQUE"),
            CustomCoreMode.SingboxConfig => protocol is not ("SSR" or "TrustTunnel"
                or "Mieru" or "ShadowQUIC" or "AmneziaWG"),
            CustomCoreMode.XrayConfig => protocol is "SOCKS" or "HTTP" or "VLESS"
                or "VMess" or "SS" or "Trojan"
                or "WireGuard" or "Hysteria2" or "MASQUE",
            _ => false
        };
    }

    public static IReadOnlyList<CustomCoreMode> GetSupportedModes(string protocol) =>
        Enum.GetValues<CustomCoreMode>().Where(mode => SupportsMode(protocol, mode)).ToArray();

    public static bool IsBuiltInCoreId(string? id) =>
        string.Equals(id?.Trim(), BuiltInCoreId, StringComparison.OrdinalIgnoreCase);

    public static string NormalizeConfigExtension(string? raw)
    {
        var ext = (raw ?? string.Empty).Trim().ToLowerInvariant();
        if (ext.Length > 0 && ext[0] != '.')
            ext = "." + ext;
        if (ext == ".yml")
            ext = ".yaml";

        return Array.IndexOf(SupportedConfigExtensions, ext) >= 0 ? ext : ".json";
    }

    public static string NormalizeExecutableInput(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
            trimmed = trimmed[1..^1].Trim();
        return trimmed;
    }

    public static string NormalizeArgumentsInput(string? raw)
    {
        var normalized = (raw ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var sb = new StringBuilder(normalized.Length);
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
                continue;
            if (sb.Length > 0)
                sb.Append(' ');
            sb.Append(trimmed);
        }

        return sb.ToString();
    }

    public static string NormalizeConfigTemplate(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        return trimmed;
    }

    /// <summary>自定义核心路径解析（阶段 3 留下的接口）：空值回退传入；相对路径按 NetchDir 解析</summary>
    public static string ResolveExecutablePath(string? raw)
    {
        var normalized = NormalizeExecutableInput(raw);
        if (normalized.Length == 0)
            throw new MessageException(I18N.T("customCore.executableRequired"));

        return Path.IsPathRooted(normalized) ? normalized : Path.GetFullPath(Path.Combine(Global.NetchDir, normalized));
    }

    public static IReadOnlyList<CustomCore> GetAll() =>
        Global.Settings.CustomCores;

    public static IReadOnlyList<CustomCore> GetForProtocol(string protocol) =>
        Global.Settings.CustomCores.Where(c => c.Protocol == protocol).ToArray();

    public static CustomCore? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        var trimmed = id.Trim();
        if (IsBuiltInCoreId(trimmed))
            return null;

        return Global.Settings.CustomCores.FirstOrDefault(c => string.Equals(c.Id, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     节点级 → 订阅级 → 协议默认 三级解析链（方案 9.3）；协议不匹配的绑定忽略继续上找（上游 ResolveForServer 同款）
    /// </summary>
    public static CustomCore? ResolveForServer(Server server)
    {
        var byNode = FindById(server.ProtoExtra.CustomCoreId);
        if (byNode != null && byNode.Protocol == server.Type)
            return byNode;

        var subscription = FindSubscription(server.Group);
        var bySubscription = FindById(subscription?.CustomCoreId);
        if (bySubscription != null && bySubscription.Protocol == server.Type)
            return bySubscription;

        var byDefault = Global.Settings.CustomCores.FirstOrDefault(c => c.IsProtocolDefault && c.Protocol == server.Type);
        if (byDefault != null)
            return byDefault;

        return null;
    }

    private static Netch.Models.Subscription? FindSubscription(string group)
    {
        return Global.Settings.Subscription.FirstOrDefault(s => s.Remark == group);
    }

    /// <summary>保存时的一致性清洗：协议变更清引用、协议默认互斥（上游 Save 同款）</summary>
    public static void Save(CustomCore core)
    {
        ArgumentNullException.ThrowIfNull(core);
        var cores = Global.Settings.CustomCores;

        core.Id = string.IsNullOrWhiteSpace(core.Id) || IsBuiltInCoreId(core.Id)
            ? Guid.NewGuid().ToString("N")
            : core.Id.Trim();
        core.Name = (core.Name ?? string.Empty).Trim();
        core.ExecutablePath = NormalizeExecutableInput(core.ExecutablePath);
        core.ArgumentsTemplate = NormalizeArgumentsInput(core.ArgumentsTemplate);
        core.ConfigFileExtension = NormalizeConfigExtension(core.ConfigFileExtension);
        core.ConfigTemplate = core.Mode == CustomCoreMode.CliArguments ? NormalizeConfigTemplate(core.ConfigTemplate) : string.Empty;

        foreach (var server in Global.Settings.Server)
        {
            if (string.Equals(server.ProtoExtra.CustomCoreId, core.Id, StringComparison.OrdinalIgnoreCase) &&
                server.Type != core.Protocol)
            {
                server.ProtoExtra.CustomCoreId = null;
            }
        }

        if (core.IsProtocolDefault)
        {
            foreach (var other in cores)
            {
                if (!string.Equals(other.Id, core.Id, StringComparison.OrdinalIgnoreCase) && other.Protocol == core.Protocol)
                    other.IsProtocolDefault = false;
            }
        }

        var existingIndex = cores.FindIndex(c => string.Equals(c.Id, core.Id, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
            cores[existingIndex] = core;
        else
            cores.Add(core);
    }

    /// <summary>删除时清空节点与订阅的绑定（上游 Delete 同款）</summary>
    public static void Delete(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;

        var trimmed = id.Trim();
        Global.Settings.CustomCores.RemoveAll(c => string.Equals(c.Id, trimmed, StringComparison.OrdinalIgnoreCase));

        foreach (var server in Global.Settings.Server)
        {
            if (string.Equals(server.ProtoExtra.CustomCoreId, trimmed, StringComparison.OrdinalIgnoreCase))
                server.ProtoExtra.CustomCoreId = null;
        }

        foreach (var sub in Global.Settings.Subscription)
        {
            if (string.Equals(sub.CustomCoreId, trimmed, StringComparison.OrdinalIgnoreCase))
                sub.CustomCoreId = null;
        }
    }

    /// <summary>加载归一（Configuration.CheckSetting 末尾调用，上游 NormalizeAll 同款）</summary>
    public static void NormalizeAll(Setting settings)
    {
        settings.CustomCores.RemoveAll(c => c == null || c.Protocol == "ExternalCli");

        var defaultProtocols = new HashSet<string>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var core in settings.CustomCores)
        {
            var trimmedId = core.Id?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(trimmedId) ||
                IsBuiltInCoreId(trimmedId) ||
                !seenIds.Add(trimmedId))
            {
                core.Id = Guid.NewGuid().ToString("N");
                seenIds.Add(core.Id);
            }
            else
            {
                core.Id = trimmedId;
            }

            core.Name = (core.Name ?? string.Empty).Trim();
            core.ExecutablePath = NormalizeExecutableInput(core.ExecutablePath);
            if (!Enum.IsDefined(core.Mode))
                core.Mode = CustomCoreMode.CliArguments;
            core.ArgumentsTemplate = NormalizeArgumentsInput(core.ArgumentsTemplate);
            core.ConfigFileExtension = NormalizeConfigExtension(core.ConfigFileExtension);
            core.ConfigTemplate = core.Mode == CustomCoreMode.CliArguments ? NormalizeConfigTemplate(core.ConfigTemplate) : string.Empty;

            if (core.IsProtocolDefault && !defaultProtocols.Add(core.Protocol))
                core.IsProtocolDefault = false;
        }
    }

    /// <summary>校验三条一致性（上游 Validate 同款）：参数模板必填；用了 {config_file} 必须有配置模板；反之亦然</summary>
    public static string? Validate(CustomCore core)
    {
        if (string.IsNullOrWhiteSpace(core.Name))
            return I18N.T("customCore.nameRequired");
        if (string.IsNullOrWhiteSpace(NormalizeExecutableInput(core.ExecutablePath)))
            return I18N.T("customCore.executableRequired");
        if (!SupportsMode(core.Protocol, core.Mode))
            return I18N.T("customCore.modeUnsupported");

        var hasConfigFilePlaceholder = core.ArgumentsTemplate.Contains("{config_file}", StringComparison.Ordinal);
        var hasConfigTemplate = NormalizeConfigTemplate(core.ConfigTemplate).Length > 0;
        if (core.Mode == CustomCoreMode.CliArguments)
        {
            if (NormalizeArgumentsInput(core.ArgumentsTemplate).Length == 0)
                return I18N.T("customCore.argumentsRequired");
            if (hasConfigFilePlaceholder && !hasConfigTemplate)
                return I18N.T("customCore.configTemplateRequired");
            if (hasConfigTemplate && !hasConfigFilePlaceholder)
                return I18N.T("customCore.configFilePlaceholderRequired");
        }

        return null;
    }

    /// <summary>样例节点（UI「预览渲染结果」用；字段取值与真实节点同源）</summary>
    public static Server CreateSampleServer(string protocol)
    {
        Server server = protocol switch
        {
            "VLESS" => new VLESSServer { TransferProtocol = "tcp", TLSSecureType = "tls", ServerName = "sni.example.com" },
            "VMess" => new VMessServer { TransferProtocol = "ws", TLSSecureType = "tls", ServerName = "sni.example.com", Path = "/wss" },
            "Trojan" => new TrojanServer { TLSSecureType = "tls", Host = "sni.example.com" },
            "AnyTLS" => new AnytlsServer { Host = "sni.example.com" },
            "Hysteria2" => new Hysteria2Server { Host = "sni.example.com" },
            "TUIC" => new TUICServer { Host = "sni.example.com" },
            _ => new ShadowsocksServer()
        };
        server.Remark = "sample";
        server.Hostname = "203.0.113.10";
        server.Port = 443;
        return server;
    }

    #region 渲染引擎（上游原样移植）

    public static string RenderArguments(string? template, Server server, string resolvedAddress, string localAddress, ushort localPort, string? configFilePath = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        var input = NormalizeArgumentsInput(template);
        if (input.Length == 0)
            return string.Empty;

        var tokens = BuildTokenMap(server, resolvedAddress, localAddress, localPort, configFilePath);
        var sb = new StringBuilder(input.Length + 32);
        var inQuotes = false;
        var precedingBackslashes = 0;

        RenderCliSegment(input, tokens, sb, ref inQuotes, ref precedingBackslashes);
        return sb.ToString().Trim();
    }

    public static string RenderConfigTemplate(string? template, string? fileExtension, Server server, string resolvedAddress, string localAddress, ushort localPort)
    {
        ArgumentNullException.ThrowIfNull(server);
        var normalized = NormalizeConfigTemplate(template);
        if (normalized.Length == 0)
            return string.Empty;

        var ext = NormalizeConfigExtension(fileExtension);
        var tokens = BuildTokenMap(server, resolvedAddress, localAddress, localPort);
        var sb = new StringBuilder(normalized.Length + 64);
        var inDoubleQuotes = false;
        var inSingleQuotes = false;
        var precedingBackslashes = 0;

        RenderConfigSegment(normalized, ext, tokens, sb, ref inDoubleQuotes, ref inSingleQuotes, ref precedingBackslashes);
        return sb.ToString();
    }

    /// <summary>token 表（方案 9.2：改读我们的访问器与 ProtoExtra；字段名与上游语义对齐）</summary>
    private static Dictionary<string, string> BuildTokenMap(
        Server server,
        string resolvedAddress,
        string localAddress,
        ushort localPort,
        string? configFilePath = null)
    {
        var extra = server.ProtoExtra;
        var ssr = server as ShadowsocksRServer;
        var ss = server as ShadowsocksServer;
        var trojan = server as TrojanServer;
        var vless = server as VLESSServer;
        var vmess = server as VMessServer;
        var method = ssr?.EncryptMethod ?? ss?.EncryptMethod ?? string.Empty;
        var uuid = server switch
        {
            TUICServer tuic => tuic.Uuid,
            VLESSServer vl => vl.UserID,
            VMessServer vm => vm.UserID,
            _ => string.Empty
        };
        var publicKey = vless?.RealityPublicKey ?? string.Empty;
        var obfs = string.IsNullOrEmpty(extra.Obfs) || extra.Obfs == "none" ? string.Empty : extra.Obfs;
        var host = server.Hostname ?? string.Empty;
        var portText = server.Port.ToString(CultureInfo.InvariantCulture);
        var localPortText = localPort.ToString(CultureInfo.InvariantCulture);

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["address"] = resolvedAddress,
            ["address_port"] = $"{ProxyUriHost(resolvedAddress)}:{portText}",
            ["host"] = host,
            ["host_port"] = $"{ProxyUriHost(host)}:{portText}",
            ["port"] = portText,
            ["local_addr"] = localAddress,
            ["local_addr_port"] = $"{ProxyUriHost(localAddress)}:{localPortText}",
            ["local_port"] = localPortText,
            ["remarks"] = server.Remark ?? string.Empty,
            ["username"] = server switch
            {
                Socks5Server socks5 => socks5.Username ?? string.Empty,
                SSHServer ssh => ssh.User,
                TrustTunnelServer tt => tt.Username,
                ShadowQUICServer sq => sq.Username,
                MieruServer mieru => mieru.Username,
                NaiveServer naive => naive.Username,
                MasqueServer masque => masque.Username,
                HttpServer http => http.Username,
                _ => string.Empty
            },
            ["password"] = server switch
            {
                TUICServer or VMessServer or VLESSServer => string.Empty,
                ShadowTLSServer st => st.Password,
                MieruServer mieru => mieru.Password,
                ShadowQUICServer sq => sq.Password,
                NaiveServer naive => naive.Password,
                MasqueServer masque => masque.Password,
                TrustTunnelServer tt => tt.Password,
                HttpServer http => http.Password,
                WireGuardServer wgs => wgs.PrivateKey,
                _ => (server as ShadowsocksServer)?.Password ?? (server as Socks5Server)?.Password ?? string.Empty
            },
            ["uuid"] = uuid,
            ["method"] = method,
            ["plugin"] = ss?.Plugin ?? string.Empty,
            ["plugin_opts"] = ss?.PluginOption ?? string.Empty,
            ["ssr_protocol"] = ssr?.Protocol ?? string.Empty,
            ["ssr_protocol_param"] = ssr?.ProtocolParam ?? string.Empty,
            ["ssr_obfs"] = ssr?.OBFS ?? string.Empty,
            ["ssr_obfs_param"] = ssr?.OBFSParam ?? string.Empty,
            ["network"] = server.GetNetwork(),
            ["header_type"] = server switch
            {
                VLESSServer vl => vl.FakeType ?? string.Empty,
                VMessServer vm => vm.FakeType ?? string.Empty,
                _ => string.Empty
            },
            ["request_host"] = server.GetRequestHost() ?? string.Empty,
            ["path"] = server.GetPath() ?? string.Empty,
            ["security"] = server.GetTlsSecurity(),
            ["sni"] = server.GetSni() ?? string.Empty,
            ["alpn"] = server.GetAlpn() is { Count: > 0 } alpn ? string.Join(",", alpn) : (extra.Alpn ?? string.Empty),
            ["fingerprint"] = server.GetFingerprint() ?? string.Empty,
            ["insecure"] = server.GetAllowInsecure() == true ? "true" : string.Empty,
            ["flow"] = server.GetFlow() ?? string.Empty,
            ["alter_id"] = vmess?.AlterID.ToString(CultureInfo.InvariantCulture) ?? "0",
            ["vmess_security"] = vmess?.EncryptMethod ?? string.Empty,
            ["vless_encryption"] = extra.VlessEncryption ?? string.Empty,
            ["public_key"] = publicKey,
            ["short_id"] = vless?.RealityShortId ?? string.Empty,
            ["spider_x"] = extra.SpiderX ?? string.Empty,
            ["obfs"] = obfs,
            ["obfs_password"] = (server as Hysteria2Server)?.ObfsPassword ?? string.Empty,
            ["up_mbps"] = (server as Hysteria2Server) is { UpMbps: > 0 } hy2Up ? hy2Up.UpMbps.ToString(CultureInfo.InvariantCulture) : string.Empty,
            ["down_mbps"] = (server as Hysteria2Server) is { DownMbps: > 0 } hy2Down ? hy2Down.DownMbps.ToString(CultureInfo.InvariantCulture) : string.Empty,
            ["ports"] = (server as Hysteria2Server)?.Ports ?? string.Empty,
            ["hop_interval"] = (server as Hysteria2Server)?.HopInterval ?? string.Empty,
            ["congestion"] = (server as TUICServer)?.CongestionControl ?? string.Empty,
            ["udp_relay_mode"] = (server as TUICServer)?.UdpRelayMode ?? string.Empty,
            ["naive_quic"] = extra.NaiveQuic == true ? "true" : string.Empty,
            ["uot"] = extra.Uot == true ? "true" : string.Empty,
            ["private_key"] = (server as WireGuardServer)?.PrivateKey ?? string.Empty,
            ["preshared_key"] = (server as WireGuardServer)?.PreSharedKey ?? string.Empty,
            ["interface_addr"] = (server as WireGuardServer)?.LocalAddresses ?? string.Empty,
            ["reserved"] = extra.WgReserved ?? string.Empty,
            ["mtu"] = (server as WireGuardServer) is { MTU: > 0 } wgMtu ? wgMtu.MTU.ToString(CultureInfo.InvariantCulture) : string.Empty,
            ["shadowtls_version"] = extra.ShadowTlsVersion?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            ["shadowtls_password"] = extra.ShadowTlsPassword ?? string.Empty,
            ["masque_path"] = extra.MasquePath ?? string.Empty,
            ["mieru_transport"] = extra.MieruTransport ?? string.Empty,
            ["mieru_port_range"] = extra.MieruPortRange ?? string.Empty,
            ["shadowquic_versions"] = extra.ShadowQuicVersions ?? string.Empty,
            ["trusttunnel_quic"] = extra.TrustTunnelQuic == true ? "true" : string.Empty,
            ["config_file"] = configFilePath ?? string.Empty
        };
    }

    private static string ProxyUriHost(string address)
    {
        return System.Net.IPAddress.TryParse(address, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            ? $"[{address}]"
            : address;
    }

    private static void RenderCliSegment(
        string segment,
        IReadOnlyDictionary<string, string> tokens,
        StringBuilder sb,
        ref bool inQuotes,
        ref int precedingBackslashes)
    {
        for (var i = 0; i < segment.Length; i++)
        {
            var ch = segment[i];
            if (ch == '\\')
            {
                precedingBackslashes++;
                sb.Append(ch);
                continue;
            }

            if (ch == '"')
            {
                if (precedingBackslashes % 2 == 0)
                    inQuotes = !inQuotes;
                precedingBackslashes = 0;
                sb.Append(ch);
                continue;
            }

            precedingBackslashes = 0;

            if (ch == '{')
            {
                if (TryParseConditional(segment, i, tokens, out var condBody, out var condMatched, out var condClose))
                {
                    if (condMatched)
                    {
                        RenderCliSegment(condBody, tokens, sb, ref inQuotes, ref precedingBackslashes);
                    }
                    else if (!inQuotes && sb.Length > 0 && char.IsWhiteSpace(sb[^1]) &&
                             condClose + 1 < segment.Length && char.IsWhiteSpace(segment[condClose + 1]))
                    {
                        i = condClose + 1;
                        continue;
                    }

                    i = condClose;
                    continue;
                }

                if (TryResolvePlaceholder(segment, i, tokens, out var val, out var close))
                {
                    var followedByQuote = inQuotes && close + 1 < segment.Length && segment[close + 1] == '"';
                    sb.Append(FormatWindowsArgValue(val, inQuotes, followedByQuote));
                    i = close;
                    continue;
                }
            }

            sb.Append(ch);
        }
    }

    private static void RenderConfigSegment(
        string segment,
        string ext,
        IReadOnlyDictionary<string, string> tokens,
        StringBuilder sb,
        ref bool inDoubleQuotes,
        ref bool inSingleQuotes,
        ref int precedingBackslashes)
    {
        for (var i = 0; i < segment.Length; i++)
        {
            var ch = segment[i];
            if (ch is '\r' or '\n')
            {
                if (ext != ".json")
                {
                    inDoubleQuotes = false;
                    inSingleQuotes = false;
                }
                precedingBackslashes = 0;
                sb.Append(ch);
                continue;
            }

            if (ch == '\\' && !inSingleQuotes)
            {
                precedingBackslashes++;
                sb.Append(ch);
                continue;
            }

            if (ch == '"' && !inSingleQuotes)
            {
                if (precedingBackslashes % 2 == 0)
                    inDoubleQuotes = !inDoubleQuotes;
                precedingBackslashes = 0;
                sb.Append(ch);
                continue;
            }

            if (ch == '\'' && ext != ".json" && !inDoubleQuotes)
            {
                precedingBackslashes = 0;
                if (inSingleQuotes && i + 1 < segment.Length && segment[i + 1] == '\'')
                {
                    sb.Append("''");
                    i++;
                    continue;
                }

                inSingleQuotes = !inSingleQuotes;
                sb.Append(ch);
                continue;
            }

            precedingBackslashes = 0;

            if (ch == '{')
            {
                if (TryParseConditional(segment, i, tokens, out var condBody, out var condMatched, out var condClose))
                {
                    if (condMatched)
                        RenderConfigSegment(condBody, ext, tokens, sb, ref inDoubleQuotes, ref inSingleQuotes, ref precedingBackslashes);

                    i = condClose;
                    continue;
                }

                if (TryResolvePlaceholder(segment, i, tokens, out var val, out var close))
                {
                    sb.Append(FormatConfigValue(val, ext, inDoubleQuotes, inSingleQuotes));
                    i = close;
                    continue;
                }
            }

            sb.Append(ch);
        }
    }

    private static bool TryParseConditional(
        string text,
        int startIndex,
        IReadOnlyDictionary<string, string> tokens,
        out string body,
        out bool matched,
        out int closeIndex)
    {
        body = string.Empty;
        matched = false;
        closeIndex = -1;

        if (startIndex + 2 >= text.Length || text[startIndex + 1] != '?')
            return false;

        var colon = text.IndexOf(':', startIndex + 2);
        if (colon <= startIndex + 2)
            return false;

        var key = text[(startIndex + 2)..colon].Trim();
        if (!IsValidTokenIdentifier(key) || !tokens.TryGetValue(key, out var rawVal))
            return false;

        var depth = 1;
        for (var pos = colon + 1; pos < text.Length; pos++)
        {
            if (text[pos] == '{')
            {
                depth++;
            }
            else if (text[pos] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    body = text[(colon + 1)..pos];
                    matched = !string.IsNullOrEmpty(rawVal);
                    closeIndex = pos;
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryResolvePlaceholder(
        string text,
        int startIndex,
        IReadOnlyDictionary<string, string> tokens,
        out string value,
        out int closeIndex)
    {
        value = string.Empty;
        closeIndex = -1;

        var close = text.IndexOf('}', startIndex + 1);
        if (close <= startIndex + 1)
            return false;

        var expr = text[(startIndex + 1)..close];
        if (expr.IndexOfAny(['{', '\r', '\n', '"', ':']) >= 0)
            return false;

        var parts = expr.Split('|');
        var primaryKey = parts[0].Trim();
        if (!IsValidTokenIdentifier(primaryKey) || !tokens.ContainsKey(primaryKey))
            return false;

        for (var p = 0; p < parts.Length; p++)
        {
            var part = parts[p].Trim();
            if (IsValidTokenIdentifier(part) && tokens.TryGetValue(part, out var candidate))
            {
                if (!string.IsNullOrEmpty(candidate))
                {
                    value = candidate;
                    break;
                }
            }
            else if (p == parts.Length - 1)
            {
                value = part;
                break;
            }
        }

        closeIndex = close;
        return true;
    }

    private static bool IsValidTokenIdentifier(string key) =>
        key.Length > 0 && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static string FormatConfigValue(string value, string ext, bool inDoubleQuotes, bool inSingleQuotes)
    {
        if (ext == ".json")
            return JsonEncodedText.Encode(value, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();

        if (inSingleQuotes)
            return NormalizeArgumentsInput(value).Replace("'", "''", StringComparison.Ordinal);

        if (inDoubleQuotes)
        {
            return ext is ".yaml" or ".toml"
                ? JsonEncodedText.Encode(value, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString()
                : value.Replace("\\", "\\\\", StringComparison.Ordinal)
                    .Replace("\"", "\\\"", StringComparison.Ordinal)
                    .Replace("\r\n", "\\n", StringComparison.Ordinal)
                    .Replace("\n", "\\n", StringComparison.Ordinal)
                    .Replace("\r", "\\r", StringComparison.Ordinal);
        }

        return NormalizeArgumentsInput(value);
    }

    private static string FormatWindowsArgValue(string value, bool alreadyQuoted, bool followedByQuote)
    {
        if (alreadyQuoted)
            return EscapeEmbeddedQuotes(value, doubleTrailingBackslashes: followedByQuote);

        if (value.Length > 0 && !value.Any(c => char.IsWhiteSpace(c) || c == '"'))
            return value;

        return "\"" + EscapeEmbeddedQuotes(value, doubleTrailingBackslashes: true) + "\"";
    }

    private static string EscapeEmbeddedQuotes(string value, bool doubleTrailingBackslashes)
    {
        var sb = new StringBuilder(value.Length);
        var backslashes = 0;
        foreach (var c in value)
        {
            if (c == '\\')
            {
                backslashes++;
            }
            else if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0)
                {
                    sb.Append('\\', backslashes);
                    backslashes = 0;
                }
                sb.Append(c);
            }
        }

        if (backslashes > 0)
            sb.Append('\\', doubleTrailingBackslashes ? backslashes * 2 : backslashes);

        return sb.ToString();
    }

    #endregion
}
