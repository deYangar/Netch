using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Netch.Services;
using Netch.Localization;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;

namespace Netch.Views;

/// <summary>
///     依赖预检问题弹窗（阶段 2）：一个窗口列全部问题，每条带动作按钮（打开目录/服务/页面/无动作）。
///     纯代码构建（问题条目数动态，XAML 不划算）；视觉规格对齐 ContentDialogWindow（无边框模态 owned window）
/// </summary>
public sealed class DependencyDialogWindow : Window
{
    public DependencyDialogWindow(Window? owner, string scopeTitle, IReadOnlyList<DependencyIssue> issues)
    {
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.Height;
        Width = 480;
        MaxHeight = 560;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        if (owner != null)
            Owner = owner;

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

        // 标题
        var title = new TextBlock
        {
            Text = I18N.TF("env.issueTitle0", scopeTitle),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextPrimary");
        stack.Children.Add(title);

        // 问题条目
        foreach (var issue in issues)
        {
            var item = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };

            var itemTitle = new TextBlock
            {
                Text = issue.Title,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            itemTitle.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextPrimary");
            item.Children.Add(itemTitle);

            var itemMessage = new TextBlock
            {
                Text = issue.Message,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 4)
            };
            itemMessage.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextSecondary");
            item.Children.Add(itemMessage);

            if (issue.Action != DependencyActionKind.None && issue.ActionKey != null && issue.ActionTarget != null)
            {
                var button = new Button
                {
                    Content = issue.ActionKey,
                    Style = (Style)FindResource("Btn.Secondary"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(12, 4, 12, 4)
                };
                var target = issue.ActionTarget;
                var kind = issue.Action;
                button.Click += (_, _) => RunAction(kind, target);
                item.Children.Add(button);
            }

            stack.Children.Add(item);
        }

        // 底部按钮行
        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 6, 0, 0)
        };
        var ok = new Button
        {
            Content = I18N.T("common.ok"),
            Style = (Style)FindResource("Btn.Primary"),
            MinWidth = 88,
            Padding = new Thickness(12, 4, 12, 4)
        };
        ok.Click += (_, _) => Close();
        buttonRow.Children.Add(ok);
        stack.Children.Add(buttonRow);

        rootBorder.Child = stack;
        Content = rootBorder;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape)
                Close();
        };
    }

    private static void RunAction(DependencyActionKind kind, string target)
    {
        try
        {
            switch (kind)
            {
                case DependencyActionKind.OpenDirectory:
                    Utils.Utils.Open(target);
                    break;
                case DependencyActionKind.OpenServices:
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("services.msc") { UseShellExecute = true });
                    break;
                case DependencyActionKind.OpenUrl:
                    Utils.Utils.Open(target);
                    break;
            }
        }
        catch
        {
            // 动作失败不打断弹窗（目标目录被删/系统限制等），用户仍可阅读问题清单
        }
    }
}
