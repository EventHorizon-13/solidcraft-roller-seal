using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace SolidCraftCsvTool;

internal sealed class MachiningWindow : Window
{
    sealed class DistanceRow(string label, string standard, string value, bool fixedEnd)
    {
        public string Label { get; } = label;
        public string Standard { get; } = standard;
        public string Value { get; set; } = value;
        public bool FixedEnd { get; } = fixedEnd;
    }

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
        public string U { get; set; } = "";
        public string V { get; set; } = "";
        public string Diameter { get; set; } = "";
        public string PocketSize { get; set; } = "";
        public string Depth { get; set; } = "";
        public string Radius { get; set; } = "";
        public string Columns { get; set; } = "1";
        public string Rows { get; set; } = "1";
        public string PitchU { get; set; } = "";
        public string PitchV { get; set; } = "";

        public HoleArray Read(MachiningFace face)
        {
            var kind = (HoleKind)Array.IndexOf(CustomMachining.HoleNames, Kind);
            int columns = Integer(Columns, "列数"), rows = Integer(Rows, "行数");
            return new(face, kind, Number(U, "U"), Number(V, "V"), Number(Diameter, "通孔直径"),
                kind == HoleKind.Through ? 0 : Number(PocketSize, "沉孔外尺寸"),
                kind == HoleKind.Through ? 0 : Number(Depth, "沉孔深度"),
                kind == HoleKind.SquareCounterbore && !string.IsNullOrWhiteSpace(Radius) ? Number(Radius, "圆角半径") : 0,
                columns, rows, columns > 1 ? Number(PitchU, "U 间距") : 0, rows > 1 ? Number(PitchV, "V 间距") : 0);
        }

