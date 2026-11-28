using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using Netch.Interfaces;
using Netch.Localization;
using Netch.Models;
using Netch.Models.Modes;
using Netch.Models.Modes.ShareMode;
using Netch.Models.Modes.TunMode;
using Netch.Servers;
using Netch.Utils;

namespace Netch.Services;

/// <summary>环境探测 abstraction（可注入，测试用假探针）</summary>
internal interface IEnvironmentProbe
{
    bool IsWindowsVersionAtLeast(int major, int minor, int build);

    bool IsArm64Emulated();

    bool FileExists(string path);

    bool CanLoadNativeLibrary(string libraryName);

    bool? IsServiceRunning(string serviceName);

    /// <summary>系统目录（Npcap 兼容态检测用；fake 注入）</summary>
    string SystemDirectory { get; }

    /// <summary>上游没有，我们加：进程模式需要管理员（manifest requireAdministrator 之外的最后防线）</summary>
    bool IsElevated();
}

internal sealed class DefaultEnvironmentProbe : IEnvironmentProbe
{
    public static DefaultEnvironmentProbe Instance { get; } = new();

    private DefaultEnvironmentProbe()
    {
    }

    public bool IsWindowsVersionAtLeast(int major, int minor, int build) =>
        OperatingSystem.IsWindowsVersionAtLeast(major, minor, build);

    public bool IsArm64Emulated()
    {
        try
        {
            using var currentProcess = Process.GetCurrentProcess();
            // 手写 P/Invoke（CsWin32 0.1.588-beta 生成的签名带枚举类型命名空间与上游不同）：0xFFFFFFFF = IMAGE_FILE_MACHINE_UNKNOWN
            if (!NativeMethods.IsWow64Process2(currentProcess.Handle, out _, out var nativeMachine))
                return false;

            return nativeMachine == 0xAA64; // IMAGE_FILE_MACHINE_ARM64
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);
    }

    public bool FileExists(string path) => File.Exists(path);

    public bool CanLoadNativeLibrary(string libraryName)
    {
        if (!NativeLibrary.TryLoad(libraryName, out var handle))
            return false;

        NativeLibrary.Free(handle);
        return true;
    }

    public bool? IsServiceRunning(string serviceName)
    {
        try
        {
            using var service = new ServiceController(serviceName);
            return service.Status == ServiceControllerStatus.Running;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    public string SystemDirectory => Environment.SystemDirectory;

    public bool IsElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity)
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }
}

public enum NpcapStatus
{
    Ready,

    /// <summary>装了 Npcap 但没开 WinPcap 兼容模式（packet.dll 加载不到）</summary>
    MissingWinPcapCompat,

    Missing
}

/// <summary>依赖问题的作用域（聚合弹窗标题按此分组）</summary>
public enum DependencyScope
{
    CoreFiles,
    ProcessMode,
    TunMode,
    ShareMode
}

public enum DependencyActionKind
{
    None,
    OpenDirectory,
    OpenServices,
    OpenUrl
}

/// <summary>一条结构化的依赖问题：词条键 + 动作（打开目录/服务/下载页）+ 动作目标</summary>
public sealed record DependencyIssue(
    string Code,
    DependencyScope Scope,
    string Title,
    string Message,
    DependencyActionKind Action,
    string? ActionKey,
    string? ActionTarget);

/// <summary>
///     依赖预检失败（结构化多问题聚合）。继承 MessageException 沿用现有 catch 链弹窗，
///     hub 弹窗优先取 <see cref="Issues"/> 渲染动作按钮
/// </summary>
public sealed class DependencyException : MessageException
{
    public DependencyException(string scopeTitle, IReadOnlyList<DependencyIssue> issues) : base(scopeTitle)
    {
        ScopeTitle = scopeTitle;
        Issues = issues;
    }

    public string ScopeTitle { get; }

    public IReadOnlyList<DependencyIssue> Issues { get; }
}

/// <summary>启动时的全量环境体检报告（不阻断启动，关于页可导出）</summary>
public sealed record EnvironmentReport(
    bool IsOsSupported,
    bool IsArm64Emulated,
    bool IsElevated,
    IReadOnlyList<string> MissingCoreFiles,
    IReadOnlyList<string> MissingProcessFiles,
    IReadOnlyList<string> MissingTunFiles,
    IReadOnlyList<string> MissingShareFiles,
    NpcapStatus Npcap,
    bool HasVcRedistX64,
    bool? IsBfeRunning)
{
    public IReadOnlyList<string> AllMissingBinFiles { get; } = MissingCoreFiles
        .Concat(MissingProcessFiles)
        .Concat(MissingTunFiles)
        .Concat(MissingShareFiles)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();
}

