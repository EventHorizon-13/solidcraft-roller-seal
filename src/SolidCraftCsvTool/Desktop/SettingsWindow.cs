using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using System.Windows.Media;

namespace SolidCraftCsvTool;

internal sealed class SettingsWindow : Window
{
    readonly DrawingOptions initial;
    readonly AppearanceMode initialAppearance;
    readonly string initialTheme;
    sealed record ModeChoice(AppearanceMode Mode, string Name);
    readonly TextBox template=Field(),fonts=Field(),hidden=Field(),viewGap=Field(),margin=Field(),sheetGap=Field();
    readonly ComboBox styles=new(){MinHeight=28,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,3,0,3)};
    readonly ComboBox appearance = AppearanceField("深浅模式");
    readonly ComboBox theme = AppearanceField("界面主题");
    readonly CheckBox frame=new(){Content="添加图框与标题栏",Margin=new Thickness(0,8,0,8)};
    readonly CheckBox overwriteFiles=new(){Content="覆盖文件",Margin=new Thickness(0,4,0,4)};
    readonly CheckBox combineStep=new(){Content="合并 STEP",Margin=new Thickness(0,4,0,4),ToolTip="仅导出完整项目时生效"};
    readonly Grid titles=new();
    readonly CheckBox footerVisible = new() { Content = "显示文件名和页码", Margin = new(0, 4, 0, 6) };
    readonly CheckBox footerAvoid = new() { Content = "自动避开图框文字", Margin = new(0, 0, 0, 6) };
    readonly TextBox footerX = Field(), footerY = Field(), footerHeight = Field(), footerWidth = Field();
    readonly Dictionary<string,TextBox> titleEditors=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> titleValues;
    internal readonly TabControl Tabs=new();
    public DrawingOptions Value {get;private set;}
    public AppearanceMode Appearance => (appearance.SelectedItem as ModeChoice)?.Mode ?? initialAppearance;
    public string Theme => (theme.SelectedItem as ThemeChoice)?.Id ?? initialTheme;
    public bool OverwriteFiles=>overwriteFiles.IsChecked==true;
    public bool CombineStep=>combineStep.IsChecked==true;
    internal SettingsWindow(DrawingOptions initial, AppearanceMode mode, bool overwrite = false,
        bool combined = true, string themeId = ThemePalette.Default)
    {
        this.initial=initial;Value=initial;initialAppearance=mode;titleValues=new(initial.TitleBlockAttributes??[],StringComparer.OrdinalIgnoreCase);
        initialTheme = ThemePalette.Resolve(themeId).Id;
        DesktopChrome.Apply(this);
        Title = "设置";
        Width = Math.Min(800, SystemParameters.WorkArea.Width);
        Height = Math.Min(510, SystemParameters.WorkArea.Height);
        MinWidth = Math.Min(620, Width);
        MinHeight = Math.Min(400, Height);
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Tabs.ItemContainerStyle = DesktopChrome.TabStyle();
        Tabs.Background=Brushes.Transparent;
        Tabs.Margin = new(14, 0, 14, 8);
        appearance.DisplayMemberPath = nameof(ModeChoice.Name);
        appearance.SelectedValuePath = nameof(ModeChoice.Mode);
        appearance.ItemsSource = new ModeChoice[]
        {
            new(AppearanceMode.Automatic, "跟随系统"), new(AppearanceMode.Light, "浅色"), new(AppearanceMode.Dark, "深色")
        };
        appearance.SelectedValue = mode;
        theme.DisplayMemberPath = nameof(ThemeChoice.Name);
        theme.SelectedValuePath = nameof(ThemeChoice.Id);
        theme.ItemsSource = ThemePalette.Choices;
        theme.SelectedValue = initialTheme;
        var general = Rows();
        Add(general, "深浅模式", appearance);
        Add(general, "界面主题", theme);
        Add(general, "主题预览", ThemeSample());
        overwriteFiles.IsChecked=overwrite;combineStep.IsChecked=combined;
        var exports=new StackPanel{Orientation=Orientation.Vertical};exports.Children.Add(overwriteFiles);exports.Children.Add(combineStep);
        Add(general,"导出选项",exports);
        Page("常规", "常规设置", SystemParameters.HighContrast
            ? "当前使用 Windows 对比度主题。退出对比度主题后将应用所选配色。"
            : "切换时即时预览。取消或关闭窗口可恢复原来的外观。", general);
        template.IsReadOnly=true;fonts.IsReadOnly=true;
        System.Windows.Automation.AutomationProperties.SetName(template, "DXF 图框模板");
        System.Windows.Automation.AutomationProperties.SetName(fonts, "SHX 字体目录");template.Text=initial.TemplatePath;fonts.Text=initial.FontDirectory;
        frame.IsChecked=initial.IncludeFrame;
        var resources=Rows();Add(resources,"DXF 图框模板",Picker(template,ChooseTemplate,()=>{RememberTitles();template.Text="";LoadTemplate("_5");}));
        Add(resources,"SHX 字体目录",Picker(fonts,ChooseFonts));Add(resources,"图框",frame);Page("图框与字体", "图框与字体", "选择图纸使用的图框模板和 SHX 字体。", resources);
        hidden.Text=initial.HiddenLineScale.ToString(CultureInfo.InvariantCulture);viewGap.Text=initial.ViewGap.ToString(CultureInfo.InvariantCulture);
        margin.Text=initial.FrameMargin.ToString(CultureInfo.InvariantCulture);sheetGap.Text=initial.SheetGap.ToString(CultureInfo.InvariantCulture);
        var dimensions=Rows();Add(dimensions,"标注样式",styles);Add(dimensions,"隐藏线比例",hidden);Add(dimensions,"视图净间距 / mm",viewGap);
        Add(dimensions,"图框留白 / mm",margin);Add(dimensions,"图纸间距 / mm",sheetGap);Page("标注与排布", "标注与排布", "调整尺寸样式、视图间距与图纸留白。", dimensions);
        var titlePage = new StackPanel();
        titlePage.Children.Add(titles);
        titlePage.Children.Add(FooterFields());
        Page("标题栏属性", "标题栏属性", null, titlePage);
        titles.IsEnabled=frame.IsChecked==true;
        frame.Checked+=(_,_)=>titles.IsEnabled=true;frame.Unchecked+=(_,_)=>titles.IsEnabled=false;
        LoadTemplate(initial.DimensionStyleName);
        appearance.SelectionChanged += PreviewAppearance;
        theme.SelectionChanged += PreviewAppearance;
        Closing += (_, _) =>
        {
            if (DialogResult != true) DesktopApp.SetAppearance(initialAppearance, initialTheme);
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = DesktopChrome.Button("取消");
        cancel.MinWidth = 80; cancel.IsCancel = true; cancel.Margin = new(0, 0, 8, 0);
        var save = DesktopChrome.Button("保存", primary: true);
        save.MinWidth = 80; save.IsDefault = true; save.Click += Save;
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        Content = DesktopChrome.Dialog(Tabs, buttons, DesktopChrome.Header("设置"));
    }
    Grid FooterFields()
    {
        var grid = Rows();
        grid.Margin = new(0, 12, 0, 4);
        void Full(UIElement element)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Grid.SetRow(element, row);
            Grid.SetColumnSpan(element, 2);
            grid.Children.Add(element);
        }
        Full(new Separator { Margin = new(0, 0, 0, 10) });
        Full(DesktopChrome.Heading("文件名和页码", 15));
        Full(new TextBlock
        {
            Text = "以图框左下角为原点（无图框时为纸面左下角），X 向右、Y 向上。按 A4 图纸毫米设置。",
            TextWrapping = TextWrapping.Wrap, Opacity = .75, Margin = new(0, 3, 0, 6)
        });
        Full(footerVisible);
        footerAvoid.ToolTip = "必要时向上移开；如需严格按 X/Y 放置，请取消勾选。";
        Full(footerAvoid);
        void AddField(string label, TextBox editor)
        {
            AutomationProperties.SetName(editor, "页脚" + label);
            Add(grid, label, editor);
        }
        AddField("X / mm", footerX);
        AddField("Y / mm", footerY);
        AddField("字高 / mm", footerHeight);
        AddField("最大宽度 / mm", footerWidth);
        void Fill(SheetFooterOptions options)
        {
            footerVisible.IsChecked = options.Visible;
            footerAvoid.IsChecked = options.AvoidFrameText;
            footerX.Text = options.X.ToString(CultureInfo.InvariantCulture);
            footerY.Text = options.Y.ToString(CultureInfo.InvariantCulture);
            footerHeight.Text = options.TextHeight.ToString(CultureInfo.InvariantCulture);
            footerWidth.Text = options.MaxWidth.ToString(CultureInfo.InvariantCulture);
        }
        var reset = DesktopChrome.Button("恢复页脚默认值");
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new(0, 5, 0, 0);
        reset.Click += (_, _) => Fill(new());
        Full(reset);
        Fill(initial.EffectiveSheetFooter);
        return grid;
    }

    void PreviewAppearance(object sender, SelectionChangedEventArgs e)
    {
        if (appearance.SelectedItem != null && theme.SelectedItem != null)
            DesktopApp.SetAppearance(Appearance, Theme);
    }

    static ComboBox AppearanceField(string label)
    {
        var field = new ComboBox { MinHeight = 30, Margin = new(0, 3, 0, 3), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(field, label);
        return field;
    }

    static FrameworkElement ThemeSample()
    {
        var samples = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 4, 0, 5) };
        void Swatch(string label, string background, string foreground)
        {
            var text = new TextBlock { Text = label };
            text.SetResourceReference(TextBlock.ForegroundProperty, foreground);
            var swatch = new Border { Child = text, Padding = new(12, 6, 12, 6), CornerRadius = new(4), Margin = new(0, 0, 6, 0) };
            swatch.SetResourceReference(Border.BackgroundProperty, background);
            samples.Children.Add(swatch);
        }
        Swatch("普通文字", "DesktopHeaderBrush", "DesktopTextBrush");
        Swatch("选中项", "GridSelectionBackgroundBrush", "GridSelectionForegroundBrush");
        Swatch("主要操作", "WorkspacePrimaryBrush", "WorkspacePrimaryTextBrush");
        return samples;
    }

    static TextBox Field()=>new(){MinHeight=28,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,3,0,3)};
    static Grid Rows()
    {
        var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(150)});grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});return grid;
    }
    static void Add(Grid grid,string label,UIElement control)
    {
        int row=grid.RowDefinitions.Count;grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var text = new Label { Content = label, Target = control as UIElement, Padding = new(0),
            VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 6, 12, 6) };
        Grid.SetRow(text,row);grid.Children.Add(text);Grid.SetRow(control,row);Grid.SetColumn(control,1);grid.Children.Add(control);
    }
    void Page(string tab, string title, string? description, UIElement body)
    {
        var content = new StackPanel { Margin = new(12, 9, 12, 12) };
        content.Children.Add(DesktopChrome.Heading(title, 18));
        if (description != null) content.Children.Add(DesktopChrome.Secondary(description));
        var group = DesktopChrome.Surface(body);
        group.Padding = new(10, 5, 10, 5);
        group.Margin = new(0, 8, 0, 0);
        content.Children.Add(group);
        Tabs.Items.Add(new TabItem
        {
            Header = tab,
            Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        });
    }
    static DockPanel Picker(TextBox field,Action choose,Action? clear=null)
    {
        var panel=new DockPanel{LastChildFill=true};
        if(clear!=null)
        {
            var button=new Button{Content="清除",MinWidth=66,Margin=new Thickness(6,4,0,4)};button.Click+=(_,_)=>clear();DockPanel.SetDock(button,Dock.Right);panel.Children.Add(button);
        }
        var browse=new Button{Content="选择…",MinWidth=76,Margin=new Thickness(6,4,0,4)};browse.Click+=(_,_)=>choose();DockPanel.SetDock(browse,Dock.Right);panel.Children.Add(browse);panel.Children.Add(field);return panel;
    }
    void ChooseTemplate()
    {
        var dialog=new OpenFileDialog{Filter="DXF 图框与标注模板 (*.dxf)|*.dxf"};if(dialog.ShowDialog(this)!=true)return;
        RememberTitles();string previous=template.Text;template.Text=dialog.FileName;
        try{LoadTemplate(Convert.ToString(styles.SelectedItem)??"_5");}
        catch(Exception ex){template.Text=previous;DesktopChrome.Notice(this, "模板读取失败", ex.Message, warning: true);}
    }
    void ChooseFonts()
    {
        var dialog=new OpenFolderDialog{Title="选择包含 gbenor.shx 和 gbcbig.shx 的外置字体目录",InitialDirectory=Directory.Exists(fonts.Text)?fonts.Text:""};
        if(dialog.ShowDialog(this)==true)fonts.Text=dialog.FolderName;
    }
    void RememberTitles(){foreach(var pair in titleEditors)titleValues[pair.Key]=pair.Value.Text.Trim();}
    void LoadTemplate(string selected)
    {
        string[] names=string.IsNullOrWhiteSpace(template.Text)?["_5"]:(netDxf.DxfDocument.Load(template.Text)??throw new InvalidDataException("无法读取 DXF 模板。")).DimensionStyles.Select(s=>s.Name).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var fields=DrawingResources.TitleFields(new(){TemplatePath=template.Text});
        styles.ItemsSource=names;styles.SelectedItem=names.FirstOrDefault(n=>n.Equals(selected,StringComparison.OrdinalIgnoreCase))??names.FirstOrDefault();
        titles.Children.Clear();titles.RowDefinitions.Clear();titles.ColumnDefinitions.Clear();titleEditors.Clear();
        for(int pair=0;pair<2;pair++){titles.ColumnDefinitions.Add(new(){Width=new GridLength(90)});titles.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});}
        titles.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var hint=new TextBlock{Text=fields.Count==0?"选择含标题栏属性的 DXF 模板后，可编辑对应字段。":"留空保留模板原值；图名留空时按零件编号自动填写。",TextWrapping=TextWrapping.Wrap,Opacity=.75,Margin=new Thickness(0,0,0,12)};
        Grid.SetColumnSpan(hint,4);titles.Children.Add(hint);int index=0;
        foreach(var field in fields)
        {
            int row=1+index/2,column=index%2*2;if(column==0)titles.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var label=new TextBlock{Text=field.Key,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(column==0?0:12,6,8,6)};
            var editor=Field();editor.Text=titleValues.GetValueOrDefault(field.Key)??"";editor.ToolTip="模板原值："+field.Value;titleEditors.Add(field.Key,editor);
            Grid.SetRow(label,row);Grid.SetColumn(label,column);titles.Children.Add(label);Grid.SetRow(editor,row);Grid.SetColumn(editor,column+1);titles.Children.Add(editor);index++;
        }
    }
    static double Number(TextBox field,string name)=>double.TryParse(field.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var value)&&double.IsFinite(value)?value:throw new InvalidDataException(name+"必须为有效数字。");
    void Save(object sender,RoutedEventArgs e)
    {
        try
        {
            RememberTitles();var value=initial with{TemplatePath=template.Text,FontDirectory=fonts.Text,DimensionStyleName=Convert.ToString(styles.SelectedItem)??"_5",HiddenLineScale=Number(hidden,"隐藏线比例"),ViewGap=Number(viewGap,"视图间距"),FrameMargin=Number(margin,"图框留白"),SheetGap=Number(sheetGap,"图纸间距"),IncludeFrame=frame.IsChecked==true,TitleBlockAttributes=new(titleValues,StringComparer.OrdinalIgnoreCase)};
            value = value with { SheetFooter = new SheetFooterOptions(footerVisible.IsChecked == true,
                Number(footerX, "页脚 X"), Number(footerY, "页脚 Y"), Number(footerHeight, "页脚字高"), Number(footerWidth, "页脚最大宽度"), footerAvoid.IsChecked == true) };
            _ = DrawingResources.Load(value);
            // A theme preview must not invalidate an up-to-date drawing or materialize untouched title fields.
            var previous = initial.TitleBlockAttributes ?? [];
            if (titleValues.All(p => p.Value == (previous.GetValueOrDefault(p.Key) ?? "")))
                value = value with { TitleBlockAttributes = previous };
            Value = value;
            DialogResult = true;
        }
        catch(Exception ex){DesktopChrome.Notice(this, "请检查设置", ex.Message, warning: true);}
    }
}