        public static HoleRow From(HoleArray hole) => new()
        {
            Kind = CustomMachining.HoleNames[(int)hole.Kind], U = F(hole.U), V = F(hole.V), Diameter = F(hole.Diameter),
            PocketSize = Value(hole.PocketSize), Depth = Value(hole.Depth), Radius = Value(hole.Radius),
            Columns = F(hole.Columns), Rows = F(hole.Rows), PitchU = Value(hole.PitchU), PitchV = Value(hole.PitchV)
        };
    }

    readonly PreparedRow row;
    readonly MachiningPlan standard;
    readonly List<DataGrid> grids = [];
    readonly TabControl tabs = new();
    readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };
    readonly System.Collections.ObjectModel.ObservableCollection<DistanceRow> distances = [];
    readonly Dictionary<MachiningFace, System.Collections.ObjectModel.ObservableCollection<CutRow>> cuts = [];
    readonly Dictionary<MachiningFace, System.Collections.ObjectModel.ObservableCollection<HoleRow>> holes = [];
    readonly Dictionary<MachiningFace, CutOutline> outlines = [];

    public CustomMachining ValueOnSave { get; private set; } = new();

    public MachiningWindow(PreparedRow row, CustomMachining current, Window owner)
    {
        this.row = row;
        standard = new(row);
        Owner = owner;
        Title = $"非标加工 · {row.Name}";
        Width = Math.Min(1100, SystemParameters.WorkArea.Width);
        Height = Math.Min(700, SystemParameters.WorkArea.Height);
        MinWidth = 730;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = owner.FontFamily;
        FontSize = owner.FontSize;
        SetResourceReference(BackgroundProperty, "WindowBackground");

        var layout = new DockPanel { Margin = new(14) };
        Content = layout;
        var footer = new DockPanel { Margin = new(0, 8, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(actions, Dock.Right);
        footer.Children.Add(actions);
        actions.Children.Add(Button("确定", Save));
        actions.Children.Add(new Button { Content = "取消", IsCancel = true, MinWidth = 74, Padding = new(10, 4, 10, 4) });
        footer.Children.Add(message);
        layout.Children.Add(tabs);

        AddDistances(current.RollerDistances);
        foreach (var face in Enum.GetValues<MachiningFace>())
            AddFace(face, current);
        tabs.SelectionChanged += (_, e) =>
        {
            if (e.OriginalSource != tabs || tabs.SelectedIndex <= 0) return;
            UpdateCutOutlines();
        };
    }

    void AddDistances(double?[]? current)
    {
        var pane = new DockPanel { Margin = new(8) };
        var hint = new TextBlock
        {
            Text = "按从左到右的顺序填写。留空沿用标准值。启用半孔时，对应端距为 0。",
            Margin = new(0, 0, 0, 8)
        };
        DockPanel.SetDock(hint, Dock.Top);
        pane.Children.Add(hint);
        var grid = NewGrid(distances);
        TextColumn(grid, "距离段", nameof(DistanceRow.Label), 150, true);
        TextColumn(grid, "标准值 mm", nameof(DistanceRow.Standard), 120, true);
        TextColumn(grid, "自定义 mm", nameof(DistanceRow.Value), 125);
        pane.Children.Add(grid);
        for (int i = 0; i < standard.Distances.Length; i++)
        {
            bool last = i == standard.Distances.Length - 1;
            string label = i == 0 ? "左端至首孔中心" : last ? "尾孔中心至右端" : $"孔 {i} → 孔 {i + 1}";
            bool fixedEnd = i == 0 && standard.LeftHalf || last && standard.RightHalf;
            string value = current != null && i < current.Length && current[i].HasValue ? F(current[i]!.Value) : "";
            distances.Add(new(label, F(standard.Distances[i]), fixedEnd ? "" : value, fixedEnd));
        }
        int savedSegments = current?.Length ?? 0;
        if (savedSegments != 0 && savedSegments != standard.Distances.Length)
        {
            // The trailing entry is the right end distance, even when the number of holes changes.
            distances[^1].Value = standard.RightHalf || current![^1] is not double right ? "" : F(right);
            for (int i = 1; i < distances.Count - 1; i++)
                if (i >= savedSegments - 1) distances[i].Value = "";
            message.Text = "孔数或半孔设置已变化，请核对各段距离后保存。";
        }
        grid.BeginningEdit += (_, args) =>
        {
            if (args.Row.Item is DistanceRow { FixedEnd: true }) args.Cancel = true;
        };
        tabs.Items.Add(new TabItem { Header = "非标孔距", Content = pane });
    }

    void AddFace(MachiningFace face, CustomMachining current)
    {
        var cutRows = cuts[face] = new((current.Cuts ?? []).Where(x => x.Face == face).Select(x => CutRow.From(x.Profile)));
        var cutGrid = NewGrid(cutRows);
        ChoiceColumn(cutGrid, "切口类型", nameof(CutRow.Kind), CustomMachining.CutNames, 116);
        foreach (string key in new[] { "A", "B", "C", "D" }) TextColumn(cutGrid, key.ToLowerInvariant(), key, 65);
        TextColumn(cutGrid, "切深", nameof(CutRow.Depth), 70);
        ChoiceColumn(cutGrid, "起切面", nameof(CutRow.Start), ["本侧", "对侧"], 72);
        ChoiceColumn(cutGrid, "旋转", nameof(CutRow.Rotation), ["0", "90", "180", "270"], 68);
        cutGrid.Columns.Add(new DataGridCheckBoxColumn { Header = "镜像", Binding = new Binding(nameof(CutRow.Mirror)), Width = 60 });
        var (width, height, thickness) = standard.Size(face);
        var outline = outlines[face] = new CutOutline(width, height, cutRows);
        var cutPanel = Section(cutGrid, "添加切口",
            () =>
            {
                var (u, v) = (outline.FaceWidth, outline.FaceHeight);
                var row = new CutRow { A = F(u * .15), B = F(v * .2) };
                cutRows.Add(row);
                cutGrid.SelectedItem = row;
                cutGrid.ScrollIntoView(row);
            },
            () => { if (cutGrid.SelectedItem is CutRow cut) cutRows.Remove(cut); },
            $"切深留空为贯通（基体厚 {thickness:g} mm）。凹槽 d 可为负，先镜像再逆时针旋转。", outline);
        cutRows.CollectionChanged += (_, _) => outline.InvalidateVisual();
        cutGrid.CellEditEnding += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(outline.InvalidateVisual));
        cutGrid.CurrentCellChanged += (_, _) => outline.InvalidateVisual();

        var layout = new Grid { Margin = new(8) };
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(cutPanel);
        if (face != MachiningFace.Left)
        {
            var holeRows = holes[face] = new((current.Holes ?? []).Where(x => x.Face == face).Select(HoleRow.From));
            var holeGrid = NewGrid(holeRows);
            ChoiceColumn(holeGrid, "孔型", nameof(HoleRow.Kind), CustomMachining.HoleNames, 120);
            foreach (var (label, field) in new[] { ("U", "U"), ("V", "V"), ("通孔 Ø", "Diameter"), ("沉孔 Ø/边长", "PocketSize"),
                ("沉孔深", "Depth"), ("四角 R", "Radius"), ("列数", "Columns"), ("行数", "Rows"), ("U 间距", "PitchU"), ("V 间距", "PitchV") })
                TextColumn(holeGrid, label, field, label == "沉孔 Ø/边长" ? 102 : 68);
            var holePanel = Section(holeGrid, "添加孔组",
                () => holeRows.Add(new HoleRow()),
                () => { if (holeGrid.SelectedItem is HoleRow hole) holeRows.Remove(hole); },
                "U、V 从基体左下角起算（mm）。方形沉孔的四角 R 留空为直角。阵列行列数含首孔。");
            holePanel.Margin = new(0, 12, 0, 0);
            layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(holePanel, 1);
            layout.Children.Add(holePanel);
        }
        tabs.Items.Add(new TabItem { Header = CustomMachining.FaceName(face), Content = layout });
    }

    DataGrid NewGrid(System.Collections.IEnumerable source)
    {
        var grid = new DataGrid
        {
            ItemsSource = source, AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
            CanUserReorderColumns = false, CanUserSortColumns = false, GridLinesVisibility = DataGridGridLinesVisibility.All,
            HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single, RowHeight = 30
        };
        grids.Add(grid);
        return grid;
    }

    static FrameworkElement Section(DataGrid grid, string addText, Action add, Action remove, string hint, FrameworkElement? outline = null)
    {
        var layout = new DockPanel();
        var toolbar = new WrapPanel { Margin = new(0, 0, 0, 6) };
        toolbar.Children.Add(Button(addText, add));
        toolbar.Children.Add(Button("删除选中", remove));
        DockPanel.SetDock(toolbar, Dock.Top);
        layout.Children.Add(toolbar);
        var text = new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 6) };
        DockPanel.SetDock(text, Dock.Top);
        layout.Children.Add(text);
        if (outline != null)
        {
            DockPanel.SetDock(outline, Dock.Right);
            layout.Children.Add(outline);
        }
        layout.Children.Add(grid);
        return layout;
    }

    static Button Button(string title, Action action)
    {
        var button = new Button { Content = title, MinWidth = 74, Padding = new(10, 4, 10, 4), Margin = new(0, 0, 6, 0) };
        button.Click += (_, _) => action();
        return button;
    }

    static void TextColumn(DataGrid grid, string title, string field, double width, bool readOnly = false) =>
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = title, Binding = new Binding(field) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            Width = width, IsReadOnly = readOnly
        });

    static void ChoiceColumn(DataGrid grid, string title, string field, string[] choices, double width) =>
        grid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = title, ItemsSource = choices, SelectedItemBinding = new Binding(field), Width = width
        });

    sealed class CutOutline(double width, double height, IEnumerable<CutRow> rows) : FrameworkElement
    {
        static readonly Brush CutFill = new SolidColorBrush(Color.FromArgb(78, 59, 130, 246));
        public double FaceWidth { get; set; } = width;
        public double FaceHeight { get; set; } = height;

        protected override Size MeasureOverride(Size available) => new(Math.Min(available.Width, 168), 0);

        protected override void OnRender(DrawingContext context)
        {
            if (ActualWidth <= 24 || ActualHeight <= 24) return;
            double width = FaceWidth, height = FaceHeight;
            double scale = Math.Min((ActualWidth - 24) / width, (ActualHeight - 24) / height);
            double x = (ActualWidth - width * scale) / 2;
            double y = (ActualHeight + height * scale) / 2;
            Point Local(Point2 point) => new(x + point.X * scale, y - point.Y * scale);
            var outline = new Pen(Brushes.Gray, 1);
            context.DrawRectangle(null, outline, new Rect(Local(new Point2(0, height)), Local(new Point2(width, 0))));
            foreach (var row in rows)
            {
                Point2[] points;
                try { points = MachiningPlan.CutPolygon(width, height, row.Read()); }
                catch (InvalidDataException) { continue; }
                var shape = new StreamGeometry();
                using (var path = shape.Open())
                {
                    path.BeginFigure(Local(points[0]), true, true);
                    path.PolyLineTo(points.Skip(1).Select(Local).ToArray(), true, false);
                }
                context.DrawGeometry(CutFill, new Pen(Brushes.DodgerBlue, 1), shape);
            }
        }
    }

    double?[] ReadDistances() => distances.Select(d =>
        string.IsNullOrWhiteSpace(d.Value) ? (double?)null : Number(d.Value, d.Label)).ToArray();

    void UpdateCutOutlines()
    {
        MachiningPlan current;
        try { current = new MachiningPlan(row with { Machining = new CustomMachining(ReadDistances()) }); }
        catch (InvalidDataException) { return; }
        foreach (var (face, outline) in outlines)
        {
            var (u, v, _) = current.Size(face);
            outline.FaceWidth = u;
            outline.FaceHeight = v;
            outline.InvalidateVisual();
        }
    }

    void Save()
    {
        foreach (var grid in grids)
        {
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);
        }
        try
        {
            double?[] segments = ReadDistances();
            var value = new CustomMachining(segments.Any(v => v != null) ? segments : null,
                cuts.SelectMany(x => x.Value.Select(cut => new FaceCut(x.Key, cut.Read()))).ToArray(),
                holes.SelectMany(x => x.Value.Select(hole => hole.Read(x.Key))).ToArray());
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
