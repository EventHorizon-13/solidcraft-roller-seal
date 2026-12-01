using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media.Imaging;

namespace SolidCraftCsvTool;

internal sealed class AboutWindow : Window
{
    internal AboutWindow()
    {
        Title = "关于";
        Width = Math.Min(520, SystemParameters.WorkArea.Width);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        DesktopChrome.Apply(this);

        var body = new StackPanel { Margin = new(20, 18, 20, 18) };
        var brand = new DockPanel();
        var icon = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/AppIcon.png")),
            Width = 48, Height = 48, Margin = new(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(icon, Dock.Left);
        brand.Children.Add(icon);
        var header = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(DesktopChrome.Heading(AppBuildInfo.ProductName, 21));
        header.Children.Add(DesktopChrome.Secondary("版本 " + AppBuildInfo.Version));
        brand.Children.Add(header);
        body.Children.Add(brand);

        var details = new Grid();
        details.ColumnDefinitions.Add(new() { Width = new GridLength(88) });
        details.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var info = DesktopChrome.Surface(details);
        info.Margin = new(0, 14, 0, 0);
        info.Padding = new(12, 6, 12, 6);
        body.Children.Add(info);
        void AddDetail(string label, TextBlock value)
        {
            int row = details.RowDefinitions.Count;
            details.RowDefinitions.Add(new() { Height = GridLength.Auto, MinHeight = 26 });
            var caption = DesktopChrome.Secondary(label);
            caption.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(caption, row);
            details.Children.Add(caption);
            Grid.SetRow(value, row);
            Grid.SetColumn(value, 1);
            details.Children.Add(value);
        }
        AddDetail("作者", Link("EventHorizon-13", "https://github.com/EventHorizon-13"));
        AddDetail("构建时间", new TextBlock { Text = AppBuildInfo.BuildDate, VerticalAlignment = VerticalAlignment.Center });
        AddDetail("项目", Link("GitHub 项目主页", "https://github.com/EventHorizon-13/solidcraft-roller-seal"));
        var notices = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var noticeLink = new Hyperlink(new Run("组件与许可"));
        noticeLink.Click += (_, _) => ShowNotices();
        notices.Inlines.Add(noticeLink);
        AddDetail("许可", notices);

        var actions = new Grid();
        actions.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Content = DesktopChrome.Dialog(body, actions);

        var check = DesktopChrome.Button("检查更新");
        var status=new TextBlock{Margin=new Thickness(12,0,12,0),VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        var close = DesktopChrome.Button("关闭");
        close.IsCancel = true;
        close.Click+=(_,_)=>Close();
        check.Click+=async(_,_)=>await CheckUpdateAsync(check,status);
        Grid.SetColumn(status,1);Grid.SetColumn(close,2);
        actions.Children.Add(check);actions.Children.Add(status);actions.Children.Add(close);
    }
    static TextBlock Link(string text,string url)
    {
        var block=new TextBlock{VerticalAlignment=VerticalAlignment.Center};var link=new Hyperlink(new Run(text));link.Click+=(_,_)=>OpenLink(url);block.Inlines.Add(link);return block;
    }
    static void OpenLink(string url)
    {
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception ex){MessageBox.Show(ex.Message,"无法打开浏览器");}
    }
    async Task CheckUpdateAsync(Button button,TextBlock status)
    {
        button.IsEnabled=false;button.Content="正在检查…";
        try
        {
            var release=await UpdateService.GetLatestAsync();
            if(!UpdateService.IsNewer(release)){status.Text=$"已是最新版本 v{release.Version}";status.ToolTip=$"当前 v{AppBuildInfo.Version} · 已核对 GitHub 正式发布 v{release.Version}";return;}
            if(!release.Target.CanInstallInPlace){OpenLink(release.PageUrl);return;}
            var prompt=new UpdatePromptWindow(release.Version.ToString(),AppBuildInfo.Version){Owner=this};
            if(prompt.ShowDialog()!=true)return;
            string install=Path.GetDirectoryName(Environment.ProcessPath??"")??AppContext.BaseDirectory;
            string probe=Path.Combine(install,".update-permission-"+Guid.NewGuid().ToString("N"));
            try{using(File.Create(probe)){}File.Delete(probe);}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){OpenLink(release.PageUrl);return;}
            button.Content="正在下载…";
            string stage=await UpdateService.DownloadAndStageAsync(release,new Progress<int>(value=>status.Text=$"正在下载 {value}%"));
            try{UpdateService.StartInstaller(stage);Application.Current.Shutdown();}
            catch{try{Directory.Delete(Path.GetDirectoryName(stage)!,true);}catch{}throw;}
        }
        catch(Exception ex)
        {
            status.Text = "更新失败";
            DesktopChrome.Notice(this, "更新失败", ex.Message, warning: true,
                secondaryLabel: "打开发布页", secondaryAction: () => OpenLink(UpdateService.ReleasesUrl));
        }
        finally{if(IsLoaded){button.IsEnabled=true;button.Content="检查更新";}}
    }
    void ShowNotices()
    {
        string file=Path.Combine(AppContext.BaseDirectory,"THIRD_PARTY_NOTICES.md");
        string text=File.Exists(file)?File.ReadAllText(file):"SolidCraft CLI、netDxf、MLightCAD、Node.js、.NET。许可见软件包。";
        var dialog = new Window
        {
            Owner = this, Title = "组件与许可", Width = Math.Min(700, SystemParameters.WorkArea.Width),
            Height = Math.Min(500, SystemParameters.WorkArea.Height), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        DesktopChrome.Apply(dialog);
        var viewer = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(20, 0, 20, 12), Padding = new(10)
        };
        System.Windows.Automation.AutomationProperties.SetName(viewer, "组件许可内容");
        var close = DesktopChrome.Button("关闭");
        close.IsCancel = true;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Click += (_, _) => dialog.Close();
        dialog.Content = DesktopChrome.Dialog(viewer, close, DesktopChrome.Header("组件与许可"));
        dialog.ShowDialog();
    }
}