/// <summary>
///     依赖自检（对齐上游 EnvironmentChecker）：
///     启动时出诊断报告（不阻断），加速前按「选中的内核 + 模式」预检依赖，问题聚合成带动作的异常。
///     最值得学的一点：GetIssuesForCore 只查决策选中的那个内核的文件——用户只用 SS，
///     就不该因为缺 xray.exe 被拦
/// </summary>
public static class EnvironmentChecker
{
    public const int MinimumWindowsBuild = 17763;
    public const string NpcapDownloadUrl = "https://npcap.com/";
    public const string VcRedistX64DownloadUrl = "https://aka.ms/vs/17/release/vc_redist.x64.exe";

    private const string SingboxFile = "bin\\sing-box.exe";
    private const string XrayFile = "bin\\xray.exe";
    private const string MihomoFile = "bin\\mihomo.exe";

    private static readonly string[] CoreFiles =
    [
        SingboxFile,
        XrayFile,
        MihomoFile
    ];

    private static readonly string[] ProcessFiles =
    [
        Constants.NFDriver,
        "bin\\nfapi.dll",
        "bin\\Redirector.bin"
    ];

    private static readonly string[] TunFiles =
    [
        Constants.WintunDllFile
    ];

    private static readonly string[] ShareFiles =
    [
        "bin\\pcap2socks.exe"
    ];

    public static bool IsOsSupported => DefaultEnvironmentProbe.Instance.IsWindowsVersionAtLeast(10, 0, MinimumWindowsBuild);

    public static EnvironmentReport Inspect(string? baseDir = null) =>
        Inspect(NormalizeBaseDir(baseDir), DefaultEnvironmentProbe.Instance);

    internal static EnvironmentReport Inspect(string baseDir, IEnvironmentProbe probe)
    {
        ArgumentNullException.ThrowIfNull(baseDir);
        ArgumentNullException.ThrowIfNull(probe);

        return new EnvironmentReport(
            probe.IsWindowsVersionAtLeast(10, 0, MinimumWindowsBuild),
            probe.IsArm64Emulated(),
            probe.IsElevated(),
            CollectMissingFiles(baseDir, CoreFiles, probe),
            CollectMissingFiles(baseDir, ProcessFiles, probe),
            CollectMissingFiles(baseDir, TunFiles, probe),
            CollectMissingFiles(baseDir, ShareFiles, probe),
            DetectNpcap(probe),
            probe.CanLoadNativeLibrary("vcruntime140.dll"),
            probe.IsServiceRunning("BFE"));
    }

    /// <summary>
    ///     按选中的内核预检（S6 的文件缺失分支）。decision 为 null 表示链式 SOCKS5 直出
    ///     （不经任何内核，MainController 直出分支），只查模式依赖
    /// </summary>
    public static IReadOnlyList<DependencyIssue> GetIssuesForCore(CoreDecision? decision, string? baseDir = null) =>
        GetIssuesForCore(decision, NormalizeBaseDir(baseDir), DefaultEnvironmentProbe.Instance);

    internal static IReadOnlyList<DependencyIssue> GetIssuesForCore(CoreDecision? decision, string baseDir, IEnvironmentProbe probe)
    {
        ArgumentNullException.ThrowIfNull(baseDir);
        ArgumentNullException.ThrowIfNull(probe);

        if (decision == null)
            return Array.Empty<DependencyIssue>();

        // 只查决策选中的那个内核；ExternalCli 由阶段 9 按自定义核心可执行文件查
        var requiredFile = decision.Kind switch
        {
            CoreKind.Singbox => SingboxFile,
            CoreKind.Xray => XrayFile,
            CoreKind.Mihomo => MihomoFile,
            _ => null
        };

        if (requiredFile == null || probe.FileExists(Path.Combine(baseDir, requiredFile)))
            return Array.Empty<DependencyIssue>();

        return
        [
            CreateMissingFilesIssue(DependencyScope.CoreFiles,
                I18N.T("env.coreFilesMissing"), [requiredFile], baseDir)
        ];
    }

    /// <summary>按模式的数据面需求预检（进程/TUN/共享各自的驱动与服务）</summary>
    public static IReadOnlyList<DependencyIssue> GetIssuesForMode(Mode mode, string? baseDir = null) =>
        GetIssuesForMode(mode, NormalizeBaseDir(baseDir), DefaultEnvironmentProbe.Instance);

