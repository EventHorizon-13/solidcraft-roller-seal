using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace SolidCraftCsvTool;

internal sealed class MachiningWindow : Window
{
    public sealed class CutRow
    {
        public string Kind { get; set; } = CustomMachining.CutNames[0];
        public string A { get; set; } = "";
        public string B { get; set; } = "";
        public string C { get; set; } = "";
        public string D { get; set; } = "";
        public string Rotation { get; set; } = "0";
        public bool Mirror { get; set; }
        public string Depth { get; set; } = "";
        public string Start { get; set; } = "本侧";

        public ProfileCut Read()
        {
            var kind = (CutKind)Array.IndexOf(CustomMachining.CutNames, Kind);
            return new(kind, Number(A, "a"), Number(B, "b"),
                kind is CutKind.Notch or CutKind.SlopedStep ? Number(C, "c") : 0,
                kind == CutKind.Notch ? Number(D, "d") : 0, Integer(Rotation, "旋转角度"), Mirror,
                string.IsNullOrWhiteSpace(Depth) ? null : Number(Depth, "切深"), Start == "对侧");
        }

        public static CutRow From(ProfileCut cut) => new()
        {
            Kind = CustomMachining.CutNames[(int)cut.Kind], A = F(cut.A), B = Value(cut.B),
            C = Value(cut.C), D = cut.Kind == CutKind.Notch ? F(cut.D) : "", Rotation = F(cut.Rotation),
            Mirror = cut.Mirror, Depth = cut.Depth is double depth ? F(depth) : "", Start = cut.FromOpposite ? "对侧" : "本侧"
        };
    }

    public sealed class HoleRow
    {
        public string Kind { get; set; } = CustomMachining.HoleNames[0];
        public string Horizontal { get; set; } = "";
        public string Vertical { get; set; } = "";
        public string Diameters { get; set; } = "8";
        public string PocketSize { get; set; } = "";
        public string Depth { get; set; } = "";
        public string Radius { get; set; } = "";

        public HoleArray Read(MachiningFace face)
        {
            var kind = (HoleKind)Array.IndexOf(CustomMachining.HoleNames, Kind);
            bool automatic = string.IsNullOrWhiteSpace(Horizontal);
            var vertical = Numbers(Vertical, "竖向位置 / 间距");
            double pocketWidth = 0; double? pocketHeight = null;
            if (kind == HoleKind.SquareCounterbore)
            {
                var sizes = PocketSize.Split(['*', '×', '＊', 'x', 'X'], StringSplitOptions.TrimEntries);
                if (sizes.Length is < 1 or > 2) throw new InvalidDataException("方形沉孔尺寸请填写 30 或 30*20（横向×竖向）。");
                pocketWidth = Number(sizes[0], "沉孔横向尺寸");
                if (sizes.Length == 2) pocketHeight = Number(sizes[1], "沉孔竖向尺寸");
            }
            else if (kind == HoleKind.RoundCounterbore) pocketWidth = Number(PocketSize, "沉孔直径");
            return new(face, kind, 0, vertical[0], 0,
                pocketWidth,
                kind == HoleKind.Through ? 0 : Number(Depth, "沉孔深度"),
                kind == HoleKind.SquareCounterbore && !string.IsNullOrWhiteSpace(Radius) ? Number(Radius, "圆角半径") : 0,
                Rows: vertical.Length, PitchV: vertical.Length > 1 ? vertical[1] : 0,
                Horizontal: automatic ? null : Numbers(Horizontal, "水平位置 / 间距"),
                Diameters: Numbers(Diameters, "通孔直径"), AutoHorizontal: automatic, Vertical: vertical, PocketHeight: pocketHeight);
        }

        public static HoleRow From(HoleArray hole) => new()
        {
            Kind = CustomMachining.HoleNames[(int)hole.Kind],
            Horizontal = hole.AutoHorizontal ? "" : Join(hole.Horizontal ?? MachiningPlan.LegacyDrillChain(hole)),
            Vertical = Join(hole.Vertical ?? MachiningPlan.LegacyVerticalDrillChain(hole)), Diameters = Join(hole.Diameters ?? [hole.Diameter]),
            PocketSize = hole.Kind == HoleKind.SquareCounterbore && hole.PocketHeight.HasValue ? $"{F(hole.PocketWidth)}*{F(hole.EffectivePocketHeight)}" : Value(hole.PocketSize), Depth = Value(hole.Depth), Radius = Value(hole.Radius)
        };
    }

