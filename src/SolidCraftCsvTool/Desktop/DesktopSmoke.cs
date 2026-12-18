using System.Globalization;
using System.Windows.Automation;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SolidCraftCsvTool;

internal static class DesktopSmoke
{
    static async Task Settle(Window window)
    {
        window.UpdateLayout();await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);window.UpdateLayout();
    }
    static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        yield return root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var item in All(VisualTreeHelper.GetChild(root,i)))yield return item;
    }
    static Color Composite(Color top,Color bottom,double opacity=1)
    {
        double alpha=top.A/255d*opacity;return Color.FromRgb((byte)(top.R*alpha+bottom.R*(1-alpha)),(byte)(top.G*alpha+bottom.G*(1-alpha)),(byte)(top.B*alpha+bottom.B*(1-alpha)));
    }
    static Color Background(DependencyObject? element)
    {
        if(element==null)return Colors.White;
        Color parent=Background(VisualTreeHelper.GetParent(element));
        Brush? brush=element switch{Control control=>control.Background,Panel panel=>panel.Background,Border border=>border.Background,_=>null};
        return brush is SolidColorBrush solid?Composite(solid.Color,parent,solid.Opacity):parent;
    }
    static double Luminance(Color color)
    {
        static double Linear(byte value){double n=value/255d;return n<=.04045?n/12.92:Math.Pow((n+.055)/1.055,2.4);}
        return .2126*Linear(color.R)+.7152*Linear(color.G)+.0722*Linear(color.B);
    }
    static void VerifyContrast(Window window)
    {
        int verified=0;
        foreach(var control in All(window).OfType<Control>().Where(c=>c.IsVisible&&c.IsEnabled&&c is Button or TextBox or ComboBox))
        {
            if (control is Button button && (button.Content == null || button.Content is string { Length: 0 })) continue;
            if(control.Foreground is not SolidColorBrush foreground)continue;
            Color background=Background(control),text=Composite(foreground.Color,background,foreground.Opacity);
            double a=Luminance(text),b=Luminance(background),ratio=(Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);
            if(ratio<4)throw new InvalidOperationException($"文字对比度不足：{control.GetType().Name} {control.Name} {(control as Button)?.Content}, foreground={text}, background={background}, ratio={ratio:F2}");
            verified++;
        }
        if(verified==0)throw new InvalidOperationException("未检查到可见文字控件。");
    }
    static void VerifyGridHeaders(MainWindow window,AppearanceMode mode)
    {
        var headers=All(window).OfType<DataGridColumnHeader>().Where(h=>h.IsVisible).ToArray();
        if(headers.Length==0)throw new InvalidOperationException("未找到可见的参数表列头。");
        foreach(var header in headers)
        {
            if(header.Background is not SolidColorBrush || header.Foreground is not SolidColorBrush foreground)
                throw new InvalidOperationException("参数表列头未绑定主题背景或文字颜色。");
            Color background=Background(header),text=Composite(foreground.Color,background,foreground.Opacity);
            double a=Luminance(text),b=Luminance(background),ratio=(Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);
            if(ratio<4.5)throw new InvalidOperationException($"参数表列头对比度不足：{header.Content} ratio={ratio:F2}");
            if(mode==AppearanceMode.Dark&&b>.20)
                throw new InvalidOperationException($"深色模式列头背景仍过亮：{header.Content} background={background}");
            if(mode==AppearanceMode.Light&&b<.50)
                throw new InvalidOperationException($"浅色模式列头背景过暗：{header.Content} background={background}");
        }
    }
    static void VerifyGridRows(MainWindow window)
    {
        var grid = (DataGrid)window.FindName("grid");
        var rows = All(grid).OfType<DataGridRow>().Where(row => row.IsVisible).ToArray();
        if (rows.Length < 2) throw new InvalidOperationException("未找到足够的可见参数行。");
        foreach (var row in rows)
        {
            var cell = All(row).OfType<DataGridCell>().FirstOrDefault(cell => cell.IsVisible && cell.Content is TextBlock);
            if (cell?.Content is not TextBlock text || text.Foreground is not SolidColorBrush foreground)
                throw new InvalidOperationException("参数行缺少可读文字。");
            Color background = Background(text);
            double a = Luminance(Composite(foreground.Color, background, foreground.Opacity));
            double b = Luminance(background);
            if ((Math.Max(a, b) + .05) / (Math.Min(a, b) + .05) < 4.5)
                throw new InvalidOperationException($"第 {row.GetIndex()+1} 行文字与底色对比不足。");
        }
    }

    static void VerifySelectedRow(MainWindow window,AppearanceMode mode)
    {
        var cells=All(window).OfType<DataGridCell>().Where(c=>c.IsVisible&&c.IsSelected).ToArray();
        if(cells.Length==0)throw new InvalidOperationException("未找到选中的参数单元格。");
        foreach(var cell in cells)
        {
            if(cell.Background is not SolidColorBrush || cell.Foreground is not SolidColorBrush foreground)
                throw new InvalidOperationException("选中单元格未应用自定义主题颜色。");
            var background=Background(cell);
            var text=Composite(foreground.Color,background,foreground.Opacity);
            double a=Luminance(text),b=Luminance(background);
            double ratio=(Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);
            if(ratio<4.5)throw new InvalidOperationException($"选中行文字对比度不足：{ratio:F2}");
            if(cell.BorderThickness.Left<1||cell.BorderThickness.Top<1||cell.BorderThickness.Right<1||cell.BorderThickness.Bottom<1)
                throw new InvalidOperationException("选中单元格缺少可见外框。");
            if(mode==AppearanceMode.Dark&&b>.18)
                throw new InvalidOperationException($"深色选中行仍然过亮：{background}");
            if(mode==AppearanceMode.Light&&b<.50)
                throw new InvalidOperationException($"浅色选中行背景过暗：{background}");
        }
        var focused=cells.FirstOrDefault(c=>c.IsKeyboardFocusWithin);
        if(focused==null)throw new InvalidOperationException("选中行没有获得焦点的当前单元格。");
        if(focused.BorderThickness.Left<1||focused.BorderThickness.Top<1||focused.BorderThickness.Right<1||focused.BorderThickness.Bottom<1)
            throw new InvalidOperationException("当前单元格的强调边框未显示。");
        if(focused.BorderBrush is not SolidColorBrush focusBorder||focusBorder.Color.A==0)
            throw new InvalidOperationException("当前单元格的强调边框颜色不可见。");
        if(!window.FillHandleVisible)throw new InvalidOperationException("当前单元格的填充柄未显示。");
    }
    static async Task VerifyCellEditingAppearance(MainWindow window)
    {
        var grid = (DataGrid)window.FindName("grid");
        var before = All(grid).OfType<DataGridCell>().Single(c => c.IsVisible && c.IsSelected && c.IsKeyboardFocusWithin);
        var background = before.Background;
        if (!grid.BeginEdit()) throw new InvalidOperationException("无法进入参数单元格编辑。");
        await Settle(window);
        var editor = All(before).OfType<TextBox>().SingleOrDefault();
        if (editor == null || editor.Background is not SolidColorBrush brush || brush.Color.A != 0 ||
            editor.Template.FindName("PART_ContentHost", editor) is not ScrollViewer host ||
            host.Background is not SolidColorBrush hostBrush || hostBrush.Color.A != 0 ||
            !Equals(before.Background, background))
            throw new InvalidOperationException("编辑参数时出现额外背景或改变了单元格背景。");
        grid.CommitEdit(DataGridEditingUnit.Cell, true);
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        await Settle(window);
    }

    static void VerifySelectedTab(SettingsWindow dialog,int index)
    {
        if(dialog.Tabs.ItemContainerGenerator.ContainerFromIndex(index) is not TabItem tab)
            throw new InvalidOperationException($"未找到设置选项卡 {index}。");
        tab.ApplyTemplate();
        if(tab.Background is not SolidColorBrush background||background.Color.A==0)
            throw new InvalidOperationException($"选中的设置选项卡 {index} 没有高亮背景。");
        var indicator=tab.Template.FindName("SelectionIndicator",tab) as Border;
        if(indicator==null||indicator.Visibility!=Visibility.Visible)
            throw new InvalidOperationException($"选中的设置选项卡 {index} 没有底部强调线。");
        if(indicator.Background is not SolidColorBrush accent||accent.Color.A==0)
            throw new InvalidOperationException($"选项卡 {index} 的强调线颜色不可见。");
        if(tab.Foreground is not SolidColorBrush foreground)
            throw new InvalidOperationException($"选项卡 {index} 未设置文字颜色。");
        Color text=Composite(foreground.Color,background.Color,foreground.Opacity);
        double a=Luminance(text),b=Luminance(background.Color),ratio=(Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);
        if(ratio<4.5)throw new InvalidOperationException($"选项卡文字对比度不足：{ratio:F2}");
    }
    static void VerifyUpdatePrompt(Window dialog)
    {
        if(dialog.Title!="发现新版本"||dialog.ActualHeight>240)
            throw new InvalidOperationException("更新确认窗口标题或尺寸不正确。");
        var buttons=All(dialog).OfType<Button>().ToArray();
        if(!buttons.Any(b=>Equals(b.Content,"下载并更新"))||!buttons.Any(b=>Equals(b.Content,"稍后")))
            throw new InvalidOperationException("更新确认窗口缺少“下载并更新／稍后”操作。");
        var message=All(dialog).OfType<TextBlock>().FirstOrDefault(t=>t.Text.Contains("当前版本")&&t.Text.Contains("自动重新启动"));
        if(message?.Foreground is not SolidColorBrush foreground)
            throw new InvalidOperationException("更新确认窗口缺少可读的版本提示文字。");
        Color background=Background(message),text=Composite(foreground.Color,background,foreground.Opacity);
        double a=Luminance(text),b=Luminance(background),ratio=(Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);
        if(ratio<4.5)throw new InvalidOperationException($"更新提示文字对比度不足：{ratio:F2}");
    }
    static void VerifyAboutLayout(Window dialog)
    {
        if(dialog.ActualHeight>355)throw new InvalidOperationException($"关于窗口高度过大：{dialog.ActualHeight:F0}");
        var controls=All(dialog).OfType<Button>().ToArray();
        if(!controls.Any(b=>Equals(b.Content,"检查更新"))||!controls.Any(b=>Equals(b.Content,"关闭")))
            throw new InvalidOperationException("关于窗口缺少操作按钮。");
    }
    static void Capture(Window window,string path)
    {
        var client = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(client);
        var image = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(client.ActualWidth * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(client.ActualHeight * dpi.DpiScaleY)),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        image.Render(client);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(path);
        encoder.Save(file);
    }
    static async Task VerifyThemeSettings(MainWindow window, string? screenshot)
    {
        var legacy = System.Text.Json.JsonSerializer.Deserialize<DesktopSettings>("""{"themeMode":"Dark","overwrite":true}""");
        if (legacy is not { Appearance: AppearanceMode.Dark, theme: "fluent", overwrite: true })
            throw new InvalidOperationException("旧设置未保留原深浅模式、Fluent 外观和导出选项。");
        var contrast = ThemeResources.Create("ochre", dark: true, highContrast: true);
        if (!Equals(contrast["WorkspacePrimaryBrush"], SystemColors.HighlightBrush) ||
            !Equals(contrast["DesktopTextBrush"], SystemColors.WindowTextBrush) || contrast.Contains("ButtonBackground"))
            throw new InvalidOperationException("对比度主题未保留系统颜色。");

        var open = All(window).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "应用与图纸设置");
        window.SaveSettings(); // --smoke-test uses an isolated settings file beside the executable.
        var original = DesktopSettings.Load();

        void VerifyBrush(Brush? brush, ThemeColor expected, string role)
        {
            if (!SystemParameters.HighContrast &&
                (brush is not SolidColorBrush solid || solid.Color != Color.FromRgb(expected.R, expected.G, expected.B)))
                throw new InvalidOperationException($"{role} 未应用所选界面主题：{brush}。");
        }
        void VerifyMain(ThemePalette palette)
        {
            VerifyBrush(window.Background, palette.Window, "主窗口");
            VerifyBrush(((DataGrid)window.FindName("grid")).Background, palette.Surface, "参数表");
            VerifyBrush(((Button)window.FindName("preview")).Background, palette.Accent, "生成预览");
            VerifyBrush((Brush)window.FindResource("GridSelectionBackgroundBrush"), palette.Selection, "选中项");
            VerifyBrush((Brush)window.FindResource("DesktopGridCheckFillBrush"), palette.CheckFill, "复选框");
        }

        async Task Edit(AppearanceMode mode, string theme, bool save)
        {
            var previous = DesktopSettings.Load();
            // Drive the actual modal dialog inside ShowDialog's dispatcher loop.
            var interaction = window.Dispatcher.InvokeAsync(() =>
            {
                var dialog = window.OwnedWindows.OfType<SettingsWindow>().Single();
                try
                {
                    dialog.UpdateLayout();
                    ComboBox Field(string name) => All(dialog).OfType<ComboBox>()
                        .SingleOrDefault(c => c.IsVisible && AutomationProperties.GetName(c) == name)
                        ?? throw new InvalidOperationException($"常规设置未显示“{name}”。");
                    // Native Fluent replaces the tab's presenter when its light/dark dictionary changes.
                    // Hold the real ComboBox instances across that layout update rather than querying a detached visual tree.
                    var modeField = Field("深浅模式");
                    var themeField = Field("界面主题");
                    if (dialog.Appearance != previous.Appearance || dialog.Theme != previous.theme || themeField.Items.Count != 10)
                        throw new InvalidOperationException("重新打开设置时主题选项不正确。");
                    modeField.SelectedValue = mode;
                    dialog.UpdateLayout();
                    themeField.SelectedValue = theme;
                    window.UpdateLayout();
                    dialog.UpdateLayout();
                    if (!ReferenceEquals(Field("深浅模式"), modeField) || !ReferenceEquals(Field("界面主题"), themeField) ||
                        dialog.Appearance != mode || dialog.Theme != theme)
                        throw new InvalidOperationException("切换外观后，常规设置未正确保留深浅和主题选项。");
                    var commit = All(dialog).OfType<Button>().Single(b => Equals(b.Content, "保存"));
                    if (mode != AppearanceMode.Automatic)
                    {
                        var palette = new ThemePalette(theme, mode == AppearanceMode.Dark);
                        VerifyMain(palette);
                        VerifyBrush(dialog.Background, palette.Window, "设置窗口");
                        VerifyBrush(commit.Background, palette.Accent, "保存按钮");
                        VerifyContrast(dialog);
                        if (screenshot != null) Capture(dialog, Path.ChangeExtension(screenshot, $"settings-{theme}.png"));
                    }
                    if (save) commit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    // Closing without Save takes the same rollback path as Cancel/Esc.
                }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await interaction;
            await Settle(window);
            var persisted = DesktopSettings.Load();
            if (persisted.Appearance != (save ? mode : previous.Appearance) || persisted.theme != (save ? theme : previous.theme)
                || persisted.combined != original.combined || persisted.overwrite != original.overwrite)
                throw new InvalidOperationException("主题保存或取消影响了原有设置。");
            if (!string.IsNullOrEmpty(((TextBlock)window.FindName("PreviewState")).Text))
                throw new InvalidOperationException("仅切换界面主题导致图纸预览过期。");
        }

        await Edit(AppearanceMode.Dark, "prussian", save: true);
        await Edit(AppearanceMode.Light, "cinnabar", save: false);
        VerifyMain(new ThemePalette("prussian", dark: true));
        if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, "prussian.png"));
        await Edit(original.Appearance, original.theme, save: true);
    }

    static async Task VerifyFooterSettings(MainWindow window)
    {
        var initial = DesktopSettings.Load().drawing.EffectiveSheetFooter;
        var open = (Button)window.FindName("titleSettings");
        async Task Edit(SheetFooterOptions expected, bool reset, bool save)
        {
            var interaction = window.Dispatcher.InvokeAsync(() =>
            {
                var dialog = window.OwnedWindows.OfType<SettingsWindow>().Single();
                try
                {
                    dialog.Tabs.SelectedIndex = 3;
                    dialog.UpdateLayout();
                    TextBox Field(string name) => All(dialog).OfType<TextBox>()
                        .Single(t => AutomationProperties.GetName(t) == "页脚" + name && t.IsVisible);
                    Button Action(string text) => All(dialog).OfType<Button>().Single(v => Equals(v.Content, text));
                    var x = Field("X / mm");
                    var y = Field("Y / mm");
                    var height = Field("字高 / mm");
                    var width = Field("最大宽度 / mm");
                    if (x.Text != expected.X.ToString(CultureInfo.InvariantCulture) ||
                        y.Text != expected.Y.ToString(CultureInfo.InvariantCulture) ||
                        height.Text != expected.TextHeight.ToString(CultureInfo.InvariantCulture) ||
                        width.Text != expected.MaxWidth.ToString(CultureInfo.InvariantCulture))
                        throw new InvalidOperationException("重新打开标题栏属性后，页脚位置未保留。");
                    if (reset) Action("恢复页脚默认值").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else { x.Text = "22"; y.Text = "32"; height.Text = "3"; width.Text = "60"; }
                    if (save) Action("保存").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await interaction;
        }
        var moved = initial with { X = 22, Y = 32, TextHeight = 3, MaxWidth = 60 };
        await Edit(initial, reset: false, save: true);
        if (DesktopSettings.Load().drawing.EffectiveSheetFooter != moved)
            throw new InvalidOperationException("标题栏属性没有保存自定义页脚位置。");
        await Edit(moved, reset: true, save: false);
        if (DesktopSettings.Load().drawing.EffectiveSheetFooter != moved)
            throw new InvalidOperationException("取消设置时不应覆盖已保存的页脚位置。");
        await Edit(moved, reset: true, save: true);
        if (DesktopSettings.Load().drawing.EffectiveSheetFooter != new SheetFooterOptions())
            throw new InvalidOperationException("未能恢复默认页脚设置。");
    }

    static async Task VerifyCutGuide(MachiningWindow editor, DataGrid grid, string? screenshot)
    {
        Button Action(string title) => All(editor).OfType<Button>().Single(b => b.IsVisible && Equals(b.Content, title));
        FrameworkElement Sketch() => All(editor).OfType<FrameworkElement>()
            .Single(e => e.IsVisible && AutomationProperties.GetName(e) == "加工预览");
        var cut = (MachiningWindow.CutRow)grid.Items[0];
        cut.A = "30";
        cut.B = "18";
        async Task SelectKind(string kind, int blanks)
        {
            var picker = All(grid).OfType<ComboBox>().Single(c => c.IsVisible && c.Items.Contains(kind));
            picker.SetCurrentValue(Selector.SelectedItemProperty, kind);
            picker.GetBindingExpression(Selector.SelectedItemProperty)?.UpdateSource();
            await Settle(editor);
            if (cut.Kind != kind || cut.A != "30" || cut.B != "18" || cut.C != "" || cut.D != "" ||
                !Action("填入建议值").IsEnabled || !AutomationProperties.GetHelpText(Sketch()).Contains("未写入") ||
                All(grid).OfType<TextBlock>().Count(t => t.IsVisible && t.Text == "待填") != blanks)
                throw new InvalidOperationException($"{kind} 未显示待填尺寸，或建议值被自动写入。");
            try { cut.Read(); throw new InvalidOperationException("未填写的示意值被当成了实际加工数据。"); }
            catch (InvalidDataException) { }
        }

        static IEnumerable<Drawing> Flatten(Drawing drawing)
        {
            yield return drawing;
            if (drawing is DrawingGroup group)
                foreach (var child in group.Children)
                    foreach (var item in Flatten(child)) yield return item;
        }
        async Task VerifyOversize(string c, string d, string error, int labels)
        {
            cut.C = c;
            cut.D = d;
            await Settle(editor);
            var sketch = Sketch();
            var drawing = VisualTreeHelper.GetDrawing(sketch) ?? throw new InvalidOperationException("超限时预览为空。");
            if (!AutomationProperties.GetHelpText(sketch).Contains(error) || Action("填入建议值").IsEnabled ||
                Flatten(drawing).OfType<GlyphRunDrawing>().Count() < labels ||
                !Flatten(drawing).OfType<GeometryDrawing>().Any(item => item.Pen?.DashStyle?.Dashes.Count > 0))
                throw new InvalidOperationException($"{cut.Kind} 超限时缺少虚线轮廓、标注或具体原因：{error}");
            Action("确定").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle(editor);
            if (!editor.IsVisible || !editor.ValueOnSave.IsEmpty || cut.C != c || cut.D != d ||
                !All(editor).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains("左视图切口 1") && t.Text.Contains(error)))
                throw new InvalidOperationException("未保留超限输入，或未拦截无效切口。");
            if (labels == 4)
            {
                if (screenshot != null) Capture(editor, Path.ChangeExtension(screenshot, "machining-over-limit.png"));
                var (width, height) = (editor.Width, editor.Height);
                editor.Width = editor.MinWidth;
                editor.Height = editor.MinHeight;
                await Settle(editor);
                if (Sketch().ActualHeight <= 42 || VisualTreeHelper.GetDrawing(Sketch()) is not { } compact ||
                    Flatten(compact).OfType<GlyphRunDrawing>().Count() < labels)
                    throw new InvalidOperationException("最小窗口的超限提示挤掉了标注或预览。");
                if (screenshot != null) Capture(editor, Path.ChangeExtension(screenshot, "machining-limit-compact.png"));
                editor.Width = width;
                editor.Height = height;
            }
            cut.C = cut.D = "";
            await Settle(editor);
        }

        await SelectKind("斜切台阶", 1);
        if (screenshot != null) Capture(editor, Path.ChangeExtension(screenshot, "machining-sloped.png"));
        await VerifyOversize("200", "", "c = 200", 3);
        await SelectKind("凹槽", 2);
        await VerifyOversize("90", "9", "a+c = 120", 4);
        double oldWidth = Sketch().ActualWidth;
        double oldHeight = Sketch().ActualHeight;
        if (editor.Width >= 880 && editor.Height >= 530 && oldHeight < 180)
            throw new InvalidOperationException("宽窗非标加工预览仍过小。");
        Action("放大预览").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Settle(editor);
        if (Sketch().ActualWidth <= oldWidth && Sketch().ActualHeight <= oldHeight)
            throw new InvalidOperationException("放大预览没有增加画布尺寸。");
        Action("返回编辑").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Settle(editor);
        if (screenshot != null)
        {
            DesktopApp.SetAppearance(AppearanceMode.Dark);
            await Settle(editor);
            Capture(editor, Path.ChangeExtension(screenshot, "machining-groove-dark.png"));
            DesktopApp.SetAppearance(AppearanceMode.Light);
            await Settle(editor);
        }
        Action("填入建议值").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Settle(editor);
        if (cut.Read() is not { Kind: CutKind.Notch, A: 30, B: 18, C: > 0, D: 9 } || Action("填入建议值").IsEnabled ||
            All(grid).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == "待填"))
            throw new InvalidOperationException("切口建议值未正确补全，或修改了已有尺寸。");
    }

    static async Task VerifyMachiningWindows(MainWindow window, string? screenshot)
    {
        var row = ModelRules.Validate([ModelRules.DefaultRow()])[0];
        var editor = new MachiningWindow(row, new(), window);
        editor.Show();
        await Settle(editor);
        var tabs = All(editor).OfType<TabControl>().Single();
        string[] names = ["非标辊孔", "主视图", "上视图", "左视图"];
        if (!tabs.Items.OfType<TabItem>().Select(x => x.Header?.ToString()).SequenceEqual(names))
            throw new InvalidOperationException("非标加工界面的视图选项缺失。");
        double width = editor.Width, height = editor.Height;
        editor.Width = editor.MinWidth;
        editor.Height = editor.MinHeight;
        foreach (int tab in new[] { 1, 2, 3 })
        {
            tabs.SelectedIndex = tab;
            await Settle(editor);
            var buttons = All(editor).OfType<Button>().Where(b => b.IsVisible).ToArray();
            if (!All(editor).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == "加工预览（示意图）"))
                throw new InvalidOperationException("缺少非标加工预览。");
            if (!buttons.Any(b => Equals(b.Content, "添加切口")) ||
                buttons.Any(b => Equals(b.Content, "添加孔组")) != (tab != 3))
                throw new InvalidOperationException("异形切或打孔入口与视图不匹配。");
        }
        // An empty WPF DataGrid has no row extent to scroll. Populate the
        // cut table before testing its horizontal scroll at the minimum width.
        All(editor).OfType<Button>().Single(b => b.IsVisible && Equals(b.Content, "添加切口"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var cutGrid = All(editor).OfType<DataGrid>().Single(g => g.IsVisible);
        await Settle(editor);
        await VerifyShiftWheel(editor, cutGrid);
        editor.Width = width;
        editor.Height = height;
        await Settle(editor);
        await VerifyCutGuide(editor, cutGrid, screenshot);
        editor.Width = editor.MinWidth;
        editor.Height = editor.MinHeight;
        tabs.SelectedIndex = 1;
        await Settle(editor);
        All(editor).OfType<Button>().Single(b => b.IsVisible && Equals(b.Content, "添加孔组"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Settle(editor);
        if (!All(editor).OfType<TextBox>().Any(b => b.IsVisible && AutomationProperties.GetName(b) == "水平位置 / 间距（mm）"))
            throw new InvalidOperationException("缺少水平位置与间距输入框。");
        var vertical = All(editor).OfType<TextBox>().Single(b => b.IsVisible && AutomationProperties.GetName(b) == "竖向位置 / 间距（mm）");
        vertical.Text = "20,30*2";
        await Settle(editor);
        if (All(editor).OfType<TextBox>().Any(b => b.IsVisible && AutomationProperties.GetName(b) is "首排离下边（mm）" or "竖排行数" or "竖排中心距（mm）"))
            throw new InvalidOperationException("竖向位置仍保留旧的分离输入框。");
        if (screenshot != null)
        {
            Capture(editor, Path.ChangeExtension(screenshot, "machining-compact.png"));
            editor.Width = width;
            editor.Height = height;
            await Settle(editor);
            Capture(editor, Path.ChangeExtension(screenshot, "machining.png"));
            DesktopApp.SetAppearance(AppearanceMode.Dark);
            await Settle(editor);
            Capture(editor, Path.ChangeExtension(screenshot, "machining-dark.png"));
            DesktopApp.SetAppearance(AppearanceMode.Light);
        }
        editor.Close();

        IReadOnlyList<DrawingPreview> previews = [new("示例零件", new(0, -22, 180, 60),
            [new PreviewPath([new(0, 0), new(180, 0), new(180, 60), new(0, 60)], true, "VISIBLE"),
             new PreviewArc(new(90, 30), 12, 0, 360, "VISIBLE")])];
        string? engine = Environment.GetEnvironmentVariable("ROLLER_UI_PREVIEW_ENGINE");
        if (screenshot != null && File.Exists(engine))
        {
            string template = Path.Combine(AppContext.BaseDirectory, "模板", "标准辊密封.solidcraft");
            ControlClient.HeadlessExecutable = engine;
            var pages = await Exporter.PreviewAsync([row], template, 0, new Progress<ExportProgress>(), CancellationToken.None);
            previews = pages.Select(p => MachiningDxf.CreatePreview(p, new() { IncludeFrame = false })).ToArray();
        }
        // Capture the actual new embedded workspace, not only the legacy preview dialog.
        window.SetInlineDrawings(previews);
        await Settle(window);
        await VerifyThemeSettings(window, screenshot);
        DesktopApp.SetAppearance(AppearanceMode.Light);
        await Settle(window);
        if (screenshot != null)
        {
            Capture(window, Path.ChangeExtension(screenshot, "workspace-preview.png"));
            DesktopApp.SetAppearance(AppearanceMode.Dark);
            await Settle(window);
            Capture(window, Path.ChangeExtension(screenshot, "workspace-preview-dark.png"));
            DesktopApp.SetAppearance(AppearanceMode.Light);
        }
        window.SetInlineDrawings(Array.Empty<DrawingPreview>());
        await Settle(window);
        var preview = new DrawingPreviewWindow(window, previews);
        preview.Show();
        await Settle(preview);
        if (screenshot != null)
        {
            Capture(preview, Path.ChangeExtension(screenshot, "preview.png"));
            DesktopApp.SetAppearance(AppearanceMode.Dark);
            await Settle(preview);
            Capture(preview, Path.ChangeExtension(screenshot, "preview-dark.png"));
            DesktopApp.SetAppearance(AppearanceMode.Light);
            await Settle(preview);
        }
        var zoom = All(preview).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "放大");
        zoom.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!All(preview).OfType<TextBlock>().Any(t => t.Text.Replace(" ", "") == "120%"))
            throw new InvalidOperationException("预览缩放按钮未更新倍率。");
        var fullscreen = All(preview).OfType<Button>().Single(b => Equals(b.Content, "全屏"));
        fullscreen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Settle(preview);
        if (preview.WindowStyle != WindowStyle.None || preview.WindowState != WindowState.Maximized ||
            !Equals(fullscreen.Content, "退出全屏"))
            throw new InvalidOperationException("预览全屏未打开。");
        fullscreen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Settle(preview);
        if (preview.WindowStyle == WindowStyle.None || preview.WindowState != WindowState.Normal)
            throw new InvalidOperationException("预览退出全屏后未恢复。");
        preview.Close();
    }

    static async Task VerifyShiftWheel(Window window, DataGrid grid)
    {
        var viewer = All(grid).OfType<ScrollViewer>().FirstOrDefault(s => s.ScrollableWidth > 0)
            ?? throw new InvalidOperationException($"横向滚动测试需要溢出的表格（{window.Title}，{grid.Items.Count} 行）。");
        viewer.ScrollToHorizontalOffset(0);
        await Settle(window);
        double vertical = viewer.VerticalOffset;
        if (DesktopChrome.TryScrollGridHorizontally(grid, -120, ModifierKeys.None) ||
            !DesktopChrome.TryScrollGridHorizontally(grid, -120, ModifierKeys.Shift))
            throw new InvalidOperationException("滚轮横向滚动未正确识别 Shift。");
        await Settle(window);
        if (viewer.HorizontalOffset <= 0 || viewer.VerticalOffset != vertical)
            throw new InvalidOperationException("Shift＋滚轮未纯横向右移。");
        if (!DesktopChrome.TryScrollGridHorizontally(grid, 120, ModifierKeys.Shift))
            throw new InvalidOperationException("未处理向左的 Shift＋滚轮。");
        await Settle(window);
        if (viewer.HorizontalOffset != 0 || viewer.VerticalOffset != vertical)
            throw new InvalidOperationException("Shift＋滚轮未返回左端。");
    }

    static void VerifyCompactWorkspace(MainWindow window)
    {
        var root = (FrameworkElement)window.Content;
        foreach (string name in new[] { "grid", "output", "outputBase", "preview", "runDxf", "runPdf", "runProject", "log" })
        {
            var control = (FrameworkElement)window.FindName(name);
            var bounds = control.TransformToAncestor(root).TransformBounds(new Rect(control.RenderSize));
            var available = new Rect(root.RenderSize);
            available.Inflate(1, 1);
            if (!control.IsVisible || bounds.Width <= 0 || bounds.Height <= 0 || !available.Contains(bounds))
                throw new InvalidOperationException($"窄窗口中控件 {name} 超出工作区。");
        }

        var actions=(Grid)window.FindName("DrawingCommands");
        var title=(Button)window.FindName("titleSettings");
        var step=(Button)window.FindName("stepDrawing");
        if(actions.Children.Count!=2||Grid.GetColumn(title)!=0||Grid.GetColumn(step)!=1||
            !Equals(title.Content,"标题栏/图纸设置")||!Equals(step.Content,"STEP 批量出图"))
            throw new InvalidOperationException("图纸设置与 STEP 批量出图未同行排列。");
        var log=(TextBox)window.FindName("log");
        if(log.TextWrapping!=TextWrapping.NoWrap||log.HorizontalScrollBarVisibility!=ScrollBarVisibility.Auto||
            All(window).OfType<TextBlock>().Any(v=>v.IsVisible&&v.Text=="任务日志"))
            throw new InvalidOperationException("日志标题或自动换行未移除。");
        if(All(window).OfType<CheckBox>().Any(v=>v.IsVisible&&(Equals(v.Content,"覆盖文件")||Equals(v.Content,"合并 STEP"))))
            throw new InvalidOperationException("导出选项仍显示在主窗口。");
        var grid = (DataGrid)window.FindName("grid");
        if (grid.Items.Count >= 6)
        {
            // The split workspace reserves space for preview at minimum size.
            // Verify that the remaining rows can still be reached by scrolling.
            grid.ScrollIntoView(grid.Items[5], grid.Columns[0]);
            grid.UpdateLayout();
            var sixth = grid.ItemContainerGenerator.ContainerFromIndex(5) as DataGridRow;
            if (sixth == null || sixth.TranslatePoint(new Point(0, sixth.ActualHeight), grid).Y > grid.ActualHeight + 1)
                throw new InvalidOperationException("最小窗口无法滚动到第六行参数。");
            grid.ScrollIntoView(grid.Items[0], grid.Columns[0]);
        }
    }

    internal static async Task Run(MainWindow window,string[] args)
    {
        double originalWidth=window.Width,originalHeight=window.Height;
        string? Arg(string name){int i=Array.IndexOf(args,name);return i>=0&&i+1<args.Length?args[i+1]:null;}
        window.LoadSmokeRows();
        window.VerifySpreadsheetInteractions();
        window.VerifyInlineParameterUi();
        window.VerifyInlinePreviewWorkspace();
        DesktopApp.SetAppearance(AppearanceMode.Dark);
        window.BeginOperationProgress("正在生成预览…",1,false);
        try
        {
            await Settle(window);
            var busyGrid=(DataGrid)window.FindName("grid");
            if(!window.IsEnabled || !busyGrid.IsEnabled || Luminance(Background(busyGrid))>.20)
                throw new InvalidOperationException("进度窗口打开时深色参数表被禁用或背景变白。");
            VerifyGridHeaders(window,AppearanceMode.Dark);
            if(Arg("--screenshot") is string busyScreenshot)Capture(window,Path.ChangeExtension(busyScreenshot,"busy-dark.png"));
        }
        finally { window.CloseOperationProgress(); DesktopApp.SetAppearance(AppearanceMode.Light); }
        var operation = new OperationProgressWindow(window,"正在整理参数…",4,true);
        try
        {
            operation.Show();await Settle(operation);
            operation.Report(new("正在生成模型",2));
            if(operation.ProgressValue!=225)throw new InvalidOperationException("模型阶段进度错误。");
            operation.Report(new("正在渲染 PDF",PdfDone:2,PdfTotal:4));
            if(operation.ProgressValue!=700)throw new InvalidOperationException("PDF 页数进度错误。");
            operation.Report(new("日志消息"));
            if(operation.ProgressValue!=700)throw new InvalidOperationException("日志导致进度回退。");
            if(Arg("--screenshot") is string progressScreenshot)Capture(operation,Path.ChangeExtension(progressScreenshot,"progress.png"));
            operation.Finish("已完成");
            if(operation.ProgressValue!=1000)throw new InvalidOperationException("任务完成进度不是 100%。");
        }
        finally { operation.Dismiss(); }
        foreach(var mode in new[]{AppearanceMode.Automatic,AppearanceMode.Dark,AppearanceMode.Light})
        {
            DesktopApp.SetAppearance(mode);await Settle(window);window.VerifyUi();VerifyContrast(window);VerifyGridHeaders(window,mode);VerifyGridRows(window);
            window.VerifyMachiningButtonLayout();await Settle(window);
            window.SelectSmokeRow();await Settle(window);VerifySelectedRow(window,mode);await VerifyCellEditingAppearance(window);window.ClearSmokeSelection();
        }
        DesktopApp.SetAppearance(AppearanceMode.Light);await Settle(window);
        window.Width = window.MinWidth;
        await Settle(window);
        await VerifyShiftWheel(window, (DataGrid)window.FindName("grid"));
        window.Width = originalWidth;
        await Settle(window);
        await VerifyMachiningWindows(window, Arg("--screenshot"));
        var pin = All(window).OfType<CheckBox>().Single(x => Equals(x.Content, "置顶"));
        bool wasPinned = window.Topmost;
        pin.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, !wasPinned);
        await Settle(window);
        if (window.Topmost == wasPinned) throw new InvalidOperationException("置顶开关未更新主窗口。");
        pin.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, wasPinned);
        await Settle(window);
        window.VerifyUi();
        if(Arg("--screenshot") is string normal)
        {
            ((TextBlock)window.FindName("status")).Text = "准备就绪";
            await Settle(window);
            Capture(window,normal);
            window.SelectSmokeRow();await Settle(window);
            VerifySelectedRow(window,AppearanceMode.Light);
            Capture(window,Path.ChangeExtension(normal,"selected.png"));
            window.ClearSmokeSelection();
        }
        if(Arg("--dark-screenshot") is string dark)
        {
            DesktopApp.SetAppearance(AppearanceMode.Dark);window.SelectSmokeRow();await Settle(window);
            VerifyContrast(window);VerifyGridHeaders(window,AppearanceMode.Dark);VerifySelectedRow(window,AppearanceMode.Dark);
            Capture(window,dark);window.ClearSmokeSelection();
        }
        if(Arg("--about-screenshot") is string about)
        {
            var dialog=new AboutWindow{Owner=window};dialog.Show();
            foreach(var mode in new[]{AppearanceMode.Light,AppearanceMode.Dark}){DesktopApp.SetAppearance(mode);await Settle(dialog);VerifyContrast(dialog);VerifyAboutLayout(dialog);Capture(dialog,mode==AppearanceMode.Light?about:Path.ChangeExtension(about,"dark.png"));}
            dialog.Close();
        }
        if(Arg("--update-prompt-screenshot") is string promptPath)
        {
            var dialog=new UpdatePromptWindow("2.2.6","2.2.5"){Owner=window};dialog.Show();
            foreach(var mode in new[]{AppearanceMode.Light,AppearanceMode.Dark})
            {
                DesktopApp.SetAppearance(mode);await Settle(dialog);VerifyContrast(dialog);VerifyUpdatePrompt(dialog);
                Capture(dialog,mode==AppearanceMode.Light?promptPath:Path.ChangeExtension(promptPath,"dark.png"));
            }
            dialog.Close();
        }
        if(Arg("--settings-screenshot") is string settings)
        {
            var dialog=new SettingsWindow(new(),AppearanceMode.Automatic,true,false){Owner=window};dialog.Show();
            await Settle(dialog);
            if(!dialog.OverwriteFiles||dialog.CombineStep||!All(dialog).OfType<CheckBox>().Any(v=>v.IsVisible&&Equals(v.Content,"覆盖文件"))||!All(dialog).OfType<CheckBox>().Any(v=>v.IsVisible&&Equals(v.Content,"合并 STEP")))
                throw new InvalidOperationException("常规设置未正确加载导出选项。");
            foreach(var mode in new[]{AppearanceMode.Light,AppearanceMode.Dark})
            {
                dialog.Tabs.SelectedIndex = 0;
                await Settle(dialog);
                All(dialog).OfType<ComboBox>().Single(c => AutomationProperties.GetName(c) == "深浅模式").SelectedValue = mode;
                for(int tab=0;tab<dialog.Tabs.Items.Count;tab++)
                {
                    dialog.Tabs.SelectedIndex=tab;await Settle(dialog);VerifyContrast(dialog);VerifySelectedTab(dialog,tab);
                    string suffix=(mode==AppearanceMode.Dark?"dark.":"")+(tab==0?"":$"tab{tab}.")+"png";
                    Capture(dialog,Path.ChangeExtension(settings,suffix));
                }
            }
            dialog.Close();
        }
        if(Arg("--minimum-screenshot") is string minimum)
        {
            window.Width=window.MinWidth;window.Height=window.MinHeight;DesktopApp.SetAppearance(AppearanceMode.Light);await Settle(window);window.VerifyUi();VerifyContrast(window);VerifyCompactWorkspace(window);Capture(window,minimum);
        }
        await VerifyFooterSettings(window);
        double testWidth=Math.Clamp(window.MinWidth+80,window.MinWidth,Math.Max(window.MinWidth,SystemParameters.WorkArea.Width));
        double testHeight=Math.Clamp(window.MinHeight+60,window.MinHeight,Math.Max(window.MinHeight,SystemParameters.WorkArea.Height));
        window.Width=testWidth;window.Height=testHeight;await Settle(window);window.SaveSettings();
        var persisted=DesktopSettings.Load();
        if(Math.Abs(persisted.windowWidth-window.ActualWidth)>1||Math.Abs(persisted.windowHeight-window.ActualHeight)>1)
            throw new InvalidOperationException("主窗口尺寸未正确保存。");
        var reopened=new MainWindow(persisted);
        if(Math.Abs(reopened.Width-testWidth)>1||Math.Abs(reopened.Height-testHeight)>1)
            throw new InvalidOperationException("主窗口未恢复上次尺寸。");
        window.Width=originalWidth;window.Height=originalHeight;await Settle(window);window.SaveSettings();
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"smoke-success.txt"),"PASS: six-row data; WPS-style fill series/copy; bulk column editing; checkbox-header select-all; ten theme choices, live preview, save/reopen, cancel, legacy settings, contrast resources; selected-cell outline and fill handle; selected settings-tab background and indicator; themed update prompt; aligned About dialog; embedded left workspace task log; main/settings/about/update prompt and minimum size; responsive machining layout and preview zoom/fullscreen; footer editing, cancel and reset; window size save/restore.");
        window.Close();
    }
}
