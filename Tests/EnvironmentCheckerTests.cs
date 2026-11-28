using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Netch.Models;
using Netch.Models.Modes;
using Netch.Models.Modes.ProcessMode;
using Netch.Models.Modes.ShareMode;
using Netch.Models.Modes.TunMode;
using Netch.Localization;
using Netch.Servers;
using Netch.Services;

namespace Tests;

/// <summary>依赖自检（阶段 2，对标上游 EnvironmentCheckerTests 7 用例）：假探针注入，覆盖边界与作用域</summary>
[TestClass]
public class EnvironmentCheckerTests
{
    private sealed class FakeProbe : IEnvironmentProbe
    {
        public bool Win1809 = true;
        public bool Arm64 = false;
        public bool Elevated = true;
        public HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> LoadableLibraries = new(StringComparer.OrdinalIgnoreCase);
        public bool? BfeRunning = true;
        public string SystemDirectoryOverride = "C:\\Windows\\System32";

        public bool IsWindowsVersionAtLeast(int major, int minor, int build) => Win1809;

        public bool IsArm64Emulated() => Arm64;

        public bool FileExists(string path) => Files.Contains(path);

        public bool CanLoadNativeLibrary(string libraryName) => LoadableLibraries.Contains(libraryName);

        public bool? IsServiceRunning(string serviceName) => serviceName == "BFE" ? BfeRunning : null;

        public string SystemDirectory => SystemDirectoryOverride;

        public bool IsElevated() => Elevated;
    }

    private static string BaseDir()
    {
        return "C:\\fake-netch";
    }

    private static FakeProbe FullProbe()
    {
        var probe = new FakeProbe();
        foreach (var f in new[]
                 {
                     "bin\\sing-box.exe", "bin\\xray.exe", "bin\\mihomo.exe",
                     "bin\\nfdriver.sys", "bin\\nfapi.dll", "bin\\Redirector.bin",
                     "bin\\wintun.dll", "bin\\pcap2socks.exe"
                 })
            probe.Files.Add(Path.Combine(BaseDir(), f));

        probe.LoadableLibraries.Add("vcruntime140.dll");
        probe.LoadableLibraries.Add("packet.dll");
        return probe;
    }

    [TestMethod]
    public void Inspect_ChecksWindows1809BoundaryAndArm64()
    {
        var probe = FullProbe();
        probe.Win1809 = false;
        probe.Arm64 = true;

        var report = EnvironmentChecker.Inspect(BaseDir(), probe);
        Assert.IsFalse(report.IsOsSupported);
        Assert.IsTrue(report.IsArm64Emulated);
        Assert.AreEqual(NpcapStatus.Ready, report.Npcap);
        Assert.IsTrue(report.HasVcRedistX64);
        Assert.AreEqual(0, report.AllMissingBinFiles.Count);
    }

    [TestMethod]
    public void Inspect_DetectsMissingBinFiles()
    {
        var probe = FullProbe();
        probe.Files.Remove(Path.Combine(BaseDir(), "bin\\xray.exe"));
        probe.Files.Remove(Path.Combine(BaseDir(), "bin\\Redirector.bin"));

        var report = EnvironmentChecker.Inspect(BaseDir(), probe);
        CollectionAssert.AreEquivalent(
            new[] { "bin\\xray.exe" }, report.MissingCoreFiles.ToArray());
        CollectionAssert.AreEquivalent(
            new[] { "bin\\nfdriver.sys", "bin\\nfapi.dll", "bin\\Redirector.bin" }.Where(f => f.EndsWith("Redirector.bin")).ToArray(),
            report.MissingProcessFiles.ToArray());
        Assert.IsTrue(report.AllMissingBinFiles.Contains("bin\\xray.exe"));
        Assert.IsTrue(report.AllMissingBinFiles.Contains("bin\\Redirector.bin"));
    }

    [TestMethod]
    public void Inspect_DistinguishesNpcapStates()
    {
        var probe = FullProbe();
        probe.LoadableLibraries.Remove("packet.dll");

        // System32\Npcap\Packet.dll 存在 = 装了但没开 WinPcap 兼容
        var missing = EnvironmentChecker.Inspect(BaseDir(), probe);
        Assert.AreEqual(NpcapStatus.Missing, missing.Npcap);

        probe.Files.Add(Path.Combine(probe.SystemDirectoryOverride, "Npcap", "Packet.dll"));
        var missingCompat = EnvironmentChecker.Inspect(BaseDir(), probe);
        Assert.AreEqual(NpcapStatus.MissingWinPcapCompat, missingCompat.Npcap);
    }

    [TestMethod]
    public void GetIssuesForMode_VcRedistOnlyForShareMode()
    {
        var probe = FullProbe();
        probe.LoadableLibraries.Remove("vcruntime140.dll");

        // 进程模式不查 VC++
        var processIssues = EnvironmentChecker.GetIssuesForMode(new Redirector(), BaseDir(), probe);
        Assert.IsFalse(processIssues.Any(i => i.Code == "vcredist_x64_missing"));

        // TUN 模式不查 VC++
        var tunIssues = EnvironmentChecker.GetIssuesForMode(new TunMode(), BaseDir(), probe);
        Assert.IsFalse(tunIssues.Any(i => i.Code == "vcredist_x64_missing"));

        // 共享模式查 VC++
        var shareIssues = EnvironmentChecker.GetIssuesForMode(new ShareMode(), BaseDir(), probe);
        Assert.IsTrue(shareIssues.Any(i => i.Code == "vcredist_x64_missing"));
    }