    internal static IReadOnlyList<DependencyIssue> GetIssuesForMode(Mode mode, string baseDir, IEnvironmentProbe probe)
    {
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentNullException.ThrowIfNull(baseDir);
        ArgumentNullException.ThrowIfNull(probe);

        var issues = new List<DependencyIssue>();

        switch (mode.Type)
        {
            case ModeType.ProcessMode:
                if (probe.IsArm64Emulated())
                {
                    issues.Add(new DependencyIssue(
                        "arm64_driver_unsupported",
                        DependencyScope.ProcessMode,
                        I18N.T("env.arm64Unsupported"),
                        I18N.T("env.arm64Detail"),
                        DependencyActionKind.None, null, null));
                }

                var missingProcess = CollectMissingFiles(baseDir, ProcessFiles, probe);
                if (missingProcess.Count > 0)
                    issues.Add(CreateMissingFilesIssue(DependencyScope.ProcessMode,
                        I18N.T("env.processFilesMissing"), missingProcess, baseDir));

                if (probe.IsServiceRunning("BFE") == false)
                {
                    issues.Add(new DependencyIssue(
                        "bfe_service_stopped",
                        DependencyScope.ProcessMode,
                        I18N.T("env.bfeStopped"),
                        I18N.T("env.bfeStoppedDetail"),
                        DependencyActionKind.OpenServices,
                        I18N.T("env.actionOpenServices"),
                        "services.msc"));
                }

                if (!probe.IsElevated())
                {
                    issues.Add(new DependencyIssue(
                        "elevation_required",
                        DependencyScope.ProcessMode,
                        I18N.T("env.elevationRequired"),
                        I18N.T("env.elevationDetail"),
                        DependencyActionKind.None, null, null));
                }

                break;

            case ModeType.TunMode:
                // TUN 由 sing-box 承担（tun2socks 已退役），只查 wintun；不查 AVX2
                var missingTun = CollectMissingFiles(baseDir, TunFiles, probe);
                if (missingTun.Count > 0)
                    issues.Add(CreateMissingFilesIssue(DependencyScope.TunMode,
                        I18N.T("env.tunFilesMissing"), missingTun, baseDir));

                break;

            case ModeType.ShareMode:
                var missingShare = CollectMissingFiles(baseDir, ShareFiles, probe);
                if (missingShare.Count > 0)
                    issues.Add(CreateMissingFilesIssue(DependencyScope.ShareMode,
                        I18N.T("env.shareFilesMissing"), missingShare, baseDir));

                var npcap = DetectNpcap(probe);
                if (npcap == NpcapStatus.Missing)
                {
                    issues.Add(new DependencyIssue(
                        "npcap_missing",
                        DependencyScope.ShareMode,
                        I18N.T("env.npcapMissing"),
                        I18N.T("env.npcapMissingDetail"),
                        DependencyActionKind.OpenUrl,
                        I18N.T("env.actionOpenUrl"),
                        NpcapDownloadUrl));
                }
                else if (npcap == NpcapStatus.MissingWinPcapCompat)
                {
                    issues.Add(new DependencyIssue(
                        "npcap_winpcap_compat",
                        DependencyScope.ShareMode,
                        I18N.T("env.npcapCompat"),
                        I18N.T("env.npcapCompatDetail"),
                        DependencyActionKind.OpenUrl,
                        I18N.T("env.actionOpenUrl"),
                        NpcapDownloadUrl));
                }

                if (!probe.CanLoadNativeLibrary("vcruntime140.dll"))
                {
                    issues.Add(new DependencyIssue(
                        "vcredist_x64_missing",
                        DependencyScope.ShareMode,
                        I18N.T("env.vcredistMissing"),
                        I18N.T("env.vcredistDetail"),
                        DependencyActionKind.OpenUrl,
                        I18N.T("env.actionOpenUrl"),
                        VcRedistX64DownloadUrl));
                }

                break;
        }

        return issues;
    }

    /// <summary>
    ///     加速前预检（内核 + 模式合并）。有未解决问题时抛 <see cref="DependencyException"/>，
    ///     沿用 MessageException catch 链弹窗；恢复路径（RestartCoreAsync）请自行 catch 只记日志不弹窗
    /// </summary>
    public static void EnsureReady(CoreDecision? decision, Mode mode, string? baseDir = null) =>
        EnsureReady(decision, mode, NormalizeBaseDir(baseDir), DefaultEnvironmentProbe.Instance);

    internal static void EnsureReady(CoreDecision? decision, Mode mode, string baseDir, IEnvironmentProbe probe)
    {
        ArgumentNullException.ThrowIfNull(baseDir);
        ArgumentNullException.ThrowIfNull(probe);

        var coreIssues = GetIssuesForCore(decision, baseDir, probe);
        var modeIssues = GetIssuesForMode(mode, baseDir, probe);

        if (coreIssues.Count == 0 && modeIssues.Count == 0)
            return;

        var issues = coreIssues.Concat(modeIssues).ToArray();
        var scopeTitle = ResolveScopeTitle(issues);
        throw new DependencyException(scopeTitle, issues);
    }

