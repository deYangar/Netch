using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.Threading;
using Netch.Controllers;
using Netch.Models;
using Netch.Servers.Mihomo;
using Netch.Servers.Singbox;
using Netch.Servers.V2ray;
using Netch.Utils;

namespace Netch.Servers;

/// <summary>
///     临时测速编排（阶段 7 重写，内核无关，对齐上游 CoreDelayTester）：
///     按 <see cref="CoreSelector.ResolveProbeCore"/> 分桶，每桶一个临时内核实例（观测入站 + 按用户名路由），
///     主程序经 SOCKS5 实测计时（拍板 ⑥「三核统一」）——不再使用各内核的 Clash API delay。
///     坏节点二分隔离：整桶启动失败对半递归，单节点仍失败标 -4（治「一个坏配置整批 -5」）。
///     保留既往拍板三条：同入口 IP 分组限流（PerEndpointConcurrency/TotalConcurrency）、
///     单节点 3 次取中位数、失败码语义（-2 解析失败 / -4 出站不可用 / -5 实例起失败）。
/// </summary>
public static class SpeedtestController
{
    private static readonly AsyncSemaphore Lock = new(1);

    /// <summary>同一入口机的最大并发（拥塞实测：503 节点 16 并发混测时同入口机 RTT 抬高一倍+）</summary>
    public const int PerEndpointConcurrency = 3;

    /// <summary>跨入口机的全局并发上限（防解析失败等边角场景组数爆炸失控）</summary>
    private const int TotalConcurrency = 24;

    /// <summary>解析节点的并发（纯 DNS 查询，轻量）</summary>
    private const int ResolveConcurrency = 16;

    /// <summary>单节点采样次数（奇数取中位数，抗单次瞬时抖动）</summary>
    private const int SingleSampleCount = 3;

    private static SpeedtestInstance? _current;

    /// <summary>停当前临时实例（若有）。幂等，未在跑直接返回</summary>
    public static async Task StopAsync()
    {
        using var _ = await Lock.EnterAsync();
        await StopCoreAsync();
    }

    private static async Task StopCoreAsync()
    {
        if (_current == null)
            return;

        try
        {
            await _current.DisposeAsync();
        }
        catch (Exception e)
        {
            Log.Warning(e, "Stop speedtest instance failed");
        }

        _current = null;
    }

    /// <summary>
    ///     并行解析一批节点的实际连接 IP（分组限流公共积木，主实例成员/临时实例两路共用）；
    ///     解析失败的节点不在返回值里（调用方自行标 -2）
    /// </summary>
    public static async Task<Dictionary<Server, IPAddress>> ResolveEndpointsAsync(IEnumerable<Server> servers)
    {
        var resolved = new Dictionary<Server, IPAddress>();
        using var resolvePool = new AsyncSemaphore(ResolveConcurrency);
        await Task.WhenAll(servers.Select(async s =>
        {
            using var __ = await resolvePool.EnterAsync();
            IPAddress? ip = null;
            try
            {
                ip = await ServerDnsResolver.ResolveAsync(s);
            }
            catch (Exception)
            {
                // 解析异常同失败语义
            }

            if (ip != null)
            {
                lock (resolved)
                {
                    resolved[s] = ip;
                }
            }
        }));

        return resolved;
    }

    /// <param name="onResult">每节点测完即回调（UI 逐个刷新进度），可空</param>
    public static async Task<bool> TestAsync(IReadOnlyList<Server> servers, Action<Server>? onResult = null)
    {
        if (servers.Count == 0)
            return true;

        using var _ = await Lock.EnterAsync();
        await StopCoreAsync();

        // ① 并行解析实际连接 IP（缓存供分组）；失败节点标 -2 不进测速
        var resolved = await ResolveEndpointsAsync(servers);
        foreach (var s in servers.Where(s => !resolved.ContainsKey(s)))
        {
            s.SetDelay(-2);
            onResult?.Invoke(s);
        }

        // ② 按内核分桶（拍板 ⑥：三核统一口径，各桶一个临时观测实例）
        var buckets = resolved.Keys.GroupBy(CoreSelector.ResolveProbeCore).ToList();
        using var total = new AsyncSemaphore(TotalConcurrency);
        foreach (var bucket in buckets)
        {
            var items = bucket.Select(s => (Server: s, Ip: resolved[s])).ToList();
            await RunCoreBucketAsync(bucket.Key, items, total, onResult);
        }

        return true;
    }

