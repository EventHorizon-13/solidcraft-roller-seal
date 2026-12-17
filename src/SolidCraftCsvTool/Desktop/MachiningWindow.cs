using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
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
    public sealed class CutRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        void Set(ref string field, string value, [CallerMemberName] string? name = null)
        {
            if (field == value) return;
            field = value;
            PropertyChanged?.Invoke(this, new(name));
        }

        public string Kind { get; set => Set(ref field, value); } = CustomMachining.CutNames[0];
        public string A { get; set => Set(ref field, value); } = "";
        public string B { get; set => Set(ref field, value); } = "";
        public string C { get; set => Set(ref field, value); } = "";
        public string D { get; set => Set(ref field, value); } = "";
        public string Rotation { get; set; } = "0";
        public bool Mirror { get; set; }
        public string Depth { get; set => Set(ref field, value); } = "";
        public string Start { get; set; } = "本侧";

        public CutKind Type => (CutKind)Array.IndexOf(CustomMachining.CutNames, Kind);

        internal CutGuide Guide((double U, double V, double Thickness) size) =>
            CutGuide.Create(size, Type, Integer(Rotation, "旋转角度"), Mirror, A, B, C, D, Depth);

        public ProfileCut Read()
        {
            var kind = Type;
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
    sealed record CutEditor(DataGrid Grid, TextBlock Description, TextBlock Limits, TextBlock Status, Button Fill);
    readonly Dictionary<MachiningFace, CutEditor> cutEditors = [];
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
        tabs.Items.Add(new TabItem { Header = "非标辊孔", Content = PreviewAndEditor(rollerPreview, Hint(rollerSummary), pane) });
    }

    void AddFace(MachiningFace face, CustomMachining current)
    {
        var cutRows = cuts[face] = new((current.Cuts ?? []).Where(x => x.Face == face).Select(x => CutRow.From(x.Profile)));
        var cutGrid = NewGrid(cutRows);
        ChoiceColumn(cutGrid, "切口类型", nameof(CutRow.Kind), CustomMachining.CutNames, 116);
        foreach (char key in "abcd") cutGrid.Columns.Add(new DimensionColumn(key));
        cutGrid.BeginningEdit += (_, e) =>
        {
            if (e.Row.Item is CutRow row && e.Column is DimensionColumn dimension &&
                !CutGuide.Required(row.Type).Contains(dimension.Key)) e.Cancel = true;
        };
        TextColumn(cutGrid, "切深", nameof(CutRow.Depth), 70);
        ChoiceColumn(cutGrid, "起切面", nameof(CutRow.Start), ["本侧", "对侧"], 72);
        var rotate = new FrameworkElementFactory(typeof(Button));
        rotate.SetBinding(ContentControl.ContentProperty, new Binding(nameof(CutRow.Rotation)));
        rotate.SetValue(ContentControl.ContentStringFormatProperty, "↻ {0}°");
        rotate.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 1, 2, 1));
        rotate.SetValue(Control.PaddingProperty, new Thickness(6, 2, 6, 2));
        rotate.SetValue(FrameworkElement.MinHeightProperty, 0d);
        rotate.SetValue(FrameworkElement.ToolTipProperty, "每次逆时针旋转 90°");
        rotate.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Button button && button.DataContext is CutRow cut)
            {
                cutGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                cutGrid.SelectedItem = cut;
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
                cutGrid.SelectedItem = cut;
                cut.Mirror = !cut.Mirror;
                button.GetBindingExpression(ContentControl.ContentProperty)?.UpdateTarget();
                QueuePreview();
            }
        }));
        cutGrid.Columns.Add(new DataGridTemplateColumn { Header = "镜像", CellTemplate = new DataTemplate { VisualTree = mirror }, Width = 72 });
        var pane = new StackPanel();
        var sketch = previews[face] = new Schematic();
        var notice = previewNotices[face] = new TextBlock { TextWrapping = TextWrapping.Wrap };
        if (face != MachiningFace.Left)
        {
            var summary = defaultPositions[face] = new TextBlock { TextWrapping = TextWrapping.Wrap };
            pane.Children.Add(Hint(summary));
            pane.Children.Add(new Expander { Header = "打孔 / 孔组", IsExpanded = true, Content = HoleEditor(face, current), Margin = new(0, 2, 0, 4) });
        }

        var description = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 2) };
        var limits = Hint("");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new(0, 2, 0, 4) };
        var fill = Button("填入建议值", () =>
        {
            if (!cutGrid.CommitEdit(DataGridEditingUnit.Cell, true) || cutGrid.SelectedItem is not CutRow cut) return;
            // Re-evaluate at click time, in case a queued preview or a changed row is stale.
            try
            {
                var plan = new MachiningPlan(row with { Machining = ReadRollers() });
                var guide = cut.Guide(plan.Size(face));
                if (!guide.CanFill) return;
                if (guide.Missing.Contains('a')) cut.A = F(guide.Profile.A);
                if (guide.Missing.Contains('b')) cut.B = F(guide.Profile.B);
                if (guide.Missing.Contains('c')) cut.C = F(guide.Profile.C);
                if (guide.Missing.Contains('d')) cut.D = F(guide.Profile.D);
                message.Text = "";
                RefreshPreview();
            }
            catch (InvalidDataException ex) { message.Text = ex.Message; }
        });
        fill.ToolTip = "只填写当前行缺少的必填尺寸，不覆盖已有值。请核实后再确定。";
        cutEditors.Add(face, new(cutGrid, description, limits, status, fill));
        var help = new StackPanel();
        help.Children.Add(description);
        help.Children.Add(limits);
        help.Children.Add(status);
        var cutPanel = Section(cutGrid, "添加切口",
            () =>
            {
                var (width, height, _) = ReadRollerPlanOrStandard().Size(face);
                var cut = new CutRow { A = F(width * .15), B = F(height * .2) };
                cutRows.Add(cut);
                cutGrid.SelectedItem = cut;
                cutGrid.ScrollIntoView(cut);
            },
            () =>
            {
                int index = cutGrid.SelectedIndex;
                if (index < 0) return;
                cutRows.RemoveAt(index);
                cutGrid.SelectedIndex = Math.Min(index, cutRows.Count - 1);
            },
            fill, help);
        cutGrid.MinHeight = 96;
        cutGrid.MaxHeight = 190;
        // Observe the actual bound value, not the TextBox before it updates the row.
        void Changed(object? sender, PropertyChangedEventArgs args)
        {
            message.Text = "";
            QueuePreview();
        }
        foreach (var cut in cutRows) cut.PropertyChanged += Changed;
        cutRows.CollectionChanged += (_, change) =>
        {
            if (change.OldItems != null) foreach (CutRow cut in change.OldItems) cut.PropertyChanged -= Changed;
            if (change.NewItems != null) foreach (CutRow cut in change.NewItems) cut.PropertyChanged += Changed;
            message.Text = "";
            QueuePreview();
        };
        cutGrid.CellEditEnding += (_, _) => QueuePreview();
        cutGrid.CurrentCellChanged += (_, _) => QueuePreview();
        cutGrid.SelectionChanged += (_, _) => QueuePreview();
        if (cutRows.Count > 0) cutGrid.SelectedIndex = 0;
        pane.Children.Add(new Expander { Header = "异形切 / 切口", IsExpanded = true, Content = cutPanel, Margin = new(0, 2, 0, 4) });
        tabs.Items.Add(new TabItem { Header = CustomMachining.FaceName(face), Content = PreviewAndEditor(sketch, Hint(notice), pane) });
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

    static Grid PreviewAndEditor(Schematic sketch, TextBlock caption, FrameworkElement editor)
    {
        var expand = DesktopChrome.Button("放大预览");
        expand.MinHeight = 24;
        expand.Padding = new(8, 1, 8, 1);
        var preview = PreviewPanel(sketch, caption, expand);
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
        bool expanded = false;
        void ArrangePanels()
        {
            bool wide = layout.ActualWidth >= 790;
            layout.ColumnDefinitions[0].Width = new GridLength(wide && !expanded ? .42 : 1, GridUnitType.Star);
            layout.ColumnDefinitions[1].Width = wide && !expanded ? new GridLength(.58, GridUnitType.Star) : new GridLength(0);
            // At minimum size keep both the drawing and a scrollable editor
            // usable, even while the footer shows a wrapped validation message.
            layout.RowDefinitions[0].MinHeight = wide || expanded ? 0 : Math.Clamp(layout.ActualHeight - 72, 0, 158);
            layout.RowDefinitions[0].Height = new GridLength(wide || expanded ? 1 : .47, GridUnitType.Star);
            layout.RowDefinitions[1].Height = wide || expanded ? new GridLength(0) : new GridLength(.53, GridUnitType.Star);
            Grid.SetColumn(scroll, wide ? 1 : 0);
            Grid.SetRow(scroll, wide ? 0 : 1);
            scroll.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
            preview.Margin = expanded ? new(0) : wide ? new(0, 0, 9, 0) : new(0, 0, 0, 5);
            expand.Content = expanded ? "返回编辑" : "放大预览";
        }
        expand.Click += (_, _) => { expanded = !expanded; ArrangePanels(); };
        layout.SizeChanged += (_, _) => ArrangePanels();
        ArrangePanels();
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

    static FrameworkElement PreviewPanel(Schematic sketch, TextBlock caption, Button expand)
    {
        var content = new DockPanel();
        var header = new DockPanel { Margin = new(0, 0, 0, 4) };
        DockPanel.SetDock(expand, Dock.Right);
        header.Children.Add(expand);
        var title = DesktopChrome.Heading("加工预览（示意图）", 16);
        title.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(title);
        DockPanel.SetDock(header, Dock.Top);
        content.Children.Add(header);
        DockPanel.SetDock(caption, Dock.Bottom);
        content.Children.Add(caption);
        AutomationProperties.SetName(sketch, "加工预览");
        var drawing = DesktopChrome.Surface(sketch, "DesktopDrawingBackground");
        drawing.ClipToBounds = true;
        content.Children.Add(drawing);
        var panel = DesktopChrome.Surface(content);
        panel.Padding = new(8);
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        caption.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(TextBlock.Text)) { Source = caption });
        panel.SizeChanged += (_, e) => caption.MaxHeight = Math.Max(0, e.NewSize.Height - 126);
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

    static FrameworkElement Section(DataGrid grid, string addText, Action add, Action remove, Button fill, FrameworkElement help)
    {
        var layout = new DockPanel { Margin = new(6, 2, 6, 5) };
        var toolbar = new WrapPanel { Margin = new(0, 0, 0, 4) };
        toolbar.Children.Add(Button(addText, add));
        toolbar.Children.Add(Button("删除选中", remove));
        toolbar.Children.Add(fill);
        DockPanel.SetDock(toolbar, Dock.Top);
        layout.Children.Add(toolbar);
        DockPanel.SetDock(help, Dock.Bottom);
        layout.Children.Add(help);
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

    // The display-only placeholder is never part of the editable value or saved data.
    sealed class DimensionColumn : DataGridTextColumn, IMultiValueConverter
    {
        public char Key { get; }
        public DimensionColumn(char key)
        {
            Key = key;
            Header = key.ToString();
            Width = 60;
            Binding = new Binding(char.ToUpperInvariant(key).ToString()) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged };
            EditingElementStyle = MainWindow.CreateCellEditorStyle();
        }

        protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
        {
            var text = (TextBlock)base.GenerateElement(cell, dataItem);
            var display = new MultiBinding { Converter = this, Mode = BindingMode.OneWay };
            display.Bindings.Add(new Binding(nameof(CutRow.Kind)));
            display.Bindings.Add(new Binding(char.ToUpperInvariant(Key).ToString()));
            text.SetBinding(TextBlock.TextProperty, display);
            return text;
        }

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values[0] is not string kind || values[1] is not string value) return "";
            if (!CutGuide.Required((CutKind)Array.IndexOf(CustomMachining.CutNames, kind)).Contains(Key)) return "—";
            return string.IsNullOrWhiteSpace(value) ? "待填" : value;
        }
        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    void ChoiceColumn(DataGrid grid, string title, string field, string[] choices, double width)
    {
        // Always render a real ComboBox: no preliminary DataGrid edit click.
        var combo = new FrameworkElementFactory(typeof(ComboBox));
        combo.SetValue(ItemsControl.ItemsSourceProperty, choices);
        combo.SetBinding(Selector.SelectedItemProperty, new Binding(field) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        combo.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 1, 2, 1));
        combo.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
        combo.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((sender, _) =>
        {
            if (sender is ComboBox { DataContext: CutRow cut } picker && (picker.IsKeyboardFocusWithin || picker.IsDropDownOpen))
                grid.SelectedItem = cut;
            QueuePreview();
        }));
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
        static readonly DependencyProperty PaperProperty = BrushProperty("Paper");
        static readonly DependencyProperty DimensionProperty = BrushProperty("Dimension");
        static readonly DependencyProperty AccentProperty = BrushProperty("Accent");
        static readonly DependencyProperty FillProperty = BrushProperty("Fill");

        static DependencyProperty BrushProperty(string name) => DependencyProperty.Register(name, typeof(Brush),
            typeof(Schematic), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

        public Schematic()
        {
            SetResourceReference(InkProperty, "DesktopDrawingInk");
            SetResourceReference(PaperProperty, "DesktopDrawingBackground");
            SetResourceReference(DimensionProperty, "DesktopDrawingDimensions");
            SetResourceReference(AccentProperty, "TabIndicatorBrush");
            SetResourceReference(FillProperty, "TabSelectedBackgroundBrush");
        }

        public double FaceWidth { get; set; } = 1;
        public double FaceHeight { get; set; } = 1;
        public MachiningFace Face { get; set; }
        public (double X, double Offset, double Radius)[] Rollers { get; set; } = [];
        public RollerStep? Step { get; set; }
        public List<Point2[]> Cuts { get; } = [];
        public CutGuide? Guide { get; set; }
        public List<(HoleArray Hole, DrillPoint Point)> Holes { get; } = [];

        protected override void OnRender(DrawingContext context)
        {
            if (ActualWidth <= 52 || ActualHeight <= 42) return;
            double left = Face == MachiningFace.Left ? 0 : Math.Min(0, Rollers.FirstOrDefault().X);
            double right = Face == MachiningFace.Left ? FaceWidth : Math.Max(FaceWidth, Rollers.LastOrDefault().X);
            double top = Face == MachiningFace.Front ? FaceHeight + Math.Max(0, Rollers.Select(hole => hole.Offset).DefaultIfEmpty().Max()) : FaceHeight;
            double padX = Guide == null ? 15 : Math.Min(48, ActualWidth * .23);
            double padY = Guide == null ? 14 : Math.Min(35, ActualHeight * .30);
            double scale = Math.Min((ActualWidth - 2 * padX) / (right - left), (ActualHeight - 2 * padY) / top);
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
            void DrawProfile(Point2[] points, Pen outline)
            {
                var shape = new StreamGeometry();
                using (var path = shape.Open())
                {
                    path.BeginFigure(Local(points[0].X, points[0].Y), true, true);
                    path.PolyLineTo(points.Skip(1).Select(p => Local(p.X, p.Y)).ToArray(), true, false);
                }
                context.DrawGeometry(fill, outline, shape);
            }
            foreach (var points in Cuts) DrawProfile(points, neutral);
            if (Guide is { } guide)
            {
                var outline = new Pen(accent.Brush, 1.8);
                if (guide.IsExample) outline.DashStyle = DashStyles.Dash;
                DrawProfile(MachiningPlan.CutPolygon(FaceWidth, FaceHeight, guide.Profile), outline);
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
            if (Face == MachiningFace.Front)
                foreach (var (center, offset, _) in Rollers)
                {
                    Point mark = Local(center, FaceHeight + offset);
                    context.DrawLine(neutral, new(mark.X - 3, mark.Y), new(mark.X + 3, mark.Y));
                    context.DrawLine(neutral, new(mark.X, mark.Y - 3), new(mark.X, mark.Y + 3));
                }
            if (Guide is { } selected) DrawDimensions(context, selected, Local);
        }

        void DrawDimensions(DrawingContext context, CutGuide guide, Func<double, double, Point> local)
        {
            var labels = MachiningPlan.CutDimensions(FaceWidth, FaceHeight, guide.Profile);
            var bounds = Rect.Empty;
            // Limit extension lines to the selected feature rather than running
            // them across the whole face when the part is long.
            foreach (var point in labels.SelectMany(s => new[] { s.A, s.B }))
                bounds.Union(local(point.X, point.Y));

            var paper = (Brush)GetValue(PaperProperty);
            var ink = (Brush)GetValue(InkProperty);
            var line = new Pen((Brush)GetValue(DimensionProperty), 1);
            var pending = new Pen(line.Brush, 1.3) { DashStyle = DashStyles.Dash };
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double gap = ActualHeight < 90 ? 5 : 12;
            var face = new Typeface(new FontFamily(DesktopChrome.FontStack), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            FormattedText Format(string value) => new(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                face, ActualHeight < 90 ? 11 : 13, ink, dpi);
            foreach (var (key, a, b) in labels)
            {
                var p = local(a.X, a.Y);
                var q = local(b.X, b.Y);
                int side = guide.DimensionSide(key[0]);
                bool horizontal = side % 2 == 1;
                Vector outward = side switch { 0 => new(1, 0), 1 => new(0, -1), 2 => new(-1, 0), _ => new(0, 1) };
                Point Project(Point point) => horizontal
                    ? new(point.X, side == 1 ? bounds.Top - gap : bounds.Bottom + gap)
                    : new(side == 2 ? bounds.Left - gap : bounds.Right + gap, point.Y);
                var start = Project(p);
                var end = Project(q);
                bool missing = guide.Missing.Contains(key);
                context.DrawLine(line, p, start + outward * 3);
                context.DrawLine(line, q, end + outward * 3);
                context.DrawLine(missing ? pending : line, start, end);
                context.DrawEllipse(line.Brush, null, start, 1.8, 1.8);
                context.DrawEllipse(line.Brush, null, end, 1.8, 1.8);
                string value = missing ? $"{key} ?" : guide.Error != null ? key : $"{key} {F(guide.Value(key[0]))}";
                var text = Format(value);
                if (text.Width > (horizontal ? Math.Min(82, ActualWidth - 5) : 30)) text = Format(key);
                var center = start + (end - start) / 2 + outward * (4 + (horizontal ? text.Height : text.Width) / 2);
                double x = Math.Clamp(center.X - text.Width / 2, 2, ActualWidth - text.Width - 2);
                double y = Math.Clamp(center.Y - text.Height / 2, 1, ActualHeight - text.Height - 1);
                context.DrawRectangle(paper, null, new Rect(x - 1, y, text.Width + 2, text.Height));
                context.DrawText(text, new(x, y));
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
            sketch.Guide = null;
            sketch.Holes.Clear();
            if (sketch != rollerPreview)
            {
                string? error = rollerError;
                var editor = cutEditors[face];
                var size = plan.Size(face);
                var list = cuts[face];
                var active = editor.Grid.SelectedItem as CutRow ?? list.FirstOrDefault();
                bool canFill = false;
                editor.Status.Text = "";
                editor.Description.Text = active == null ? "添加切口后，选择切口类型即可查看对应的尺寸示意。" : "";
                editor.Limits.Text = $"切深留空为贯通；盲切须大于 0 且小于 {Display(size.Thickness)} mm。";
                for (int i = 0; i < list.Count; i++)
                {
                    var cut = list[i];
                    try
                    {
                        if (cut != active)
                        {
                            sketch.Cuts.Add(MachiningPlan.CutPolygon(size.U, size.V, cut.Read()));
                            continue;
                        }
                        var guide = sketch.Guide = cut.Guide(size);
                        editor.Description.Text = $"第 {i + 1} 行 · {cut.Kind}（mm）  {guide.Description}";
                        editor.Limits.Text = $"{guide.Limits}。{editor.Limits.Text}";
                        canFill = guide.CanFill && rollerError == null && editor.Grid.SelectedItem == cut;
                        if (guide.Error != null) editor.Status.Text = $"虚线仅作示意。{guide.Error}";
                        else if (guide.CanFill)
                        {
                            string values = string.Join("、", guide.Missing.Select(key => $"{key} = {F(guide.Value(key))}"));
                            editor.Status.Text = $"建议：{values} mm。仅作示意，未写入。";
                        }
                    }
                    catch (InvalidDataException ex) { error ??= $"切口 {i + 1}：{ex.Message}"; }
                }
                editor.Fill.IsEnabled = canFill;
                editor.Status.Visibility = editor.Status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                AutomationProperties.SetHelpText(sketch, $"{editor.Description.Text} {editor.Status.Text}");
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
                if (sketch.Guide is { IsExample: true } example)
                    notice.Text = (example.Error != null ? "虚线为参考轮廓，请修正尺寸。" :
                        $"虚线为示意，{string.Join("、", example.Missing.ToCharArray())} 尚未填写。") + notice.Text;
                notice.Visibility = notice.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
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
            var rollers = ReadRollers();
            var plan = new MachiningPlan(row with { Machining = rollers });
            foreach (var (face, rows) in cuts)
            for (int i = 0; i < rows.Count; i++)
            {
                var guide = rows[i].Guide(plan.Size(face));
                if (!guide.IsExample) continue;
                tabs.SelectedIndex = (int)face + 1;
                var grid = cutEditors[face].Grid;
                grid.SelectedItem = rows[i];
                grid.ScrollIntoView(rows[i]);
                grid.BringIntoView();
                string reason = guide.Error ?? $"请填写 {string.Join("、", guide.Missing.ToCharArray())}。";
                throw new InvalidDataException($"{CustomMachining.FaceName(face)}切口 {i + 1}：{reason}");
            }
            var value = rollers with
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
