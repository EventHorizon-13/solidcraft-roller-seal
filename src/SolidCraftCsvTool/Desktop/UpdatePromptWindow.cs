using System.Windows;
using System.Windows.Controls;

namespace SolidCraftCsvTool;

internal sealed class UpdatePromptWindow : Window
{
    internal UpdatePromptWindow(string version, string currentVersion)
    {
        Title = "发现新版本";
        Width = Math.Min(460, SystemParameters.WorkArea.Width);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        DesktopChrome.Apply(this);

        var body = new StackPanel { Margin = new(20, 18, 20, 18) };
        body.Children.Add(DesktopChrome.Heading($"可更新到 {version}"));
        var description = DesktopChrome.Secondary($"当前版本为 {currentVersion}。下载并更新后程序会自动重新启动。");
        description.Margin = new(0, 6, 0, 0);
        body.Children.Add(description);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var later = DesktopChrome.Button("稍后");
        later.IsCancel = true;
        later.Margin = new(0, 0, 8, 0);
        var install = DesktopChrome.Button("下载并更新", primary: true);
        install.IsDefault = true;
        install.Click += (_, _) => DialogResult = true;
        actions.Children.Add(later);
        actions.Children.Add(install);
        Content = DesktopChrome.Dialog(body, actions);
    }
}