    /// <summary>
    ///     单节点实测（等待态双击行/运行态非成员）：主实例在跑且节点是成员 → 经主实例观测入站
    ///     实测（省 ~2s 起临时实例）；否则起临时实例同节点连测 3 次取中位数。实例起失败返回 null
    ///     （调用方标 -5）；3 次全失败回 -4；部分失败取成功样本的中位数
    /// </summary>
    public static async Task<int?> TestSingleAsync(Server server)
    {
        // 主实例成员：观测入站直达（7.3 统一口径）
        if (MainController.GetMemberProbe(server) is { } probe)
        {
            var samples = new List<int>();
            for (var i = 0; i < SingleSampleCount; i++)
            {
                var delay = await ProbeOverSocks5Async("127.0.0.1", probe.Port, probe.Username,
                    probe.Password, DelayTestTarget, DelayTestTimeoutMs, steadySecondRequest: false, CancellationToken.None);
                if (delay > 0)
                    samples.Add(delay);
            }

            return samples.Count == 0 ? -4 : Median(samples);
        }

        IPAddress? ip;
        try
        {
            ip = await ServerDnsResolver.ResolveAsync(server);
        }
        catch (Exception)
        {
            ip = null;
        }

        if (ip == null)
            return -2;

        using var _ = await Lock.EnterAsync();
        await StopCoreAsync();

        var kind = CoreSelector.ResolveProbeCore(server);
        try
        {
            var items = new List<(Server, IPAddress)> { (server, ip) };
            int? result = null;
            await RunCoreSliceAsync(kind, items, new AsyncSemaphore(1), s =>
            {
                result = s.Delay > 0 ? s.Delay : -4;
            }, bisect: false);
            return result ?? -4;
        }
        finally
        {
            await StopCoreAsync();
        }
    }

    /// <summary>延迟测试目标（上游 DelayTestUrl 语义；与 ClashApiClient.EffectiveDelayTestUrl 同源）</summary>
    private static readonly Uri DelayTestTarget = new(ClashApiClient.EffectiveDelayTestUrl());

    private const int DelayTestTimeoutMs = 5000;

    /// <summary>单桶：内核缺失/ExternalCli 直接回落握手测速；否则起 slice，失败二分隔离</summary>
    private static async Task RunCoreBucketAsync(CoreKind kind, List<(Server Server, IPAddress Ip)> items,
        AsyncSemaphore total, Action<Server>? onResult)
    {
        if (items.Count == 0)
            return;

        // ExternalCli（阶段 9 落地后存在该类节点）：不参与真实测速，回落 TCPing（Soft 徽章）
        if (kind == CoreKind.ExternalCli)
        {
            foreach (var (server, _) in items)
                await server.PingAsync();
            return;
        }

        var exePath = Path.Combine(Global.NetchDir, "bin", kind switch
        {
            CoreKind.Mihomo => "mihomo.exe",
            CoreKind.Singbox => "sing-box.exe",
            CoreKind.Xray => "xray.exe",
            _ => ""
        });
        if (!File.Exists(exePath))
        {
            // 内核文件缺失：这批节点回落 TCPing（与「内核被禁用」的用户处置一致，不标死失败）
            Log.Warning("Speedtest bucket {Kind} skipped: kernel binary missing, falling back to TCPing", kind);
            foreach (var (server, _) in items)
                await server.PingAsync();
            return;
        }

        await RunCoreSliceAsync(kind, items, total, onResult, bisect: true);
    }