    [TestMethod]
    public void GetIssuesForMode_BfeOnlyForProcessMode()
    {
        var probe = FullProbe();
        probe.BfeRunning = false;

        var processIssues = EnvironmentChecker.GetIssuesForMode(new Redirector(), BaseDir(), probe);
        Assert.IsTrue(processIssues.Any(i => i.Code == "bfe_service_stopped"));

        var tunIssues = EnvironmentChecker.GetIssuesForMode(new TunMode(), BaseDir(), probe);
        Assert.IsFalse(tunIssues.Any(i => i.Code == "bfe_service_stopped"));
    }

    [TestMethod]
    public void GetIssuesForMode_ElevationOnlyForProcessMode()
    {
        var probe = FullProbe();
        probe.Elevated = false;

        var processIssues = EnvironmentChecker.GetIssuesForMode(new Redirector(), BaseDir(), probe);
        Assert.IsTrue(processIssues.Any(i => i.Code == "elevation_required"));

        var tunIssues = EnvironmentChecker.GetIssuesForMode(new TunMode(), BaseDir(), probe);
        Assert.IsFalse(tunIssues.Any(i => i.Code == "elevation_required"));
    }

    [TestMethod]
    public void GetIssuesForMode_Arm64OnlyForProcessMode()
    {
        // TUN 由 sing-box 承担（无 x64 内核驱动依赖，方案阶段 2 对照表），ARM64 只拦进程模式
        var probe = FullProbe();
        probe.Arm64 = true;

        Assert.IsTrue(EnvironmentChecker.GetIssuesForMode(new Redirector(), BaseDir(), probe).Any(i => i.Code == "arm64_driver_unsupported"));
        Assert.IsFalse(EnvironmentChecker.GetIssuesForMode(new TunMode(), BaseDir(), probe).Any(i => i.Code == "arm64_driver_unsupported"));
        Assert.IsFalse(EnvironmentChecker.GetIssuesForMode(new ShareMode(), BaseDir(), probe).Any(i => i.Code == "arm64_driver_unsupported"));
    }

    [TestMethod]
    public void GetIssuesForCore_OnlyChecksSelectedKernel()
    {
        var probe = FullProbe();
        probe.Files.Remove(Path.Combine(BaseDir(), "bin\\xray.exe"));
        probe.Files.Remove(Path.Combine(BaseDir(), "bin\\mihomo.exe"));

        // 只用 SS（sing-box 内核）：xray.exe 缺失不该拦
        var singboxIssues = EnvironmentChecker.GetIssuesForCore(new CoreDecision(CoreKind.Singbox), BaseDir(), probe);
        Assert.AreEqual(0, singboxIssues.Count);

        // 决策 Xray：只报 xray.exe
        var xrayIssues = EnvironmentChecker.GetIssuesForCore(new CoreDecision(CoreKind.Xray), BaseDir(), probe);
        Assert.AreEqual(1, xrayIssues.Count);
        StringAssert.Contains(xrayIssues[0].Message, "bin\\xray.exe");
        Assert.AreEqual(DependencyActionKind.OpenDirectory, xrayIssues[0].Action);
    }

    [TestMethod]
    public void EnsureReady_ThrowsDependencyExceptionAggregatingScopes()
    {
        var probe = FullProbe();
        probe.Files.Remove(Path.Combine(BaseDir(), "bin\\xray.exe"));
        probe.BfeRunning = false;

        // xhttp 节点（Xray 内核）+ 进程模式：内核文件缺失 + BFE 停止 两个范围聚合
        var decision = new CoreDecision(CoreKind.Xray);
        var ex = Assert.ThrowsExactly<DependencyException>(
            () => EnvironmentChecker.EnsureReady(decision, new Redirector(), BaseDir(), probe));
        Assert.IsTrue(ex.Issues.Any(i => i.Scope == DependencyScope.CoreFiles));
        Assert.IsTrue(ex.Issues.Any(i => i.Scope == DependencyScope.ProcessMode));
        StringAssert.Contains(ex.ScopeTitle, I18N.T("env.scopeProcessMode"));
    }

    [TestMethod]
    public void EnsureReady_PassesWhenEverythingPresent()
    {
        var probe = FullProbe();
        var modeIssues = EnvironmentChecker.GetIssuesForMode(new Redirector(), BaseDir(), probe);
        foreach (var issue in modeIssues)
            Console.WriteLine($"UNEXPECTED ISSUE: {issue.Code} / {issue.Title}");
        Assert.AreEqual(0, modeIssues.Count, "进程模式意外问题: " + string.Join(",", modeIssues.Select(i => i.Code)));
        EnvironmentChecker.EnsureReady(new CoreDecision(CoreKind.Singbox), new Redirector(), BaseDir(), probe);
        var tunIssues = EnvironmentChecker.GetIssuesForMode(new TunMode(), BaseDir(), probe);
        Assert.AreEqual(0, tunIssues.Count, "TUN 意外问题: " + string.Join(",", tunIssues.Select(i => i.Code)));
        EnvironmentChecker.EnsureReady(null, new TunMode(), BaseDir(), probe); // 直出场景：decision null
    }

    [TestMethod]
    public void FormatDiagnostics_ListsAllSections()
    {
        var probe = FullProbe();
        var report = EnvironmentChecker.Inspect(BaseDir(), probe);
        var text = EnvironmentChecker.FormatDiagnostics(report);

        StringAssert.Contains(text, I18N.T("env.diagCoreFiles"));
        StringAssert.Contains(text, I18N.T("env.diagProcessFiles"));
        StringAssert.Contains(text, I18N.T("env.diagTunFiles"));
        StringAssert.Contains(text, I18N.T("env.diagShareFiles"));
        StringAssert.Contains(text, I18N.T("env.diagBfe"));
        StringAssert.Contains(text, I18N.T("env.diagNpcap"));
        StringAssert.Contains(text, I18N.T("env.diagVcRedist"));
        StringAssert.Contains(text, I18N.T("env.complete"));
    }
}
