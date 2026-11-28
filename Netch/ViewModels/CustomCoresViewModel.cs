using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Netch.Models;
using Microsoft.VisualStudio.Threading;
using Netch.Utils;
using Netch.UI.Hub;

namespace Netch.ViewModels;

/// <summary>
///     设置页「自定义内核」分区（阶段 9.5）：列表 + 新增/编辑/删除；
///     编辑对话框按 Mode 显隐字段，协议下拉只列该模式可用协议（上游 SupportsMode 语义）
/// </summary>
public partial class CustomCoresViewModel : ObservableObject
{
    public ObservableCollection<CustomCore> Cores { get; } = new(Global.Settings.CustomCores);

    [RelayCommand]
    private void AddCore()
    {
        var core = new CustomCore();
        if (CustomCoreDialog.Edit(core))
        {
            CustomCoreHelper.Save(core);
            Cores.Add(core);
            Persist();
        }
    }

    [RelayCommand]
    private void EditCore(CustomCore? core)
    {
        if (core == null)
            return;

        var edited = new CustomCore
        {
            Id = core.Id,
            Name = core.Name,
            Protocol = core.Protocol,
            ExecutablePath = core.ExecutablePath,
            Mode = core.Mode,
            ArgumentsTemplate = core.ArgumentsTemplate,
            ConfigTemplate = core.ConfigTemplate,
            ConfigFileExtension = core.ConfigFileExtension,
            IsProtocolDefault = core.IsProtocolDefault
        };

        if (CustomCoreDialog.Edit(edited))
        {
            CustomCoreHelper.Save(edited);
            var index = Cores.IndexOf(core);
            Cores[index] = edited;
            Persist();
        }
    }

    [RelayCommand]
    private void DeleteCore(CustomCore? core)
    {
        if (core == null)
            return;

        CustomCoreHelper.Delete(core.Id);
        Cores.Remove(core);
        Persist();
    }

    private static void Persist()
    {
        Configuration.SaveAsync().Forget();
    }
}

/// <summary>编辑对话框（代码构建，字段按 Mode 显隐）</summary>
public static class CustomCoreDialog
{
    public static bool Edit(CustomCore core)
    {
        var ok = false;
        Global.UIHub.Invoke(() =>
        {
            var owner = System.Windows.Application.Current?.MainWindow;
            if (owner == null || !owner.IsLoaded)
                return;

            var window = new Views.CustomCoreDialogWindow(core);
            window.Owner = owner;
            ok = window.ShowDialog() == true;
        });
        return ok;
    }
}