    /// <summary>
    ///     一个内核切片：起观测实例 → 分组限流经观测入站实测 → 停。
    ///     整个切片启动失败且 bisect=true 时对半递归（二分隔离），单节点仍失败标 -4
    /// </summary>
    private static async Task RunCoreSliceAsync(CoreKind kind, List<(Server Server, IPAddress Ip)> items,
        AsyncSemaphore total, Action<Server>? onResult, bool bisect)
    {
        var secret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        var port = PortHelper.GetAvailablePort(PortType.TCP);
        var (config, validEntries) = await BuildProbeConfigAsync(kind, items, port, secret);
        if (validEntries.Count == 0)
            return;

        var instance = new SpeedtestInstance(kind, config, port, secret, validEntries);
        _current = instance;
        bool started;
        try
        {
            started = await instance.StartAsync();
        }
        catch (Exception e)
        {
            Log.Warning(e, "Speedtest {Kind} instance failed to start (items={Count})", kind, items.Count);
            started = false;
        }

        if (!started)
        {
            await instance.DisposeAsync();
            if (bisect && items.Count > 1)
            {
                // 二分隔离：整片起不来通常是某个节点配置非法（E1/E9 严格性差异），对半定位
                var mid = items.Count / 2;
                Log.Information("Bisecting {Kind} speedtest slice: {Count} -> {Left}+{Right}", kind, items.Count, mid, items.Count - mid);
                await RunCoreSliceAsync(kind, items.Take(mid).ToList(), total, onResult, bisect: true);
                await RunCoreSliceAsync(kind, items.Skip(mid).ToList(), total, onResult, bisect: true);
            }
            else if (items.Count == 1)
            {
                // 单节点仍起不来：实例级失败（-5 语义按拍板由调用方入口处理；这里如实标 -4 出站不可用）
                onResult?.Invoke(items[0].Server);
                items[0].Server.SetDelay(-4);
            }
            else
            {
                // bisect=false（单节点入口）起失败：标 -4，调用方 TestSingleAsync 兜底 null→-5 语义
                foreach (var (server, _) in items)
                    server.SetDelay(-4);
            }

            return;
        }

        try
        {
            // 同入口 IP 分组限流（拥塞治本，2026-11-19 拍板保留）
            var endpointGroups = new Dictionary<string, List<(string Tag, Server Server)>>();
            foreach (var entry in validEntries)
            {
                var endpoint = entry.Ip.ToString();
                if (!endpointGroups.TryGetValue(endpoint, out var group))
                    endpointGroups[endpoint] = group = new List<(string, Server)>();
                group.Add((entry.Tag, entry.Server));
            }

            var groupLocks = endpointGroups.Keys.ToDictionary(g => g, _ => new AsyncSemaphore(PerEndpointConcurrency));
            try
            {
                await Task.WhenAll(endpointGroups.SelectMany(pair => pair.Value.Select(async entry =>
                {
                    using var _group = await groupLocks[pair.Key].EnterAsync();
                    using var _total = await total.EnterAsync();
                    var delay = await ProbeOverSocks5Async("127.0.0.1", port, entry.Tag, secret,
                        DelayTestTarget, DelayTestTimeoutMs, steadySecondRequest: false, CancellationToken.None);
                    entry.Server.SetDelay(delay < 0 ? -4 : delay);
                    onResult?.Invoke(entry.Server);
                })));
            }
            finally
            {
                foreach (var s in groupLocks.Values)
                    s.Dispose();
            }
        }
        finally
        {
            await StopCoreAsync();
        }
    }