    readonly PreparedRow row;
    readonly MachiningPlan standard;
    readonly List<DataGrid> grids = [];
    readonly TabControl tabs = new();
    readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };
    readonly TextBox rollerChain = new();
    readonly TextBox stepDiameter = new();
    readonly TextBox stepDepth = new();
    readonly ComboBox stepSide = new() { ItemsSource = new[] { "正面", "背面" }, SelectedIndex = 0 };
    readonly TextBox rollerOffsets = new();
    double?[]? legacyRollerDistances;
    readonly TextBox rollerDiameters = new();
    readonly Dictionary<MachiningFace, Schematic> previews = [];
    readonly Schematic rollerPreview = new();
    readonly TextBlock rollerSummary = new() { TextWrapping = TextWrapping.Wrap };
    readonly Dictionary<MachiningFace, TextBlock> previewNotices = [];
    readonly Dictionary<MachiningFace, TextBlock> defaultPositions = [];
    bool updateQueued;
    readonly Dictionary<MachiningFace, System.Collections.ObjectModel.ObservableCollection<CutRow>> cuts = [];
    readonly Dictionary<MachiningFace, System.Collections.ObjectModel.ObservableCollection<HoleRow>> holes = [];

    public CustomMachining ValueOnSave { get; private set; } = new();

    public MachiningWindow(PreparedRow row, CustomMachining current, Window owner)
    {
        this.row = row;
        standard = new(row);
        Owner = owner;
        Title = $"非标加工 · {row.Name}";
        MaxWidth = SystemParameters.WorkArea.Width;
        MaxHeight = SystemParameters.WorkArea.Height;
        MinWidth = Math.Min(610, MaxWidth);
        MinHeight = Math.Min(420, MaxHeight);
        Width = Math.Min(990, MaxWidth);
        Height = Math.Min(710, MaxHeight);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        DesktopChrome.Apply(this);
        ShowInTaskbar = false;
        tabs.ItemContainerStyle = DesktopChrome.TabStyle();
        tabs.Margin = new(14, 0, 14, 6);
        tabs.Background = Brushes.Transparent;

        var footer = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(actions, Dock.Right);
        footer.Children.Add(actions);
        var cancel = DesktopChrome.Button("取消");
        cancel.IsCancel = true;
        cancel.MinWidth = 76;
        cancel.Margin = new(0, 0, 8, 0);
        var save = DesktopChrome.Button("确定", primary: true);
        save.MinWidth = 76;
        save.Click += (_, _) => Save();
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        footer.Children.Add(message);
        Content = DesktopChrome.Dialog(tabs, footer, DesktopChrome.Header("非标加工", $"零件 {row.Name}"));

        AddDistances(current);
        foreach (var face in Enum.GetValues<MachiningFace>())
            AddFace(face, current);
        tabs.SelectionChanged += (_, e) =>
        {
            if (e.OriginalSource == tabs) RefreshPreview();
        };
        RefreshPreview();
    }

    void AddDistances(CustomMachining current)
    {
        var pane = new StackPanel();
        var sketch = PreviewPanel(rollerPreview, Hint(rollerSummary));
        legacyRollerDistances = current.RollerChain == null && current.HasCustomDistances ? current.RollerDistances : null;
        var segments = current.RollerChain ?? legacyRollerDistances;
        if (segments is { Length: > 0 }) rollerChain.Text = MachiningList.Display(segments);
        if (current.RollerDiameters is { } diameters) rollerDiameters.Text = Join(diameters);
        if (current.RollerOffsets is { } offsets) rollerOffsets.Text = Join(offsets);
        pane.Children.Add(SectionTitle("辊孔圆心位置"));
        pane.Children.Add(Hint("孔距链与孔径在主界面直接编辑；变径时主表孔径填小径。"));
        pane.Children.Add(Field("圆心上下偏移（mm）", rollerOffsets));
        rollerOffsets.ToolTip = "以基体上表面为 0；向上为正，向下为负。例如 0*2,-5,0*3。留空为 0。";
        pane.Children.Add(Hint("向上为正，向下为负；留空为 0。"));
        rollerOffsets.TextChanged += (_, _) => QueuePreview();
        pane.Children.Add(SectionTitle("同心变径（全部辊孔，含端部半孔）"));
        pane.Children.Add(Hint("等径孔请留空。例：主表孔径 80、宽度 200，大径 100、深度 160，另一侧留 40。"));
        pane.Children.Add(Field("大径（mm）", stepDiameter));
        pane.Children.Add(Field("大径深度（mm）", stepDepth));
        pane.Children.Add(Field("大径开孔面", stepSide));
        if (current.Step is { } step)
        {
            stepDiameter.Text = F(step.Diameter);
            stepDepth.Text = F(step.Depth);
            stepSide.SelectedIndex = step.FromBack ? 1 : 0;
        }
        stepDiameter.TextChanged += (_, _) => QueuePreview();
        stepDepth.TextChanged += (_, _) => QueuePreview();
        stepSide.SelectionChanged += (_, _) => QueuePreview();
        tabs.Items.Add(new TabItem { Header = "非标辊孔", Content = PreviewAndEditor(sketch, pane) });
    }

    void AddFace(MachiningFace face, CustomMachining current)
    {
        var cutRows = cuts[face] = new((current.Cuts ?? []).Where(x => x.Face == face).Select(x => CutRow.From(x.Profile)));
        var cutGrid = NewGrid(cutRows);
        ChoiceColumn(cutGrid, "切口类型", nameof(CutRow.Kind), CustomMachining.CutNames, 116);
        foreach (string key in new[] { "A", "B", "C", "D" }) TextColumn(cutGrid, key.ToLowerInvariant(), key, 65);
        TextColumn(cutGrid, "切深", nameof(CutRow.Depth), 70);
        ChoiceColumn(cutGrid, "起切面", nameof(CutRow.Start), ["本侧", "对侧"], 72);
        var rotate = new FrameworkElementFactory(typeof(Button));
        rotate.SetBinding(ContentControl.ContentProperty, new Binding(nameof(CutRow.Rotation)) { StringFormat = "↻ {0}°" });
        rotate.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 1, 2, 1));
        rotate.SetValue(Control.PaddingProperty, new Thickness(6, 2, 6, 2));
        rotate.SetValue(FrameworkElement.MinHeightProperty, 0d);
        rotate.SetValue(FrameworkElement.ToolTipProperty, "每次逆时针旋转 90°");
        rotate.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Button button && button.DataContext is CutRow cut)
            {
                cutGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                cut.Rotation = ((Integer(cut.Rotation, "旋转") + 90) % 360).ToString(CultureInfo.InvariantCulture);
                button.GetBindingExpression(ContentControl.ContentProperty)?.UpdateTarget();
                QueuePreview();
            }
        }));
        cutGrid.Columns.Add(new DataGridTemplateColumn { Header = "旋转", CellTemplate = new DataTemplate { VisualTree = rotate }, Width = 78 });
        var mirror = new FrameworkElementFactory(typeof(Button));
        mirror.SetBinding(ContentControl.ContentProperty, new Binding(nameof(CutRow.Mirror)) { Converter = new MirrorLabel() });
        mirror.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 1, 2, 1));
        mirror.SetValue(Control.PaddingProperty, new Thickness(6, 2, 6, 2));
        mirror.SetValue(FrameworkElement.MinHeightProperty, 0d);
        mirror.SetValue(FrameworkElement.ToolTipProperty, "切换水平镜像");
        mirror.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Button button && button.DataContext is CutRow cut)
            {
                cutGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                cut.Mirror = !cut.Mirror;
                button.GetBindingExpression(ContentControl.ContentProperty)?.UpdateTarget();
                QueuePreview();
            }
        }));
        cutGrid.Columns.Add(new DataGridTemplateColumn { Header = "镜像", CellTemplate = new DataTemplate { VisualTree = mirror }, Width = 72 });
        var (_, _, thickness) = standard.Size(face);
        var pane = new StackPanel();
        var sketch = previews[face] = new Schematic();
        var notice = previewNotices[face] = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var preview = PreviewPanel(sketch, Hint(notice));
        if (face != MachiningFace.Left)
        {
            var summary = defaultPositions[face] = new TextBlock { TextWrapping = TextWrapping.Wrap };
            pane.Children.Add(Hint(summary));
            pane.Children.Add(new Expander { Header = "打孔 / 孔组", IsExpanded = true, Content = HoleEditor(face, current), Margin = new(0, 2, 0, 4) });
        }

        var cutPanel = Section(cutGrid, "添加切口",
            () =>
            {
                var (width, height, _) = ReadRollerPlanOrStandard().Size(face);
                var cut = new CutRow { A = F(width * .15), B = F(height * .2) };
                cutRows.Add(cut);
                cutGrid.SelectedItem = cut;
                cutGrid.ScrollIntoView(cut);
            },
            () => { if (cutGrid.SelectedItem is CutRow cut) cutRows.Remove(cut); },
            $"切深留空为贯通（标准基体厚 {thickness:g} mm）。凹槽 d 可为负，先镜像再逆时针旋转。");
        cutGrid.MinHeight = 96;
        cutGrid.MaxHeight = 190;
        cutRows.CollectionChanged += (_, _) => QueuePreview();
        cutGrid.CellEditEnding += (_, _) => QueuePreview();
        cutGrid.CurrentCellChanged += (_, _) => QueuePreview();
        pane.Children.Add(new Expander { Header = "异形切 / 切口", IsExpanded = true, Content = cutPanel, Margin = new(0, 2, 0, 4) });
        tabs.Items.Add(new TabItem { Header = CustomMachining.FaceName(face), Content = PreviewAndEditor(preview, pane) });
    }

    FrameworkElement HoleEditor(MachiningFace face, CustomMachining current)
    {
        var rows = holes[face] = new((current.Holes ?? []).Where(x => x.Face == face).Select(HoleRow.From));
        var groups = new ComboBox { MinWidth = 105, Margin = new(0, 0, 8, 0) };
        var form = new StackPanel();
        var pane = new StackPanel { Margin = new(6, 2, 6, 5) };
        var toolbar = new WrapPanel { Margin = new(0, 0, 0, 4) };
        pane.Children.Add(toolbar);
        pane.Children.Add(form);
        toolbar.Children.Add(groups);
        void SelectGroup(int index)
        {
            groups.ItemsSource = Enumerable.Range(1, rows.Count).Select(i => $"孔组 {i}").ToArray();
            groups.SelectedIndex = index;
            groups.IsEnabled = rows.Count > 0;
            QueuePreview();
        }
        toolbar.Children.Add(Button("添加孔组", () =>
        {
            var plan = ReadRollerPlanOrStandard();
            var (width, height, _) = plan.Size(face);
            rows.Add(new HoleRow { Vertical = F(height / 2), Horizontal = plan.RollerCenters.Length >= 2 ? "" : F(width / 2) });
            SelectGroup(rows.Count - 1);
        }));
        var remove = Button("删除孔组", () =>
        {
            if (groups.SelectedIndex < 0) return;
            int index = groups.SelectedIndex;
            rows.RemoveAt(index);
            SelectGroup(Math.Min(index, rows.Count - 1));
        });
        toolbar.Children.Add(remove);
        groups.SelectionChanged += (_, _) =>
        {
            int index = groups.SelectedIndex;
            form.Children.Clear();
            remove.IsEnabled = index >= 0;
            if (index < 0) return;
            var selected = rows[index];
            var kind = new ComboBox { ItemsSource = CustomMachining.HoleNames, SelectedItem = selected.Kind };
            form.Children.Add(Field("孔型", kind));
            AddInput("水平位置 / 间距（mm）", selected.Horizontal, v => selected.Horizontal = v);
            form.Children[form.Children.Count - 1].SetValue(FrameworkElement.ToolTipProperty, "留空按辊孔中点排布。65,150,130 表示首孔离左端 65，后两段中心距为 150、130。可用 150*3 重复间距。");
            AddInput("通孔直径（mm）", selected.Diameters, v => selected.Diameters = v);
            form.Children[form.Children.Count - 1].SetValue(FrameworkElement.ToolTipProperty, "填写 8,10,8 对应三个孔径。8*3 表示连续三个 Ø8。只填一个值时，各孔用同一直径。");
            AddInput("竖向位置 / 间距（mm）", selected.Vertical, v => selected.Vertical = v);
            form.Children[form.Children.Count - 1].SetValue(FrameworkElement.ToolTipProperty, "20,30,45 表示首排离下边 20，后两段中心距为 30、45；支持 20,30*2。");
            var pocket = AddInput("沉孔直径 / 长×宽（mm）", selected.PocketSize, v => selected.PocketSize = v);
            pocket.ToolTip = "圆沉孔填直径；方沉孔填 30 或 30*20，第一项为横向、第二项为竖向尺寸。";
            var depth = AddInput("沉孔深度（mm）", selected.Depth, v => selected.Depth = v);
            var radius = AddInput("方孔四角圆角 R（mm）", selected.Radius, v => selected.Radius = v);
            void UpdatePocketFields()
            {
                bool hasPocket = kind.SelectedIndex > 0;
                pocket.Visibility = depth.Visibility = hasPocket ? Visibility.Visible : Visibility.Collapsed;
                radius.Visibility = kind.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            }
            kind.SelectionChanged += (_, _) =>
            {
                selected.Kind = (string)kind.SelectedItem;
                UpdatePocketFields();
                QueuePreview();
            };
            UpdatePocketFields();
        };
        SelectGroup(rows.Count == 0 ? -1 : 0);
        remove.IsEnabled = rows.Count > 0;
        return pane;

        FrameworkElement AddInput(string label, string value, Action<string> set)
        {
            var input = new TextBox { Text = value };
            input.TextChanged += (_, _) => { set(input.Text); QueuePreview(); };
            var field = Field(label, input);
            form.Children.Add(field);
            return field;
        }
    }

    static Grid PreviewAndEditor(FrameworkElement preview, FrameworkElement editor)
    {
        var layout = new Grid { Margin = new(7, 6, 7, 0) };
        layout.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new() { Width = new GridLength(0) });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var scroll = new ScrollViewer
        {
            Content = editor, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new(0, 0, 6, 0)
        };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(preview);
        layout.Children.Add(scroll);
        bool wide = false;
        layout.SizeChanged += (_, e) =>
        {
            bool useColumns = e.NewSize.Width >= 790;
            if (wide == useColumns) return;
            wide = useColumns;
            layout.ColumnDefinitions[0].Width = new GridLength(wide ? 330 : 1, wide ? GridUnitType.Pixel : GridUnitType.Star);
            layout.ColumnDefinitions[1].Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            layout.RowDefinitions[0].Height = wide ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            layout.RowDefinitions[1].Height = wide ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(scroll, wide ? 1 : 0);
            Grid.SetRow(scroll, wide ? 0 : 1);
            preview.Margin = wide ? new(0, 0, 9, 0) : new(0, 0, 0, 5);
        };
        preview.Margin = new(0, 0, 0, 5);
        return layout;
    }

    static FrameworkElement Field(string label, Control input)
    {
        var panel = new Grid { Margin = new(0, 2, 0, 2) };
        panel.ColumnDefinitions.Add(new() { Width = new GridLength(182) });
        panel.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        input.MinHeight = 27;
        AutomationProperties.SetName(input, label);
        Grid.SetColumn(input, 1);
        panel.Children.Add(input);
        return panel;
    }

    static TextBlock SectionTitle(string label) => new()
    {
        Text = label, FontWeight = FontWeights.SemiBold, Margin = new(0, 8, 0, 8)
    };

    static TextBlock Hint(string text) => Hint(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });

    static TextBlock Hint(TextBlock text)
    {
        text.Margin = new(0, 2, 0, 5);
        text.SetResourceReference(TextBlock.ForegroundProperty, "DesktopSecondaryBrush");
        return text;
    }

    static FrameworkElement PreviewPanel(Schematic sketch, TextBlock caption)
    {
        var content = new StackPanel();
        var title = DesktopChrome.Heading("加工预览（示意图）", 16);
        title.Margin = new(0, 0, 0, 4);
        content.Children.Add(title);
        sketch.Height = 112;
        var drawing = DesktopChrome.Surface(sketch, "DesktopDrawingBackground");
        drawing.ClipToBounds = true;
        content.Children.Add(drawing);
        content.Children.Add(caption);
        var panel = DesktopChrome.Surface(content);
        panel.Padding = new(8);
        panel.VerticalAlignment = VerticalAlignment.Top;
        return panel;
    }

    DataGrid NewGrid(System.Collections.IEnumerable source)
    {
        var grid = new DataGrid
        {
            ItemsSource = source, AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
            CanUserReorderColumns = false, CanUserSortColumns = false, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, AlternationCount = 2,
            HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single,
            RowHeight = 28, ColumnHeaderHeight = 28, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        grid.SetResourceReference(Control.BackgroundProperty, "DesktopSurfaceBrush");
        grid.SetResourceReference(Control.ForegroundProperty, "DesktopTextBrush");
        grid.SetResourceReference(Control.BorderBrushProperty, "DesktopBorderBrush");
        grid.SetResourceReference(DataGrid.RowBackgroundProperty, "DesktopSurfaceBrush");
        grid.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty, "DesktopRowAlternateBrush");
        grid.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, "GridCellBorderBrush");
        if (Owner is MainWindow main && main.FindName("grid") is DataGrid sourceGrid)
        {
            grid.CellStyle = sourceGrid.CellStyle;
            grid.RowStyle = sourceGrid.RowStyle;
            var header = new Style(typeof(DataGridColumnHeader));
            header.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            header.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            header.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("DesktopHeaderBrush")));
            header.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("DesktopTextBrush")));
            header.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("GridCellBorderBrush")));
            grid.ColumnHeaderStyle = header;
        }
        DesktopChrome.EnableShiftWheel(grid);
        grids.Add(grid);
        return grid;
    }

    static FrameworkElement Section(DataGrid grid, string addText, Action add, Action remove, string hint)
    {
        var layout = new DockPanel { Margin = new(6, 2, 6, 5) };
        var toolbar = new WrapPanel { Margin = new(0, 0, 0, 4) };
        toolbar.Children.Add(Button(addText, add));
        toolbar.Children.Add(Button("删除选中", remove));
        DockPanel.SetDock(toolbar, Dock.Top);
        layout.Children.Add(toolbar);
        var text = new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 4) };
        DockPanel.SetDock(text, Dock.Top);
        layout.Children.Add(text);
        layout.Children.Add(grid);
        return layout;
    }

    static Button Button(string title, Action action)
    {
        var button = DesktopChrome.Button(title);
        button.MinWidth = 74;
        button.Margin = new(0, 0, 6, 0);
        button.Click += (_, _) => action();
        return button;
    }

    static void TextColumn(DataGrid grid, string title, string field, double width, bool readOnly = false) =>
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = title, Binding = new Binding(field) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            Width = width, IsReadOnly = readOnly, EditingElementStyle = MainWindow.CreateCellEditorStyle()
        });

    void ChoiceColumn(DataGrid grid, string title, string field, string[] choices, double width)
    {
        // Always render a real ComboBox: no preliminary DataGrid edit click.
        var combo = new FrameworkElementFactory(typeof(ComboBox));
        combo.SetValue(ItemsControl.ItemsSourceProperty, choices);
        combo.SetBinding(Selector.SelectedItemProperty, new Binding(field) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        combo.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 1, 2, 1));
        combo.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
        combo.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => QueuePreview()));
        grid.Columns.Add(new DataGridTemplateColumn { Header = title, CellTemplate = new DataTemplate { VisualTree = combo }, Width = width });
    }

    sealed class MirrorLabel : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? "已镜像" : "镜像";
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    sealed class Schematic : FrameworkElement
    {
        static readonly DependencyProperty InkProperty = BrushProperty("Ink");
        static readonly DependencyProperty AccentProperty = BrushProperty("Accent");
        static readonly DependencyProperty FillProperty = BrushProperty("Fill");

        static DependencyProperty BrushProperty(string name) => DependencyProperty.Register(name, typeof(Brush),
            typeof(Schematic), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

        public Schematic()
        {
            SetResourceReference(InkProperty, "TabUnselectedForegroundBrush");
            SetResourceReference(AccentProperty, "TabIndicatorBrush");
            SetResourceReference(FillProperty, "TabSelectedBackgroundBrush");
        }

        public double FaceWidth { get; set; } = 1;
        public double FaceHeight { get; set; } = 1;
        public MachiningFace Face { get; set; }
        public (double X, double Offset, double Radius)[] Rollers { get; set; } = [];
        public RollerStep? Step { get; set; }
        public List<Point2[]> Cuts { get; } = [];
        public List<(string Label, Point2 A, Point2 B)> CutLabels { get; } = [];
        public List<(HoleArray Hole, DrillPoint Point)> Holes { get; } = [];

        protected override void OnRender(DrawingContext context)
        {
            if (ActualWidth <= 52 || ActualHeight <= 42) return;
            double left = Face == MachiningFace.Left ? 0 : Math.Min(0, Rollers.FirstOrDefault().X);
            double right = Face == MachiningFace.Left ? FaceWidth : Math.Max(FaceWidth, Rollers.LastOrDefault().X);
            double top = Face == MachiningFace.Front ? FaceHeight + Math.Max(0, Rollers.Select(hole => hole.Offset).DefaultIfEmpty().Max()) : FaceHeight;
            double scale = Math.Min((ActualWidth - 52) / (right - left), (ActualHeight - 42) / top);
            double x = (ActualWidth - (right + left) * scale) / 2;
            double y = (ActualHeight + top * scale) / 2;
            Point Local(double left, double bottom) => new(x + left * scale, y - bottom * scale);
            var neutral = new Pen((Brush)GetValue(InkProperty), 1);
            var accent = new Pen((Brush)GetValue(AccentProperty), 1.2);
            var fill = (Brush)GetValue(FillProperty);
            var box = new Rect(Local(0, FaceHeight), Local(FaceWidth, 0));
            context.DrawRectangle(null, neutral, box);
            context.PushClip(new RectangleGeometry(box));
            foreach (var (center, offset, radius) in Rollers)
            {
                if (Face == MachiningFace.Front)
                {
                    var origin = Local(center, FaceHeight + offset);
                    if (Step is { } step)
                        context.DrawEllipse(fill, accent, origin, step.Diameter * scale / 2, step.Diameter * scale / 2);
                    context.DrawEllipse(fill, neutral, origin, radius * scale, radius * scale);
                }
                else if (Face == MachiningFace.Top)
                {
                    void Opening(double r, double start, double end, Pen pen)
                    {
                        if (Math.Abs(offset) >= r) return;
                        double half = Math.Sqrt(r * r - offset * offset);
                        context.DrawRectangle(fill, pen, new Rect(Local(center - half, end), Local(center + half, start)));
                    }
                    if (Step is { } step)
                    {
                        double split = step.FromBack ? FaceHeight - step.Depth : step.Depth;
                        Opening(step.Diameter / 2, step.FromBack ? split : 0, step.FromBack ? FaceHeight : split, accent);
                        Opening(radius, step.FromBack ? 0 : split, step.FromBack ? split : FaceHeight, neutral);
                    }
                    else Opening(radius, 0, FaceHeight, neutral);
                }
            }
            foreach (var points in Cuts)
            {
                var shape = new StreamGeometry();
                using (var path = shape.Open())
                {
                    path.BeginFigure(Local(points[0].X, points[0].Y), true, true);
                    path.PolyLineTo(points.Skip(1).Select(p => Local(p.X, p.Y)).ToArray(), true, false);
                }
                context.DrawGeometry(fill, accent, shape);
            }
            foreach (var (hole, point) in Holes)
            {
                var center = Local(point.Center.X, point.Center.Y);
                double r = point.Diameter * scale / 2, outer = hole.PocketSize * scale / 2;
                if (hole.Kind == HoleKind.RoundCounterbore) context.DrawEllipse(null, accent, center, outer, outer);
                if (hole.Kind == HoleKind.SquareCounterbore)
                    context.DrawRoundedRectangle(null, accent, new Rect(center.X - outer, center.Y - hole.EffectivePocketHeight * scale / 2, outer * 2, hole.EffectivePocketHeight * scale),
                        hole.Radius * scale, hole.Radius * scale);
                context.DrawEllipse(null, accent, center, r, r);
                context.DrawLine(accent, new(center.X - 2, center.Y), new(center.X + 2, center.Y));
                context.DrawLine(accent, new(center.X, center.Y - 2), new(center.X, center.Y + 2));
            }
            context.Pop();
            foreach (var (label, a, b) in CutLabels)
            {
                var p = Local(a.X, a.Y);
                var q = Local(b.X, b.Y);
                if ((q-p).Length < .01) continue;
                bool horizontal = Math.Abs(p.Y-q.Y) < .01;
                Vector offset = horizontal ? new(0, -10) : new(-12, 0);
                var p1 = p+offset; var q1 = q+offset;
                context.DrawLine(accent, p, p1);
                context.DrawLine(accent, q, q1);
                context.DrawLine(accent, p1, q1);
                var text = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 12, neutral.Brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                var center = new Point((p1.X+q1.X)/2, (p1.Y+q1.Y)/2);
                context.DrawText(text, new Point(center.X-text.Width/2, center.Y-text.Height-2));
            }
            if (Face == MachiningFace.Front)
                foreach (var (center, offset, _) in Rollers)
                {
                    Point mark = Local(center, FaceHeight + offset);
                    context.DrawLine(neutral, new(mark.X - 3, mark.Y), new(mark.X + 3, mark.Y));
                    context.DrawLine(neutral, new(mark.X, mark.Y - 3), new(mark.X, mark.Y + 3));
                }
        }
    }

    CustomMachining ReadRollers()
    {
        double?[]? chain = string.IsNullOrWhiteSpace(rollerChain.Text) ? null : MachiningList.ReadChain(rollerChain.Text);
        double[]? diameters = string.IsNullOrWhiteSpace(rollerDiameters.Text) ? null : Numbers(rollerDiameters.Text, "辊孔直径");
        double[]? offsets = string.IsNullOrWhiteSpace(rollerOffsets.Text) ? null : Numbers(rollerOffsets.Text, "辊孔圆心上下偏移");
        bool unchangedLegacy = chain != null && legacyRollerDistances != null && chain.SequenceEqual(legacyRollerDistances);
        RollerStep? step = null;
        if (!string.IsNullOrWhiteSpace(stepDiameter.Text) || !string.IsNullOrWhiteSpace(stepDepth.Text))
            step = new RollerStep(Number(stepDiameter.Text, "大径"), Number(stepDepth.Text, "大径深度"), stepSide.SelectedIndex == 1);
        return new CustomMachining(Step: step, RollerDistances: unchangedLegacy ? legacyRollerDistances : null,
            RollerDiameters: diameters, RollerChain: unchangedLegacy ? null : chain, RollerOffsets: offsets);
    }

    MachiningPlan ReadRollerPlanOrStandard()
    {
        try { return new MachiningPlan(row with { Machining = ReadRollers() }); }
        catch (InvalidDataException) { return standard; }
    }

    void QueuePreview()
    {
        if (updateQueued) return;
        updateQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            updateQueued = false;
            RefreshPreview();
        }));
    }

    void RefreshPreview()
    {
        MachiningPlan plan;
        string? rollerError = null;
        try { plan = new MachiningPlan(row with { Machining = ReadRollers() }); }
        catch (InvalidDataException ex)
        {
            plan = standard;
            rollerError = ex.Message;
        }
        rollerSummary.Text = rollerError == null
            ? $"基体长度 {Display(plan.Length)} mm    辊孔数 {Display(plan.CountForTemplate)}    左端距 {Display(plan.Distances[0])} mm    右端距 {Display(plan.Distances[^1])} mm"
            : $"辊孔参数待修正，示意图显示标准基体。{rollerError}";
        if (rollerError == null && plan.Step is { } step)
            rollerSummary.Text += $"    {step.Side} Φ{Display(step.Diameter)} 深 {Display(step.Depth)}，另一侧留 {Display(plan.Width - step.Depth)} mm";
        var rollers = plan.RollerCenters.Select((x, i) => (x, plan.RollerOffsets[i], plan.RollerDiameters[i] / 2)).ToArray();
        UpdateSketch(rollerPreview, MachiningFace.Front);
        foreach (var (face, preview) in previews) UpdateSketch(preview, face);

        foreach (var summary in defaultPositions.Values)
        {
            try
            {
                var chain = plan.DefaultDrillChain();
                double right = plan.Length - chain.Sum();
                summary.Text = $"自动孔位（mm）  水平参数 {string.Join(", ", chain.Select(Display))}    尾孔至右端 {Display(right)}";
            }
            catch (InvalidDataException) { summary.Text = "辊孔不足两个，请手填打孔的水平位置。"; }
        }

        void UpdateSketch(Schematic sketch, MachiningFace face)
        {
            (sketch.FaceWidth, sketch.FaceHeight, _) = plan.Size(face);
            sketch.Face = face;
            sketch.Step = plan.Step;
            sketch.Rollers = rollers;
            sketch.Cuts.Clear();
            sketch.CutLabels.Clear();
            sketch.Holes.Clear();
            if (sketch != rollerPreview)
            {
                string? error = rollerError;
                foreach (var cut in cuts[face])
                {
                    try
                    {
                        var profile = cut.Read();
                        sketch.Cuts.Add(MachiningPlan.CutPolygon(sketch.FaceWidth, sketch.FaceHeight, profile));
                        sketch.CutLabels.AddRange(MachiningPlan.CutDimensions(sketch.FaceWidth, sketch.FaceHeight, profile));
                    }
                    catch (InvalidDataException ex) { error ??= ex.Message; }
                }
                if (holes.TryGetValue(face, out var groups))
                    for (int i = 0; i < groups.Count; i++)
                    {
                        try
                        {
                            var hole = groups[i].Read(face);
                            var groupPlan = new MachiningPlan(row with { Machining = ReadRollers() with { Holes = [hole] } });
                            sketch.Holes.AddRange(groupPlan.DrillPoints(hole).Select(point => (hole, point)));
                        }
                        catch (InvalidDataException ex) { error ??= $"孔组 {i + 1}：{ex.Message}"; }
                    }
                var notice = previewNotices[face];
                notice.Text = error == null ? "" : $"部分参数待修正。{error}";
                notice.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
            }
            sketch.InvalidateVisual();
        }
    }

    static double[] Numbers(string input, string label) => MachiningList.Read(input, label);
    static string Join(IEnumerable<double> values) => MachiningList.Display(values.Select(value => (double?)value));
    static string Display(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    void Save()
    {
        foreach (var grid in grids)
        {
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);
        }
        try
        {
            var value = ReadRollers() with
            {
                Cuts = cuts.SelectMany(x => x.Value.Select(cut => new FaceCut(x.Key, cut.Read()))).ToArray(),
                Holes = holes.SelectMany(x => x.Value.Select(hole => hole.Read(x.Key))).ToArray()
            };
            _ = new MachiningPlan(row with { Machining = value });
            ValueOnSave = value;
            DialogResult = true;
        }
        catch (InvalidDataException ex) { message.Text = ex.Message; }
    }

    static string F(double value) => value.ToString("G", CultureInfo.InvariantCulture);
    static string Value(double value) => value == 0 ? "" : F(value);
    static double Number(string text, string label) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? value : throw new InvalidDataException($"{label} 请输入有效数字。");
    static int Integer(string text, string label) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : throw new InvalidDataException($"{label} 请输入整数。");
}