    public static string FormatDiagnostics(EnvironmentReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var sb = new StringBuilder();
        sb.AppendLine($"{I18N.T("env.diagOs")}: build {Environment.OSVersion.Version.Build} (min {MinimumWindowsBuild})");
        sb.AppendLine($"{I18N.T("env.diagAdmin")}: {(report.IsElevated ? I18N.T("env.yes") : I18N.T("env.no"))}");
        sb.AppendLine($"{I18N.T("env.diagArm64")}: {(report.IsArm64Emulated ? I18N.T("env.yes") : I18N.T("env.no"))}");
        sb.AppendLine($"{I18N.T("env.diagCoreFiles")}: {FormatFiles(report.MissingCoreFiles)}");
        sb.AppendLine($"{I18N.T("env.diagProcessFiles")}: {FormatFiles(report.MissingProcessFiles)}");
        sb.AppendLine($"{I18N.T("env.diagTunFiles")}: {FormatFiles(report.MissingTunFiles)}");
        sb.AppendLine($"{I18N.T("env.diagShareFiles")}: {FormatFiles(report.MissingShareFiles)}");
        sb.AppendLine($"{I18N.T("env.diagBfe")}: {FormatBfeStatus(report.IsBfeRunning)}");
        sb.AppendLine($"{I18N.T("env.diagNpcap")}: {FormatNpcapStatus(report.Npcap)}");
        sb.Append($"{I18N.T("env.diagVcRedist")}: {(report.HasVcRedistX64 ? I18N.T("env.installed") : I18N.T("env.notInstalled"))}");
        return sb.ToString();
    }

    public static string FormatBfeStatus(bool? running) => running switch
    {
        true => I18N.T("env.running"),
        false => I18N.T("env.stopped"),
        null => I18N.T("env.unknown")
    };

    public static string FormatNpcapStatus(NpcapStatus status) => status switch
    {
        NpcapStatus.Ready => I18N.T("env.npcapReady"),
        NpcapStatus.MissingWinPcapCompat => I18N.T("env.npcapCompat"),
        _ => I18N.T("env.npcapMissing")
    };

    private static DependencyIssue CreateMissingFilesIssue(DependencyScope scope, string title, IReadOnlyList<string> files, string baseDir)
    {
        return new DependencyIssue(
            "missing_files",
            scope,
            title,
            I18N.TF("env.filesMissing0", string.Join(", ", files)),
            DependencyActionKind.OpenDirectory,
            I18N.T("env.actionOpenDirectory"),
            baseDir);
    }

    private static string FormatFiles(IReadOnlyList<string> missing)
    {
        return missing.Count == 0 ? I18N.T("env.complete") : I18N.TF("env.missing0", string.Join(", ", missing));
    }

    private static NpcapStatus DetectNpcap(IEnvironmentProbe probe)
    {
        if (probe.CanLoadNativeLibrary("packet.dll"))
            return NpcapStatus.Ready;

        var npcapPacketPath = Path.Combine(probe.SystemDirectory, "Npcap", "Packet.dll");
        return probe.FileExists(npcapPacketPath)
            ? NpcapStatus.MissingWinPcapCompat
            : NpcapStatus.Missing;
    }

    private static IReadOnlyList<string> CollectMissingFiles(string baseDir, IEnumerable<string> relativePaths, IEnvironmentProbe probe)
    {
        var missing = new List<string>();
        foreach (var file in relativePaths)
        {
            if (!probe.FileExists(Path.Combine(baseDir, file)))
                missing.Add(file);
        }

        return missing;
    }

    private static string ResolveScopeTitle(IReadOnlyList<DependencyIssue> issues)
    {
        var labels = issues
            .Select(issue => issue.Scope switch
            {
                DependencyScope.ProcessMode => I18N.T("env.scopeProcessMode"),
                DependencyScope.TunMode => I18N.T("env.scopeTunMode"),
                DependencyScope.ShareMode => I18N.T("env.scopeShareMode"),
                _ => null
            })
            .Where(label => label != null)
            .Distinct()
            .ToArray();

        return labels.Length > 0 ? string.Join(" + ", labels) : I18N.T("env.scopeCore");
    }

    private static string NormalizeBaseDir(string? baseDir) =>
        string.IsNullOrWhiteSpace(baseDir) ? Global.NetchDir : Path.TrimEndingDirectorySeparator(baseDir);
}
