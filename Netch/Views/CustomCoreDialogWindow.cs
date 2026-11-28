using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Netch.Models;
using Netch.Localization;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;

namespace Netch.Views;

/// <summary>
///     自定义内核编辑对话框（阶段 9.5，纯代码构建）：字段按 Mode 显隐——
///     三种 *Config 模式只显示可执行文件；CliArguments 模式才显示参数模板、配置模板、文件扩展名。
///     校验照搬 CustomCoreHelper.Validate 三条一致性
/// </summary>
public sealed class CustomCoreDialogWindow : Window
{
    private static readonly List<string> AllProtocols = new()
    {
        "SS", "SSR", "VMess", "VLESS", "Trojan", "Hysteria2", "TUIC", "AnyTLS", "SSH",
        "SOCKS", "WireGuard", "AmneziaWG", "ShadowTLS", "HTTP", "Naive", "MASQUE",
        "TrustTunnel", "Mieru", "ShadowQUIC"
    };

    private readonly CustomCore _core;
    private readonly ComboBox _nameBox = new() { IsEditable = true };
    private readonly ComboBox _protocolBox = new();
    private readonly TextBox _executableBox = new();
    private readonly ComboBox _modeBox = new();
    private readonly TextBox _argumentsBox = new() { AcceptsReturn = true, Height = 60 };
    private readonly TextBox _configTemplateBox = new() { AcceptsReturn = true, Height = 80 };
    private readonly TextBox _extensionBox = new() { Text = ".json" };
    private readonly CheckBox _defaultBox = new();
    private readonly TextBlock _errorText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };

    public CustomCoreDialogWindow(CustomCore core)
    {
        _core = core;

        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.Height;
        Width = 560;
        MaxHeight = 640;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;

        var rootBorder = new Border
        {
            Background = (Brush)FindResource("Brush.BgElevated"),
            CornerRadius = new CornerRadius(8),
            BorderBrush = (Brush)FindResource("Brush.Border"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(12),
            Padding = new Thickness(20)
        };
        var stack = new StackPanel();

        var title = new TextBlock
        {
            Text = I18N.T("settings.customCores.title"),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 12)
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextPrimary");
        stack.Children.Add(title);

        AddField(stack, I18N.T("settings.customCores.name"), _nameBox);
        _nameBox.Items.Add(core.Name);
        _nameBox.Text = core.Name;

        AddField(stack, I18N.T("settings.customCores.protocol"), _protocolBox);
        foreach (var protocol in AllProtocols)
            _protocolBox.Items.Add(protocol);
        _protocolBox.SelectedItem = core.Protocol;
        _protocolBox.SelectionChanged += (_, _) => RefreshModeOptions();

        AddField(stack, I18N.T("settings.customCores.executable"), _executableBox);
        _executableBox.Text = core.ExecutablePath;

        AddField(stack, I18N.T("settings.customCores.mode"), _modeBox);
        _modeBox.SelectionChanged += (_, _) => RefreshVisibility();

        AddField(stack, I18N.T("settings.customCores.argumentsTemplate"), _argumentsBox);
        _argumentsBox.Text = core.ArgumentsTemplate;

        AddField(stack, I18N.T("settings.customCores.configTemplate"), _configTemplateBox);
        _configTemplateBox.Text = core.ConfigTemplate;

        AddField(stack, I18N.T("settings.customCores.fileExtension"), _extensionBox);

        _defaultBox.Content = I18N.T("settings.customCores.isDefault");
        _defaultBox.IsChecked = core.IsProtocolDefault;
        stack.Children.Add(_defaultBox);

        _errorText.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
        stack.Children.Add(_errorText);

        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };
        var cancel = new Button { Content = I18N.T("common.cancel"), Style = (Style)FindResource("Btn.Secondary"), MinWidth = 88, Padding = new Thickness(12, 4, 12, 4) };
        cancel.Click += (_, _) => Close();
        var ok = new Button { Content = I18N.T("common.ok"), Style = (Style)FindResource("Btn.Primary"), MinWidth = 88, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0) };
        ok.Click += (_, _) =>
        {
            ApplyToCore();
            var error = Netch.Utils.CustomCoreHelper.Validate(_core);
            if (error != null)
            {
                _errorText.Text = error;
                return;
            }

            _result = true;
            Close();
        };
        buttonRow.Children.Add(cancel);
        buttonRow.Children.Add(ok);
        stack.Children.Add(buttonRow);

        rootBorder.Child = stack;
        Content = rootBorder;

        RefreshModeOptions();
        RefreshVisibility();
    }

    private bool _result;

    /// <summary>ShowDialog 的返回值（确认保存）</summary>
    public new bool ShowDialog()
    {
        base.ShowDialog();
        return _result;
    }

    private void AddField(StackPanel stack, string label, FrameworkElement editor)
    {
        var labelBlock = new TextBlock { Text = label, FontSize = 12, Margin = new Thickness(0, 6, 0, 2) };
        labelBlock.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextSecondary");
        stack.Children.Add(labelBlock);
        stack.Children.Add(editor);
    }

    private void RefreshModeOptions()
    {
        var protocol = _protocolBox.SelectedItem as string ?? _core.Protocol;
        var current = _modeBox.SelectedItem as string;
        _modeBox.Items.Clear();
        foreach (var mode in Netch.Utils.CustomCoreHelper.GetSupportedModes(protocol))
            _modeBox.Items.Add(mode.ToString());
        _modeBox.SelectedItem = current is { } c && _modeBox.Items.Contains(c) ? c : _modeBox.Items.Count > 0 ? _modeBox.Items[0] : null;
    }

    private void RefreshVisibility()
    {
        var isCli = (_modeBox.SelectedItem as string) == nameof(CustomCoreMode.CliArguments);
        _argumentsBox.Visibility = isCli ? Visibility.Visible : Visibility.Collapsed;
        _configTemplateBox.Visibility = isCli ? Visibility.Visible : Visibility.Collapsed;
        _extensionBox.Visibility = isCli ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyToCore()
    {
        _core.Name = _nameBox.Text.Trim();
        _core.Protocol = _protocolBox.SelectedItem as string ?? _core.Protocol;
        _core.ExecutablePath = _executableBox.Text.Trim();
        if (Enum.TryParse<CustomCoreMode>(_modeBox.SelectedItem as string, out var mode))
            _core.Mode = mode;
        _core.ArgumentsTemplate = _argumentsBox.Text;
        _core.ConfigTemplate = _configTemplateBox.Text;
        _core.ConfigFileExtension = _extensionBox.Text.Trim();
        _core.IsProtocolDefault = _defaultBox.IsChecked == true;
    }
}