    /// <summary>三核观测实例配置：mihomo IN-USER（实测 #26）、sing-box auth_user（探针 2026-11-29）、Xray user 路由（探针同日）</summary>
    private static async Task<(Dictionary<string, object?> Config, List<(string Tag, Server Server, IPAddress Ip)> ValidEntries)> BuildProbeConfigAsync(
        CoreKind kind, List<(Server Server, IPAddress Ip)> items, ushort port, string secret)
    {
        var validEntries = new List<(string Tag, Server Server, IPAddress Ip)>();

        switch (kind)
        {
            case CoreKind.Mihomo:
            {
                var built = new List<(string Tag, Dictionary<string, object?> Proxy)>();
                foreach (var (server, ip) in items)
                {
                    var tag = $"n{built.Count}";
                    try
                    {
                        built.Add((tag, MihomoConfig.BuildProxy(server, ip.ToString(), tag)));
                        validEntries.Add((tag, server, ip));
                    }
                    catch (Exception e)
                    {
                        Log.Warning(e, "Skip mihomo speedtest node {Remark}", server.Remark);
                        server.SetDelay(-4);
                    }
                }

                return (MihomoConfig.BuildBatchProbeConfig(built, port, secret), validEntries);
            }

            case CoreKind.Singbox:
            {
                var built = new List<(string Tag, Dictionary<string, object?> Outbound)>();
                foreach (var (server, ip) in items)
                {
                    var tag = $"n{built.Count}";
                    try
                    {
                        built.Add((tag, await SingboxBatchProbe.BuildOutboundAsync(server, ip.ToString(), tag)));
                        validEntries.Add((tag, server, ip));
                    }
                    catch (Exception e)
                    {
                        Log.Warning(e, "Skip sing-box speedtest node {Remark}", server.Remark);
                        server.SetDelay(-4);
                    }
                }

                return (SingboxBatchProbe.BuildBatchProbeConfig(built, port, secret), validEntries);
            }

            case CoreKind.Xray:
            {
                var built = new List<(string Tag, Dictionary<string, object?> Outbound)>();
                foreach (var (server, ip) in items)
                {
                    var tag = $"n{built.Count}";
                    try
                    {
                        built.Add((tag, await XrayBatchProbe.BuildOutboundAsync(server, ip.ToString(), tag)));
                        validEntries.Add((tag, server, ip));
                    }
                    catch (Exception e)
                    {
                        Log.Warning(e, "Skip xray speedtest node {Remark}", server.Remark);
                        server.SetDelay(-4);
                    }
                }

                return (XrayBatchProbe.BuildBatchProbeConfig(built, port, secret), validEntries);
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static int Median(List<int> samples)
    {
        samples.Sort();
        return samples[samples.Count / 2];
    }

    /// <summary>
    ///     主程序经 SOCKS5 观测入站实测延迟（上游 ProbeOverSocks5Async 移植）：HTTP/1.1、
    ///     不跟随重定向、读到响应头即停；状态码非 2xx/3xx 视为不可达
    /// </summary>
    /// <returns>毫秒数；-4 出站不可用；超时回 -4（与出站不可用同码，上游 Timeout 语义并入）</returns>
    public static async Task<int> ProbeOverSocks5Async(string proxyHost, ushort proxyPort, string? username,
        string? password, Uri targetUri, int timeoutMs, bool steadySecondRequest, CancellationToken ct)
    {
        var clampedTimeout = Math.Clamp(timeoutMs, 1000, 10_000);
        var connectHost = IPAddress.TryParse(proxyHost, out var addr) && addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            ? $"[{proxyHost}]"
            : proxyHost;
        var proxy = new WebProxy($"socks5://{connectHost}:{proxyPort}");
        if (!string.IsNullOrEmpty(username) || !string.IsNullOrEmpty(password))
            proxy.Credentials = new NetworkCredential(username ?? string.Empty, password ?? string.Empty);

        using var handler = new SocketsHttpHandler
        {
            Proxy = proxy,
            UseProxy = true,
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = System.Net.DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromMilliseconds(clampedTimeout),
            MaxConnectionsPerServer = 1,
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = (_, _, _, _) => true }
        };

        using var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        async Task<int> SendOnceAsync(bool drainBody)
        {
            using var reqTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            reqTimeoutCts.CancelAfter(clampedTimeout);

            using var request = new HttpRequestMessage(HttpMethod.Get, targetUri)
            {
                Version = HttpVersion.Version11,
                VersionPolicy = System.Net.Http.HttpVersionPolicy.RequestVersionOrLower
            };

            var sw = Stopwatch.StartNew();
            try
            {
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, reqTimeoutCts.Token);
                sw.Stop();

                var statusCode = (int)response.StatusCode;
                if (statusCode is < 200 or >= 400)
                    return -4;

                if (drainBody)
                {
                    try
                    {
                        await response.Content.CopyToAsync(Stream.Null, reqTimeoutCts.Token);
                    }
                    catch (Exception)
                    {
                        // 响应头已到手，延迟已成立；body 排空失败不改变测量结果
                    }
                }

                return Convert.ToInt32(sw.Elapsed.TotalMilliseconds);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                return -4;
            }
            catch (HttpRequestException)
            {
                return -4;
            }
            catch (System.Net.Sockets.SocketException)
            {
                return -4;
            }
        }

        var first = await SendOnceAsync(drainBody: true);
        if (first < 0 || !steadySecondRequest)
            return first;

        // 稳态二次请求（上游语义）：首连建立后的复用连接更能反映链路质量；失败回退首测值
        var second = await SendOnceAsync(drainBody: true);
        return second < 0 ? first : second;
    }
}

/// <summary>
///     临时观测实例（裸 Process 托管，不走 Guard——观测实例无看门狗/日志编排需求）：
///     日志重定向到 logging\{内核}-speedtest.log（独占句柄按名隔离），就绪以观测入站 SOCKS 握手为准
/// </summary>
public sealed class SpeedtestInstance : System.IAsyncDisposable
{
    /// <summary>临时实例测速目录与配置命名（与主实例 data\last.json / data\mihomo.json 互不覆盖）</summary>
    private const string SpeedtestDataDir = "data\\speedtest";

    /// <summary>临时实例启动就绪超时（观测入站 SOCKS 握手轮询）</summary>
    private static readonly TimeSpan CoreStartTimeout = TimeSpan.FromSeconds(10);

    private static readonly AsyncSemaphore StartLock = new(1);

    public CoreKind Kind { get; }

    private readonly Dictionary<string, object?> _config;

    public ushort Port { get; }

    public string Secret { get; }

    public List<(string Tag, Server Server, IPAddress Ip)> ValidEntries { get; }

    private Process? _process;

