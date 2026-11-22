using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using Netch.Models;
using Netch.Utils;
using Netch.Localization;

namespace Netch.Services;

public class Updater
{
    private string UpdateFile { get; }

    private string InstallDirectory { get; }

    private readonly string _tempDirectory;
    // 与 build.ps1 用户区清单对齐：bin\rule-set 除内置快照外还有用户下载的规则集缓存
    // （ruleset.custom.*），zip 覆盖更新时同名内置快照仍会被 MoveFilesOver 覆盖，仅缓存保命
    private static readonly string[] KeepDirectories = { "data", "mode\\Custom", "logging", "bin\\rule-set" };
    private static readonly string[] KeepFiles = { Constants.DisableModeDirectoryFileName };

    // 文件被第三方（杀毒软件扫描窗口/索引器/云同步等）临时独占属秒级暂态，限次退避重试；
    // 耗尽后抛带文件名的明确错误——File.Move 的裸 sharing violation 文本不含文件名，无法诊断
    private const int BusyRetryCount = 3;
    private const int BusyRetryDelayMs = 2000;

    internal Updater(string updateFile, string installDirectory)
    {
        UpdateFile = updateFile;
        InstallDirectory = installDirectory;
        _tempDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

        Directory.CreateDirectory(_tempDirectory);
    }

    #region Apply Update

    internal void ApplyUpdate()
    {
        var extractPath = Path.Combine(_tempDirectory, "extract");

        int exitCode;
        if ((exitCode = Extract(extractPath)) != 0)
            throw new MessageException(I18N.TF("update.7zaExited", exitCode));

        // update archive file must have a top-level directory "Netch"
        var updateDirectory = Path.Combine(extractPath, "Netch");
        if (!Directory.Exists(updateDirectory))
            throw new MessageException(I18N.T("update.updateFileTopLevelDirectory"));

        // {_tempDirectory}/extract/Netch/Netch.exe
        var updateMainProgramFilePath = Path.Combine(updateDirectory, "Netch.exe");
        if (!File.Exists(updateMainProgramFilePath))
            throw new MessageException(I18N.T("update.updateFileMainProgramNot"));

        MarkFilesOld();

        // move {tempDirectory}\extract\Netch to install folder
        MoveFilesOver(updateDirectory, InstallDirectory);
    }

    private void MarkFilesOld()
    {
        var keepDirFullPath = KeepDirectories.Select(d => Path.Combine(InstallDirectory, d)).ToImmutableList();
        var currentImage = NormalizedCurrentImagePath();

        // 上次更新中断留下的 .old 残留先清掉，否则重试时 File.Move 会撞「目标已存在」；
        // 正在运行中的旧映像（更新失败后程序继续服务的场景）无法删除，豁免留给启动清扫
        foreach (var old in Directory.GetFiles(InstallDirectory, "*.old", SearchOption.AllDirectories))
        {
            if (old == currentImage)
                continue;

            RetryIo(() => File.Delete(old), old);
        }

        foreach (var file in Directory.GetFiles(InstallDirectory, "*", SearchOption.AllDirectories))
        {
            if (keepDirFullPath.Any(p => file.StartsWith(p)))
                continue;

            if (KeepFiles.Contains(Path.GetFileName(file)))
                continue;

            // 同名 .old 正被当前映像运行（自动重启失败后重试更新的场景）：新文件已就位，无需再标
            if (currentImage != null && string.Equals(Path.GetFullPath(file + ".old"), currentImage, StringComparison.OrdinalIgnoreCase))
                continue;

            RetryIo(() => File.Move(file, file + ".old", true), file);
        }
    }

    private int Extract(string destDirName)
    {
        // release 7za.exe to {tempDirectory}\7za.exe
        var temp7za = Path.Combine(_tempDirectory, "7za.exe");

        if (!File.Exists(temp7za))
            // 7za 改文件分发（Properties/Resources.resx 嵌入已随 WinForms 资源体系退役）
            File.Copy(Path.Combine(Global.NetchDir, "Resources", "7za.exe"), temp7za, true);

        var argument = new StringBuilder($" x \"{UpdateFile}\" -o\"{destDirName}\" -y");
        var process = Process.Start(new ProcessStartInfo(temp7za, argument.ToString())
        {
            UseShellExecute = false
        })!;

        process.WaitForExit();
        return process.ExitCode;
    }

    private static void MoveFilesOver(string source, string target)
    {
        var currentImage = NormalizedCurrentImagePath();

        foreach (string directory in Directory.GetDirectories(source))
        {
            string dirName = Path.GetFileName(directory);

            if (!Directory.Exists(Path.Combine(target, dirName)))
                Directory.CreateDirectory(Path.Combine(target, dirName));

            MoveFilesOver(directory, Path.Combine(target, dirName));
        }

        foreach (string file in Directory.GetFiles(source))
        {
            var destFile = Path.Combine(target, Path.GetFileName(file));

            // 当前运行的旧映像不可删除覆盖（自动重启失败后重试更新的场景），新文件下次启动自然生效
            if (currentImage != null && string.Equals(Path.GetFullPath(destFile), currentImage, StringComparison.OrdinalIgnoreCase))
                continue;

            RetryIo(() => File.Delete(destFile), destFile);
            RetryIo(() => File.Move(file, destFile), destFile);
        }
    }

    private static string? NormalizedCurrentImagePath()
    {
        try
        {
            return Environment.ProcessPath == null ? null : Path.GetFullPath(Environment.ProcessPath);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsSharingViolation(Exception e)
        // ERROR_SHARING_VIOLATION (32) / ERROR_LOCK_VIOLATION (33)
        => e.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021);

    private static void RetryIo(Action action, string file)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (attempt < BusyRetryCount && IsSharingViolation(e))
            {
                Log.Warning(e, "file busy, retry {Attempt}/{Max}: {File}", attempt, BusyRetryCount - 1, file);
                Thread.Sleep(BusyRetryDelayMs);
            }
            catch (Exception e)
            {
                Log.Error(e, "update file operation failed: {File}", file);
                throw new MessageException(I18N.TF("update.fileBusyFailed", file), e);
            }
        }
    }

    #endregion

    #region Clean files marked as old when start

    public static void CleanOld(string targetPath)
    {
        foreach (var f in Directory.GetFiles(targetPath, "*.old", SearchOption.AllDirectories))
            try
            {
                File.Delete(f);
            }
            catch (Exception)
            {
                // ignored
            }
    }

    #endregion
}