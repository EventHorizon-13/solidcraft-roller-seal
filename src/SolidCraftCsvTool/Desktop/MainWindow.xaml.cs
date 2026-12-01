using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace SolidCraftCsvTool;

public partial class MainWindow : Window
{
    readonly DataTable table=new();
    readonly DesktopSettings settings;
    string displayedStamp=OutputNames.Stamp;
    CancellationTokenSource? cancellation;
    DrawingOptions drawingOptions;
    AppearanceMode appearance;
    const int ControlPort=7878;
    const double CombinedGap=10;
    string nativeTemplatePath="";
    internal MainWindow(DesktopSettings settings)
    {
        this.settings=settings;drawingOptions=settings.drawing??new();appearance=settings.Appearance;
        InitializeComponent();
        OutputLayout.SizeChanged += (_, _) => ArrangeOutput();
        Loaded += (_, _) => ArrangeOutput();
        MinWidth=Math.Min(MinWidth,SystemParameters.WorkArea.Width);
        MinHeight=Math.Min(MinHeight,SystemParameters.WorkArea.Height);
        Width=RestoreDimension(settings.windowWidth,MinWidth,SystemParameters.WorkArea.Width,1360);
        Height=RestoreDimension(settings.windowHeight,MinHeight,SystemParameters.WorkArea.Height,860);
        Title=AppBuildInfo.WindowTitle;
        output.Text=settings.output;
        outputBase.Text=OutputNames.SharedBase(settings.outputBase ?? settings.dxfBase ?? settings.stepBase);
        Topmost=settings.topmost;
        combined.IsChecked=settings.combined;taskCsv.IsChecked=settings.taskCsv;overwrite.IsChecked=settings.overwrite;
        openDxf.IsChecked=settings.openDxf;exportPdf.IsChecked=settings.exportPdf;
        foreach(string name in ModelRules.Columns)
        {
            bool flag=ModelRules.Flags.Contains(name);table.Columns.Add(name,flag?typeof(bool):typeof(string));
            var binding=new Binding($"[{name}]"){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged};
            DataGridColumn column;
            if (name == CustomMachining.Column)
            {
                var button = new FrameworkElementFactory(typeof(Button));
                button.SetBinding(ContentControl.ContentProperty, new Binding($"[{name}]") { Converter = new MachiningButtonLabel() });
                button.SetBinding(UIElement.IsEnabledProperty, new Binding(nameof(IsEnabled)) { Source = Tools });
                button.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 1, 3, 1));
                button.SetValue(FrameworkElement.MinHeightProperty, 0d);
                button.SetValue(Control.PaddingProperty, new Thickness(8, 1, 8, 1));
                button.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                button.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                button.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
                button.SetValue(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center);
                button.SetResourceReference(Control.BackgroundProperty, "GridActionBackgroundBrush");
                button.SetResourceReference(Control.ForegroundProperty, "GridActionForegroundBrush");
                button.SetResourceReference(Control.BorderBrushProperty, "GridCellBorderBrush");
                button.AddHandler(Button.ClickEvent, new RoutedEventHandler(EditMachiningCell));
                column = new DataGridTemplateColumn
                {
                    CellTemplate = new DataTemplate { VisualTree = button }, IsReadOnly = true,
                    ClipboardContentBinding = new Binding($"[{name}]")
                };
            }
            else if(flag)
            {
                var checkStyle = (Style)FindResource("DesktopGridFlag");
                column=new DataGridCheckBoxColumn{Binding=binding,ElementStyle=checkStyle,EditingElementStyle=checkStyle};
            }
            else
            {
                var display=new Style(typeof(TextBlock));
                display.Setters.Add(new Setter(TextBlock.TextAlignmentProperty,TextAlignment.Center));
                display.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Stretch));
                display.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center));
                display.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
                display.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding($"[{name}]")));
                column=new DataGridTextColumn{Binding=binding,ElementStyle=display,EditingElementStyle=CreateCellEditorStyle()};
            }
            column.Header = name.Replace("半圆", "半孔");
            column.MinWidth = name == CustomMachining.Column ? 86 : name is "孔径" or "孔距" ? 64 : 44;
            column.Width = new DataGridLength(name switch
            {
                "孔径" or "孔距" => 120,
                CustomMachining.Column => 96,
                "编号" => 68,
                _ => name.Length >= 4 ? 72 : name.Length == 3 ? 62 : 52
            });
            column.CanUserSort = false;
            column.CanUserResize = true;
            if (name is "孔距" or "孔径")
            {
                var tooltip = name == "孔距"
                    ? "标准孔距如 120；尺寸链如 60,120*4,60（左端距、中心距、右端距）。* 代表标准默认值 120 的对应段。"
                    : "标准孔径如 90；逐孔孔径如 90*2,85,90*2。";
                var style = new Style(typeof(DataGridCell), grid.CellStyle);
                style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, tooltip));
                column.CellStyle = style;
            }
            grid.Columns.Add(column);
        }
        var headerStyle=new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        headerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Center));
        headerStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty,VerticalAlignment.Center));
        // Fluent's default column header can retain a light surface after switching to dark mode.
        // Bind to the DataGrid's theme-aware brushes so Light, Dark and System stay in sync.
        headerStyle.Setters.Add(new Setter(Control.BackgroundProperty,new Binding(nameof(Control.Background)){Source=grid,Mode=BindingMode.OneWay}));
        headerStyle.Setters.Add(new Setter(Control.ForegroundProperty,new Binding(nameof(Control.Foreground)){Source=grid,Mode=BindingMode.OneWay}));
        headerStyle.Setters.Add(new Setter(Control.BorderBrushProperty,new Binding(nameof(Control.BorderBrush)){Source=grid,Mode=BindingMode.OneWay}));
        headerStyle.Setters.Add(new Setter(System.Windows.Controls.Primitives.DataGridColumnHeader.SeparatorBrushProperty,new Binding(nameof(Control.BorderBrush)){Source=grid,Mode=BindingMode.OneWay}));
        headerStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,"双击列头：批量修改；勾选列：全选/取消全选"));
        grid.ColumnHeaderStyle=headerStyle;
        grid.ItemsSource=table.DefaultView;InitializeSpreadsheetInteractions();ResolveLocalTemplates();AddRow(ModelRules.DefaultRow());InitializeUndoRedo();
        grid.LoadingRow += (_, e) => e.Row.Header = (e.Row.GetIndex() + 1).ToString(CultureInfo.InvariantCulture);
        table.DefaultView.ListChanged += (_, _) => { UpdateRowCount(); ScheduleOptionalColumns(); };
        grid.PreviewMouseLeftButtonDown += ToggleGridCheckbox;
        grid.Loaded += (_, _) => AlignHorizontalScrollBar();
        UpdateRowCount();
        UpdateOptionalColumns();
        Closing+=OnClosing;
    }
    internal static Style CreateCellEditorStyle()
    {
        // Use the cell itself as the only painted surface. A Fluent TextBox's
        // default focused/hovered template otherwise paints its own background.
        var style = new Style(typeof(TextBox));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
        style.Setters.Add(new Setter(TextBox.TextAlignmentProperty, TextAlignment.Center));
        style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        style.Setters.Add(new Setter(Control.ForegroundProperty, new Binding(nameof(Control.Foreground))
        { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(DataGridCell), 1) }));
        style.Setters.Add(new Setter(TextBoxBase.CaretBrushProperty, new Binding(nameof(Control.Foreground))
        { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(DataGridCell), 1) }));
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(Control.BackgroundProperty, Brushes.Transparent);
        host.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(TextBox)) { VisualTree = host }));
        return style;
    }

    bool optionalColumnsQueued;
    void ScheduleOptionalColumns()
    {
        if (optionalColumnsQueued) return;
        optionalColumnsQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            optionalColumnsQueued = false;
            UpdateOptionalColumns();
        }));
    }

    void UpdateOptionalColumns()
    {
        bool AnyFlag(string name) => table.Rows.Cast<DataRow>().Any(r => r.RowState != DataRowState.Deleted && r[name] is true);
        void Show(bool visible, params string[] names)
        {
            foreach (string name in names)
            {
                var column = grid.Columns[Array.IndexOf(ModelRules.Columns, name)];
                var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (column.Visibility == visibility) continue;
                if (!visible)
                    foreach (var cell in grid.SelectedCells.Where(c => ReferenceEquals(c.Column, column)).ToArray())
                        grid.SelectedCells.Remove(cell);
                column.Visibility = visibility;
            }
        }
        Show(AnyFlag("左斜边") || AnyFlag("右斜边"), "斜边Y", "斜边Z");
        Show(AnyFlag("子头"), "子头宽", "子头突出");
        Show(AnyFlag("母槽"), "母槽宽", "母槽深");
        ScheduleFillHandleUpdate();
    }

    void ToggleGridCheckbox(object sender, MouseButtonEventArgs e)
    {
        if (grid.IsReadOnly || !grid.IsEnabled || e.ChangedButton != MouseButton.Left) return;
        var origin = e.OriginalSource as DependencyObject;
        var check = FindAncestor<CheckBox>(origin);
        var cell = FindAncestor<DataGridCell>(origin);
        if (check == null || cell == null || cell.DataContext is not DataRowView item) return;
        int index = grid.Columns.IndexOf(cell.Column);
        if (index < 0 || !ModelRules.Flags.Contains(ModelRules.Columns[index])) return;
        e.Handled = true;
        if (e.ClickCount > 1) return;
        string name = ModelRules.Columns[index];
        RunUndoable(() => item.Row[name] = item.Row[name] is not true);
        grid.SelectedCells.Clear();
        grid.CurrentCell = new DataGridCellInfo(item, cell.Column);
        if (!grid.SelectedCells.Contains(grid.CurrentCell)) grid.SelectedCells.Add(grid.CurrentCell);
        cell.Focus();
    }

    void AlignHorizontalScrollBar()
    {
        var bar = FindVisualChild<ScrollBar>(grid, b => b.Orientation == Orientation.Horizontal && b.Name == "PART_HorizontalScrollBar");
        if (bar == null || VisualTreeHelper.GetParent(bar) is not Grid host) return;
        // The WPF DataGrid template reserves a blank cell for frozen columns.
        // Extend the track into that reserved area without changing frozen-column behavior.
        if (host.ColumnDefinitions.Count == 2 && Grid.GetColumn(bar) == 1)
        {
            Grid.SetColumn(bar, 0);
            Grid.SetColumnSpan(bar, 2);
            if (VisualTreeHelper.GetParent(host) is Grid outer && outer.ColumnDefinitions.Count >= 3 && Grid.GetColumn(host) == 1)
            {
                Grid.SetColumn(host, 0);
                Grid.SetColumnSpan(host, 2);
            }
        }
    }

    static double RestoreDimension(double value,double minimum,double available,double fallback)
    {
        if(!double.IsFinite(value)||value<=0)value=fallback;
        return Math.Clamp(value,minimum,Math.Max(minimum,available));
    }
    void OnClosing(object? sender,CancelEventArgs e)
    {
        if(cancellation!=null){cancellation.Cancel();e.Cancel=true;stop.IsEnabled=false;SetStatus("当前命令完成后停止，随后可以关闭窗口。");return;}
        try{SaveSettings();}catch(Exception ex){Log("未能保存设置："+ex.Message);}
    }
    void ResolveLocalTemplates()
    {
        string builtin=Path.Combine(AppContext.BaseDirectory,"模板","标准辊密封.solidcraft");
        nativeTemplatePath=File.Exists(builtin)?builtin:Path.Combine(Environment.CurrentDirectory,"模板","标准辊密封.solidcraft");
        var found=LocalTemplates.Find(AppContext.BaseDirectory,Environment.CurrentDirectory);
        if(!File.Exists(drawingOptions.TemplatePath))drawingOptions=drawingOptions with{TemplatePath=found.Dxf??""};
        if(!Directory.Exists(drawingOptions.FontDirectory))
        {
            string fonts=Path.Combine(AppContext.BaseDirectory,"模板","字体");
            drawingOptions=drawingOptions with{FontDirectory=Directory.Exists(fonts)?fonts:""};
        }
    }
    void RefreshDefaultNames()
    {
        string now=OutputNames.Stamp;
        if(outputBase.Text==OutputNames.DefaultCustomBase(displayedStamp))outputBase.Text=OutputNames.DefaultCustomBase(now);
        displayedStamp=now;
    }
    internal void SaveSettings()
    {
        settings.output=output.Text;settings.combined=combined.IsChecked==true;settings.taskCsv=taskCsv.IsChecked==true;
        settings.overwrite=overwrite.IsChecked==true;settings.openDxf=openDxf.IsChecked==true;settings.exportPdf=exportPdf.IsChecked==true;
        settings.themeMode=appearance.ToString();settings.drawing=drawingOptions;
        string sharedName=OutputNames.SharedBase(outputBase.Text,displayedStamp);
        settings.outputBase=sharedName==OutputNames.DefaultCustomBase(displayedStamp)?null:sharedName;
        settings.topmost=Topmost;
        settings.dxfBase=settings.stepBase=null;
        double savedWidth=WindowState==WindowState.Normal?ActualWidth:RestoreBounds.Width;
        double savedHeight=WindowState==WindowState.Normal?ActualHeight:RestoreBounds.Height;
        if(double.IsFinite(savedWidth)&&savedWidth>=MinWidth)settings.windowWidth=savedWidth;
        if(double.IsFinite(savedHeight)&&savedHeight>=MinHeight)settings.windowHeight=savedHeight;
        settings.Save();
    }
    void AddRow(string[] cells)
    {
        var values = ModelRules.ExpandRow(cells).ToArray();
        var custom = CustomMachining.Read(values[^1]);
        if (custom.RollerChain is not null || custom.HasCustomDistances)
        {
            try
            {
                // Resolve legacy '*' against the original numeric pitch before moving the chain.
                var prepared = ModelRules.Validate([values])[0];
                var plan = new MachiningPlan(prepared);
                values[3] = MachiningList.Display(plan.Distances.Select(x => (double?)x));
                custom = custom with { RollerChain = null, RollerDistances = null };
            }
            catch (InvalidDataException)
            {
                // Surface invalid imported chains for correction rather than hiding them in JSON.
                var segments = custom.RollerChain ?? custom.RollerDistances!;
                values[3] = MachiningList.Display(segments);
                custom = custom with { RollerChain = null, RollerDistances = null };
            }
        }
        if (custom.RollerDiameters is { Length: > 0 } diameters)
        {
            values[2] = diameters.Length == 1 ? diameters[0].ToString("R", CultureInfo.InvariantCulture) + "*1" : MachiningList.Display(diameters.Select(x => (double?)x));
            custom = custom with { RollerDiameters = null };
        }
        values[^1] = custom.Write();
        table.Rows.Add(values.Select((value,i)=>ModelRules.Flags.Contains(ModelRules.Columns[i])?(object)(value=="1"):value).ToArray());
    }

    static string[] NormalizeRollerCells(string[] cells)
    {
        var custom = CustomMachining.Read(cells[^1]);
        bool IsChain(string text) => text.IndexOfAny([',', '，', '、', '*', '×', '＊']) >= 0;
        if (IsChain(cells[2]))
        {
            var diameters = MachiningList.Read(cells[2], "辊孔直径");
            custom = custom with { RollerDiameters = diameters };
            cells[2] = diameters[0].ToString("R", CultureInfo.InvariantCulture);
        }
        if (IsChain(cells[3]))
        {
            var chain = MachiningList.ReadChain(cells[3]);
            custom = custom with { RollerChain = chain, RollerDistances = null };
            cells[3] = ModelRules.DefaultRow()[3];
        }
        cells[^1] = custom.Write();
        return cells;
    }
    void CommitRows(){grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit(DataGridEditingUnit.Row,true);}
    List<string[]> GetRawRows()
    {
        CommitRows();return table.Rows.Cast<DataRow>().Where(r=>r.RowState!=DataRowState.Deleted).Select(r=>ModelRules.Columns.Select(c=>
            ModelRules.Flags.Contains(c)?(r[c] is true?"1":"0"):Convert.ToString(r[c],CultureInfo.InvariantCulture)?.Trim()??"").ToArray()).ToList();
    }
    List<string[]> GetRows() => GetRawRows().Select(NormalizeRollerCells).ToList();
    void Guard(Action action){try{CommitRows();action();}catch(Exception ex){ShowError(ex.Message);}}
    void ImportCsv(object sender,RoutedEventArgs e)=>Guard(()=>
    {
        var dialog=new OpenFileDialog{Filter="CSV 参数表 (*.csv)|*.csv|所有文件 (*.*)|*.*"};if(dialog.ShowDialog(this)!=true)return;
        var rows=CsvFiles.Read(dialog.FileName);
        RunUndoable(()=>{table.Rows.Clear();foreach(var row in rows)AddRow(row);});
        grid.SelectedCells.Clear();grid.UnselectAll();
        Log($"已导入 {rows.Count} 行：{dialog.FileName}");SetStatus($"已导入 {rows.Count} 行");
    });
    void ExportCsv(object sender,RoutedEventArgs e)=>Guard(()=>
    {
        var rows=GetRows();ModelRules.Validate(rows);var dialog=new SaveFileDialog{Filter="CSV 参数表 (*.csv)|*.csv",FileName="辊密封.csv",DefaultExt=".csv"};
        if(dialog.ShowDialog(this)==true){CsvFiles.Write(dialog.FileName,rows);Log("已导出 CSV："+dialog.FileName);}
    });
    void ChooseOutput(object sender,RoutedEventArgs e)=>Guard(()=>
    {
        var dialog=new OpenFolderDialog{Title="选择输出文件夹",InitialDirectory=Directory.Exists(output.Text)?output.Text:""};
        if(dialog.ShowDialog(this)==true){output.Text=dialog.FolderName;SaveSettings();}
    });
    void OpenOutput(object sender,RoutedEventArgs e)=>Guard(()=>
    {
        string folder=output.Text.Trim();
        if(string.IsNullOrWhiteSpace(folder))throw new IOException("请先选择输出文件夹。");
        folder=Path.GetFullPath(folder);
        if(!Directory.Exists(folder))throw new DirectoryNotFoundException("输出文件夹尚不存在。请先选择现有文件夹，或生成文件后再打开。");
        Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});
    });
    void AddRowClick(object sender, RoutedEventArgs e) => Guard(() => RunUndoable(() =>
    {
        var rows = GetRawRows();
        var used = rows.Select(r => r[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int sequence = rows.Count + 1;
        while (used.Contains(sequence.ToString(CultureInfo.InvariantCulture))) sequence++;
        string name = sequence.ToString(CultureInfo.InvariantCulture);
        var defaults = ModelRules.DefaultRow(name);
        var row = rows.Count == 0 ? defaults : rows[^1].ToArray();
        row[0] = name;
        foreach (string feature in new[] { "子头", "母槽" })
        {
            int index = Array.IndexOf(ModelRules.Columns, feature);
            row[index] = defaults[index];
        }
        AddRow(row);
        var item = table.DefaultView[table.Rows.Count - 1];
        grid.SelectedCells.Clear();
        grid.CurrentCell = new DataGridCellInfo(item, grid.Columns[0]);
        grid.ScrollIntoView(item, grid.Columns[0]);
        grid.Focus();
    }));

    void ArrangeOutput()
    {
        bool inlineName = OutputLayout.ActualWidth >= 820;
        int nameColumn = inlineName ? 1 : 0;
        if (Grid.GetColumn(OutputNameGroup) != nameColumn)
        {
            Grid.SetColumn(OutputNameGroup, nameColumn);
            Grid.SetRow(OutputNameGroup, inlineName ? 0 : 1);
            Metadata.ColumnDefinitions[1].Width = inlineName ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
            OutputNameGroup.Margin = inlineName ? new Thickness(10, 0, 0, 0) : new Thickness(0, 4, 0, 0);
        }

        bool inlineCommands = OutputLayout.ActualWidth >= 1050;
        int commandRow = inlineCommands ? 1 : 2;
        if (Grid.GetRow(OutputCommands) != commandRow)
        {
            Grid.SetRow(OutputCommands, commandRow);
            Grid.SetColumn(OutputCommands, inlineCommands ? 1 : 0);
            Grid.SetColumnSpan(OutputCommands, inlineCommands ? 1 : 2);
            Grid.SetColumnSpan(Choices, inlineCommands ? 1 : 2);
            Choices.Margin = inlineCommands ? new Thickness(0, 3, 8, 0) : new Thickness(0, 3, 0, 0);
        }
    }

    void ToggleLog(object sender, RoutedEventArgs e)
    {
        if (log == null) return;
        log.Visibility = logToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (log.IsVisible) log.ScrollToEnd();
    }

    void UpdateRowCount() => rowCount.Text = $"{table.Rows.Count} 件  ·  mm";
    void UndoRowsClick(object sender, RoutedEventArgs e) => UndoSpreadsheet();
    void RedoRowsClick(object sender, RoutedEventArgs e) => RedoSpreadsheet();

    sealed class MachiningButtonLabel : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is string text && !string.IsNullOrWhiteSpace(text) ? "已设置…" : "编辑…";
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    void EditSelectedMachining(object sender, RoutedEventArgs e) =>
        Guard(() => EditMachining((grid.CurrentCell.Item as DataRowView)?.Row ?? GetSelectedRows().FirstOrDefault() ?? (table.Rows.Count == 1 ? table.Rows[0] : null)));

    void EditMachiningCell(object sender, RoutedEventArgs e) =>
        Guard(() => EditMachining(((sender as FrameworkElement)?.DataContext as DataRowView)?.Row));

    void EditMachining(DataRow? data)
    {
        if (data == null || table.Rows.IndexOf(data) < 0)
            throw new InvalidDataException("请先选择要编辑的辊密封。");
        var cells = NormalizeRollerCells(GetRawRows()[table.Rows.IndexOf(data)]);
        var current = CustomMachining.Read(cells[^1]);
        cells[^1] = "";
        var prepared = ModelRules.Validate([cells])[0];
        var editor = new MachiningWindow(prepared, current, this);
        if (editor.ShowDialog() == true)
            RunUndoable(() =>
            {
                var original = CustomMachining.Read(Convert.ToString(data[CustomMachining.Column]) ?? "");
                data[CustomMachining.Column] = (editor.ValueOnSave with
                {
                    RollerChain = original.RollerChain, RollerDistances = original.RollerDistances, RollerDiameters = original.RollerDiameters
                }).Write();
            });
    }
    void DeleteSelected(object sender, RoutedEventArgs e) => Guard(() =>
    {
        var selected = GetSelectedRows();
        if (selected.Length == 0) return;

        int nextIndex = table.Rows.IndexOf(selected[0]);
        var column = grid.CurrentColumn;
        RunUndoable(() =>
        {
            foreach (var row in selected) table.Rows.Remove(row);
        });

        grid.UnselectAll();
        grid.SelectedCells.Clear();
        UpdateOptionalColumns();
        if (table.DefaultView.Count == 0) return;

        int index = Math.Min(nextIndex, table.DefaultView.Count - 1);
        var item = table.DefaultView[index];
        if (column?.Visibility != Visibility.Visible) column = grid.Columns[0];
        grid.SelectedItem = item;
        grid.CurrentCell = new DataGridCellInfo(item, column);
        grid.ScrollIntoView(item, column);
        grid.Focus();
    });
    void CheckRows(object sender,RoutedEventArgs e)=>Guard(()=>SetStatus($"{ModelRules.Validate(GetRows()).Count} 行参数检查通过"));
    void ConfigureDrawing(object sender,RoutedEventArgs e)=>Guard(()=>
    {
        var dialog=new SettingsWindow(drawingOptions,appearance){Owner=this};
        if(dialog.ShowDialog()==true){drawingOptions=dialog.Value;appearance=dialog.Appearance;SaveSettings();Log("设置已保存。");}
    });
    void ShowAbout(object sender,RoutedEventArgs e)=>new AboutWindow{Owner=this}.ShowDialog();
    async void PreviewClick(object sender, RoutedEventArgs e) => await RunPreview();

    async Task RunPreview()
    {
        if (cancellation != null) return;
        try
        {
            ResolveLocalTemplates();
            var rows = ModelRules.Validate(GetRows());
            var options = drawingOptions;
            cancellation = new();
            SetRunning(true);
            progressBar.Maximum = rows.Count;
            progressBar.Value = 0;
            var token = cancellation.Token;
            await EnsureEngineAsync(token);
            Progress<ExportProgress> progress = new(p =>
            {
                SetStatus(p.Message);
                progressBar.Value = Math.Min(progressBar.Maximum, p.Completed);
            });
            var drawings = await Task.Run(async () =>
            {
                var pages = await Exporter.PreviewAsync(rows, Path.GetFullPath(nativeTemplatePath), ControlPort, progress, token);
                return pages.Select(page =>
                {
                    token.ThrowIfCancellationRequested();
                    return MachiningDxf.CreatePreview(page, options);
                }).ToArray();
            }, token);
            progressBar.Value = rows.Count;
            SetStatus($"已生成 {drawings.Length} 页预览");
            new DrawingPreviewWindow(this, drawings).ShowDialog();
        }
        catch (OperationCanceledException) { SetStatus("已停止预览"); }
        catch (Exception ex) { SetStatus("预览失败"); ShowError(DescribeException(ex)); }
        finally { cancellation?.Dispose(); cancellation = null; SetRunning(false); }
    }

    async void RunExportClick(object sender,RoutedEventArgs e)=>await RunExport();
    async void RunDxfClick(object sender,RoutedEventArgs e)=>await RunExport(true);
    async void StepDrawingClick(object sender,RoutedEventArgs e)=>await RunStepDrawing();
    void StopClick(object sender,RoutedEventArgs e){cancellation?.Cancel();stop.IsEnabled=false;SetStatus("当前命令完成后停止；已导出的文件保留。");}
    void SetStatus(string text)
    {
        status.Text = text;
        System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(status)
            ?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }
    void Log(string text){log.AppendText($"{DateTime.Now:HH:mm:ss}  {text}{Environment.NewLine}");if(log.Text.Length>60000)log.Text=log.Text[^40000..];log.ScrollToEnd();}
    void ShowError(string text)=>DesktopChrome.Notice(this, "请检查", text, warning: true);
    void SetRunning(bool running)
    {
        Metadata.IsEnabled=!running;Tools.IsEnabled=!running;Info.IsEnabled=!running;Choices.IsEnabled=!running;grid.IsReadOnly=running;
        run.IsEnabled=!running;runDxf.IsEnabled=!running;stepDrawing.IsEnabled=!running;preview.IsEnabled=!running;stop.IsEnabled=running;ScheduleFillHandleUpdate();
    }
    static string DescribeException(Exception ex)
    {
        var messages=new List<string>();for(Exception? current=ex;current!=null;current=current.InnerException)messages.Add(current.GetType().Name+": "+current.Message);
        return string.Join("\n原因：",messages.Distinct());
    }
    string CustomFileName(string extension,string stamp)=>
        OutputNames.FileName(OutputNames.SharedBase(outputBase.Text,stamp),extension,stamp);
    Task EnsureEngineAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string cli=Path.Combine(AppContext.BaseDirectory,"SolidCraft","solidcraft-cli.exe");
        if(!File.Exists(cli))throw new FileNotFoundException("找不到后台引擎，请完整解压新版软件包（包含 SolidCraft 文件夹）。");
        ControlClient.HeadlessExecutable=cli;Log("自动启动 SolidCraft 独立后台会话，全程无窗口。");
        return Task.CompletedTask;
    }

    async Task RunExport(bool exportDxf=false)
    {
        try
        {
            ResolveLocalTemplates();RefreshDefaultNames();
            var csvRows=GetRows();var rows = ModelRules.Validate(csvRows);
            string stamp=OutputNames.Stamp;
            string stepName=CustomFileName(".step",stamp);
            string dxfName=CustomFileName(".dxf",stamp);
            string templateFile = nativeTemplatePath.Trim(), outputFolder = output.Text.Trim();
            if (!File.Exists(templateFile) || !string.Equals(Path.GetExtension(templateFile), ".solidcraft", StringComparison.OrdinalIgnoreCase)) throw new IOException("内置标准模型缺失，请完整解压安装包中的“模板”文件夹。");
            if (outputFolder.Length == 0) throw new IOException("请选择输出文件夹。");
            bool createPdf=(exportPdf.IsChecked==true),createDrawing=exportDxf||createPdf;
            var drawing = drawingOptions with{OutputFileName=dxfName,OverwriteOutput=(overwrite.IsChecked==true)};
            var options = new ExportOptions(rows, Path.GetFullPath(templateFile), Path.GetFullPath(outputFolder), ControlPort, CombinedGap, (combined.IsChecked==true), (overwrite.IsChecked==true),stamp,stepName,(taskCsv.IsChecked==true),csvRows, ExportStep: (!(exportDxf || exportPdf.IsChecked==true) || combined.IsChecked==true), Drawing: createDrawing ? drawing : null, ExportPdf: createPdf);
            if(createDrawing)
            {
                drawing.Validate();
                if(createPdf)
                {
                    if(string.IsNullOrWhiteSpace(drawing.TemplatePath))
                        throw new IOException("PDF 导出需要在“设置”中选择固定 A4 图框 DXF 模板。");
                    _=DrawingResources.Load(drawing);
                    PdfExportService.ValidateFontDirectory(drawing.FontDirectory);
                }
                if(!(overwrite.IsChecked==true)&&File.Exists(Path.Combine(options.Output,drawing.ResolvedFileName)))
                    throw new IOException("汇总 DXF 已存在，请更换输出目录或移走旧 DXF 后重新生成。");
                if(createPdf&&!(overwrite.IsChecked==true)&&File.Exists(Path.Combine(options.Output,Path.ChangeExtension(drawing.ResolvedFileName,".pdf"))))
                    throw new IOException("汇总 PDF 已存在，请更换输出目录或移走旧 PDF 后重新生成。");
            }
            SaveSettings(); cancellation = new(); SetRunning(true); progressBar.Maximum = rows.Count; progressBar.Value = 0;
            Progress<ExportProgress> progress = new(p => { SetStatus(p.Message); progressBar.Value = Math.Min(progressBar.Maximum, p.Completed); if (p.Log) Log(p.Message); });
            var token = cancellation.Token;
            await EnsureEngineAsync(token);
            await Task.Run(() => Exporter.RunAsync(options, progress, token));
            int drawingCount=createDrawing?rows.Count:0;
            SetStatus($"完成：{rows.Count} 个型号"+(createDrawing?$"，1 个 DXF"+(createPdf?$" 和 {drawingCount} 页 PDF":"") :"")); Log("输出目录：" + options.Output);
            DesktopChrome.Notice(this, "导出完成", $"已导出 {rows.Count} 个型号。"+(createDrawing?$"\n已生成汇总 DXF"+(createPdf?$" 和 {drawingCount} 页 A4 PDF":"")+"。":"")+$"\n{options.Output}");
            if(createDrawing)OpenCompletedDxf(Path.Combine(options.Output,drawing.ResolvedFileName));
        }
        catch (OperationCanceledException) { SetStatus("已停止，已导出的文件保留。"); Log("已按请求停止。"); }
        catch (Exception ex) { string details = DescribeException(ex); Log("导出中止：" + details); ShowError(details); SetStatus("导出中止"); }
        finally { cancellation?.Dispose(); cancellation = null; SetRunning(false); }
    }

    async Task RunStepDrawing()
    {
        var input = new OpenFileDialog() { Filter = "三维模型 (*.solidcraft;*.step;*.stp)|*.solidcraft;*.step;*.stp", Multiselect = true, Title = "选择要批量生成加工图的 SolidCraft 或 STEP 三维文件" };
        if (input.ShowDialog(this) != true) return;
        var outputFolder = new OpenFolderDialog() { Title = "选择加工图 DXF 的输出文件夹" };
        if (outputFolder.ShowDialog(this) != true) return;
        try
        {
            ResolveLocalTemplates();RefreshDefaultNames();
            string[] files = input.FileNames.OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase).ToArray();
            var target = Path.GetFullPath(outputFolder.FolderName);
            cancellation = new(); SetRunning(true); progressBar.Maximum = files.Length; progressBar.Value = 0;
            Progress<ExportProgress> progress = new(p => { SetStatus(p.Message); progressBar.Value = Math.Min(progressBar.Maximum, p.Completed); if (p.Log) Log(p.Message); });
            var drawing = drawingOptions with{OutputFileName=CustomFileName(".dxf",OutputNames.Stamp),OverwriteOutput=(overwrite.IsChecked==true)};
            bool createPdf=(exportPdf.IsChecked==true);
            if(createPdf)
            {
                if(string.IsNullOrWhiteSpace(drawing.TemplatePath))
                    throw new IOException("PDF 导出需要在“设置”中选择固定 A4 图框 DXF 模板。");
                _=DrawingResources.Load(drawing);
                PdfExportService.ValidateFontDirectory(drawing.FontDirectory);
            }
            await EnsureEngineAsync(cancellation.Token);
            await Task.Run(() => StepDrawingExporter.RunAsync(files, target, ControlPort, progress, cancellation.Token, drawing,createPdf));
            SetStatus($"加工图完成：1 个 DXF"+(createPdf?$" 和 {files.Length} 页 A4 PDF":"")); Log("汇总 DXF 输出文件夹：" + target);
            DesktopChrome.Notice(this, "出图完成", $"已生成 1 个汇总 DXF"+(createPdf?$" 和 {files.Length} 页 A4 PDF":"")+ $"，含 {files.Length} 张带尺寸标注的三视图，按输入文件名排序。尺寸单位为 mm，请在加工前核对。\n\n{Path.Combine(target, drawing.ResolvedFileName)}");
            OpenCompletedDxf(Path.Combine(target,drawing.ResolvedFileName));
        }
        catch (OperationCanceledException) { SetStatus("已停止；已完成的 DXF 保留。"); Log("三维模型批量出图已停止。"); }
        catch (Exception ex) { string details = DescribeException(ex); Log("三维模型出图中止：" + details); ShowError(details); SetStatus("三维模型出图中止"); }
        finally { cancellation?.Dispose(); cancellation = null; SetRunning(false); }
    }

    void OpenCompletedDxf(string file)
    {
        if(!(openDxf.IsChecked==true))return;
        try
        {
            if(!File.Exists(file))throw new FileNotFoundException("未找到生成的 DXF 文件。",file);
            Process.Start(new ProcessStartInfo(file){UseShellExecute=true});
        }
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Log("DXF 已生成，自动打开失败："+ex.Message);
            DesktopChrome.Notice(this, "打开 DXF", "DXF 已生成，但无法自动打开。请检查默认打开软件，或手动打开以下文件。\n" + file);
        }
    }

    internal void SelectSmokeRow()
    {
        if(grid.Items.Count==0)return;
        grid.UnselectAll();grid.SelectedCells.Clear();
        grid.ScrollIntoView(grid.Items[0],grid.Columns[0]);grid.UpdateLayout();
        grid.CurrentCell=new DataGridCellInfo(grid.Items[0],grid.Columns[0]);
        grid.SelectedCells.Add(new DataGridCellInfo(grid.Items[0],grid.Columns[0]));
        if(grid.ItemContainerGenerator.ContainerFromIndex(0) is not DataGridRow row)return;
        row.ApplyTemplate();row.UpdateLayout();
        var cell=FindVisualChild<DataGridCell>(row,c=>ReferenceEquals(c.Column,grid.Columns[0]));
        if(cell!=null){cell.Focus();Keyboard.Focus(cell);}
        UpdateFillHandle();
    }
    static T? FindVisualChild<T>(DependencyObject parent) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is T found)return found;
            var nested=FindVisualChild<T>(child);if(nested!=null)return nested;
        }
        return null;
    }
    internal void ClearSmokeSelection(){grid.UnselectAll();grid.SelectedCells.Clear();UpdateFillHandle();}
    internal void LoadSmokeRows()
    {
        string csv=Path.Combine(AppContext.BaseDirectory,"辊密封参数模板.csv");
        if(File.Exists(csv)){table.Rows.Clear();foreach(var row in CsvFiles.Read(csv))AddRow(row);}
        InitializeUndoRedo();
    }
    internal void VerifyMachiningButtonLayout()
    {
        var column = (DataGridTemplateColumn)grid.Columns[^1];
        var item = (DataRowView)grid.Items[0];
        string saved = (string)item.Row[CustomMachining.Column];
        try
        {
            foreach (string value in new[] { "", new CustomMachining(RollerDiameters: [90]).Write() })
            {
                item.Row[CustomMachining.Column] = value;
                grid.ScrollIntoView(item, column);
                grid.UpdateLayout();
                var content = column.GetCellContent(item) ?? throw new InvalidOperationException("非标加工单元格未显示。");
                var button = content as Button ?? FindVisualChild<Button>(content, _ => true);
                if (button == null) throw new InvalidOperationException("非标加工编辑按钮未显示。");
                var label = FindVisualChild<TextBlock>(button, text => Equals(text.Text, button.Content));
                if (label == null || label.ActualHeight <= 0 || label.ActualWidth <= 0)
                    throw new InvalidOperationException("非标加工按钮缺少可见文字。");
                Rect bounds = label.TransformToAncestor(button).TransformBounds(new Rect(label.RenderSize));
                if (!new Rect(button.RenderSize).Contains(bounds) || button.ActualHeight > grid.RowHeight)
                    throw new InvalidOperationException("非标加工编辑按钮文字被裁切。");
            }
        }
        finally
        {
            item.Row[CustomMachining.Column] = saved;
            FindVisualChild<ScrollViewer>(grid, _ => true)?.ScrollToHorizontalOffset(0);
        }
    }

    internal void VerifyInlineParameterUi()
    {
        var saved = CaptureTableSnapshot();
        var widths = grid.Columns.Select(c => c.Width).ToArray();
        try
        {
            table.Rows.Clear();
            AddRow(ModelRules.DefaultRow());
            if (table.Rows[0]["子头"] is true || table.Rows[0]["母槽"] is true)
                throw new InvalidOperationException("默认行不能勾选子头或母槽。");
            if (widths[2].Value != 120 || widths[3].Value != 120 ||
                widths.Where((_, i) => i is not (2 or 3 or 18)).Any(w => w.Value >= 80) ||
                widths[^1].Value >= 112)
                throw new InvalidOperationException("未应用紧凑列宽，或孔径孔距宽度发生变化。");
            UpdateOptionalColumns();
            foreach (string name in new[] { "斜边Y", "斜边Z", "子头宽", "子头突出", "母槽宽", "母槽深" })
                if (grid.Columns[Array.IndexOf(ModelRules.Columns, name)].Visibility != Visibility.Collapsed)
                    throw new InvalidOperationException("关闭特征后尺寸列仍可见：" + name);
            table.Rows[0]["子头宽"] = "35";
            table.Rows[0]["子头"] = true;
            UpdateOptionalColumns();
            if (grid.Columns[14].Visibility != Visibility.Visible || Convert.ToString(table.Rows[0]["子头宽"]) != "35")
                throw new InvalidOperationException("重新打开特征未恢复尺寸列或数据。");
            // A user-resized column must remain unchanged when editing or toggling features.
            grid.Columns[3].Width = new DataGridLength(176);
            var expectedWidths = grid.Columns.Select(c => (c.Width.UnitType,c.Width.Value)).ToArray();
            table.Rows[0]["孔距"] = "60,120*4,60";
            table.Rows[0]["孔径"] = "90*2,85,90*2";
            UpdateOptionalColumns();
            var normalized = GetRows()[0];
            var prepared = ModelRules.Validate([normalized])[0];
            var plan = new MachiningPlan(prepared);
            if (plan.RollerCenters.Length != 5 || plan.RollerDiameters[2] != 85 || plan.Length != 600)
                throw new InvalidOperationException("主表辊孔尺寸链未正确传递到加工模型。");
            if (!grid.Columns.Select(c=>(c.Width.UnitType,c.Width.Value)).SequenceEqual(expectedWidths))
                throw new InvalidOperationException("输入尺寸链后列宽发生变化。");
            table.Rows[0]["孔距"] = "120";
            table.Rows[0]["左斜边"] = true;
            UpdateOptionalColumns();
            if (!grid.Columns.Select(c=>(c.Width.UnitType,c.Width.Value)).SequenceEqual(expectedWidths))
                throw new InvalidOperationException("修改参数或切换特征后列宽发生变化。");
            table.Rows.Clear();
            AddRow(normalized);
            if (!Convert.ToString(table.Rows[0]["孔距"])!.Contains(",") || !Convert.ToString(table.Rows[0]["孔径"])!.Contains(","))
                throw new InvalidOperationException("旧格式 CSV 尺寸链未迁移至主表。");
            table.Rows[0]["母槽"] = true;
            AddRowClick(this, new RoutedEventArgs());
            if (table.Rows.Count != 2 || table.Rows[0]["子头"] is not true || table.Rows[0]["母槽"] is not true ||
                table.Rows[1]["子头"] is true || table.Rows[1]["母槽"] is true ||
                !Equals(table.Rows[1]["孔距"], table.Rows[0]["孔距"]))
                throw new InvalidOperationException("添加行需要沿用孔距，同时关闭新行子头、母槽并保留旧行设置。");
        }
        finally
        {
            RestoreTableSnapshot(saved);
            for (int i=0; i<widths.Length; i++) grid.Columns[i].Width = widths[i];
            UpdateOptionalColumns(); InitializeUndoRedo();
        }
    }

    internal void VerifyUi()
    {
        if(grid.Columns.Count!=ModelRules.Columns.Length||table.Rows.Count<1)throw new InvalidOperationException("参数表初始化失败。");
        if(outputBase.Text!=OutputNames.DefaultCustomBase(displayedStamp))
            throw new InvalidOperationException("自定义文件名没有使用当天的辊密封_MMDD_默认值。");
        if(Tools.Children.OfType<Button>().Any(button=>Equals(button.Content,"复制选中")))
            throw new InvalidOperationException("参数工具栏仍显示已移除的“复制选中”操作。");
        ModelRules.Validate(GetRows());
        if (logToggle.IsChecked == true && (!log.IsVisible || log.ActualHeight < 85))
            throw new InvalidOperationException("任务日志未展开或可用高度不足。");
        if(!run.IsEnabled||!runDxf.IsEnabled||stop.IsEnabled)throw new InvalidOperationException("初始按钮状态不正确。");
        if(table.Rows.Count==6&&!GetRows().Select(r=>r[0]).SequenceEqual(new[]{"1","2","3","4","5","6"}))throw new InvalidOperationException("编号必须完整且唯一。");
    }
}