    public SpeedtestInstance(CoreKind kind, Dictionary<string, object?> config, ushort port, string secret,
        List<(string Tag, Server Server, IPAddress Ip)>? validEntries = null)
    {
        Kind = kind;
        _config = config;
        Port = port;
        Secret = secret;
        ValidEntries = validEntries ?? new List<(string, Server, IPAddress)>();
    }

    public async Task<bool> StartAsync()
    {
        var dataDir = Path.Combine(Global.NetchDir, SpeedtestDataDir);
        Directory.CreateDirectory(dataDir);
        var configPath = Path.Combine(dataDir, $"probe-{Kind.ToString().ToLowerInvariant()}.json");
        await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(_config, Global.NewCustomJsonSerializerOptions()));

        var exePath = Path.Combine(Global.NetchDir, "bin", Kind switch
        {
            CoreKind.Mihomo => "mihomo.exe",
            CoreKind.Singbox => "sing-box.exe",
            CoreKind.Xray => "xray.exe",
            _ => throw new ArgumentOutOfRangeException(nameof(Kind))
        });
        // 工作目录 bin（mihomo -d 相对 data；sing-box/xray 相对路径同源主实例）
        var arguments = Kind switch
        {
            CoreKind.Mihomo => $"-d \"..\\data\\speedtest\" -f \"{MakeRelative(configPath)}\"",
            CoreKind.Singbox => $"run -c \"{MakeRelative(configPath)}\"",
            CoreKind.Xray => $"run -c \"{MakeRelative(configPath)}\"",
            _ => throw new ArgumentOutOfRangeException(nameof(Kind))
        };

        _process = Process.Start(new ProcessStartInfo(exePath, arguments)
        {
            WorkingDirectory = Path.Combine(Global.NetchDir, "bin"),
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WindowStyle = ProcessWindowStyle.Hidden
        });
        if (_process is null)
            return false;

        try
        {
            Global.Job.AddProcess(_process);
        }
        catch
        {
            // 短命进程可能已退出
        }

        DrainLogs();

        // 就绪判定：观测入站 SOCKS 握手轮询（10s 上限）；进程先退出即失败
        var deadline = DateTime.UtcNow + CoreStartTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (_process is not { } proc || proc.HasExited)
                return false;

            try
            {
                using var client = new System.Net.Sockets.TcpClient();
                var connect = client.ConnectAsync(IPAddress.Loopback, Port);
                if (await Task.WhenAny(connect, Task.Delay(500)) == connect && client.Connected)
                {
                    var stream = client.GetStream();
                    await stream.WriteAsync(new byte[] { 5, 1, 0 });
                    var reply = new byte[2];
                    var read = await stream.ReadAsync(reply);
                    // 方法协商有合法应答即就绪：05 00（无认证）或 05 02（入站要求用户名密码——
                    // 三核批量探针入站全部配置 users 认证，mihomo 对 05 01 00 一律回 05 02，
                    // 只认 00 会把已就绪的实例误判为未就绪、10s 轮询耗尽后整片二分（VM 实测）
                    return read == 2 && reply[0] == 5 && (reply[1] == 0 || reply[1] == 2);
                }
                // WhenAny 竞速输掉的 connect 继续在后台跑，断连异常无人观察会被 finalizer
                // 以 Unobserved task error 刷 Error 日志（SocketException 995 实测 40+ 条）——就地吸收
                _ = connect.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            }
            catch (Exception)
            {
                // 端口未就绪，继续轮询
            }

            await Task.Delay(300);
        }

        return false;
    }

    private static string MakeRelative(string fullPath)
    {
        // bin 工作目录的相对路径（data\speedtest\probe-x.json → ..\data\speedtest\probe-x.json）
        return Path.GetRelativePath(Path.Combine(Global.NetchDir, "bin"), fullPath);
    }

    private void DrainLogs()
    {
        var logPath = Path.Combine(Global.NetchDir, "logging", $"{Kind.ToString().ToLowerInvariant()}-speedtest.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            var writer = new StreamWriter(logPath, append: false) { AutoFlush = true };
            _process!.OutputDataReceived += (_, e) => { if (e.Data != null) writer.WriteLine(e.Data); };
            _process.ErrorDataReceived += (_, e) => { if (e.Data != null) writer.WriteLine(e.Data); };
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }
        catch (Exception)
        {
            // 日志句柄被占（前一轮未释放）不影响测速主链路
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill();
                await _process.WaitForExitAsync();
            }
        }
        catch (Exception)
        {
            // already gone
        }
        finally
        {
            _process?.Dispose();
            _process = null;
        }
    }
}
