using System.Data;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SolidCraftCsvTool;

public partial class MainWindow
{
    readonly DrawingPreviewWindow.DrawingSurface inlineSurface = new();
    IReadOnlyList<DrawingPreview> inlineDrawings = Array.Empty<DrawingPreview>();
    bool inlineExpanded, inlineStale, updatingPreviewSelection;
    GridLength savedParameterHeight, savedPreviewHeight, savedOutputWidth;
    double savedParameterMin, savedPreviewMin, savedOutputMin;

    void InitializeInlinePreview()
    {
        inlineSurface.Focusable = true;
        inlineSurface.ShowPaper = false;
        inlineSurface.ToolTip = "滚轮切页 · Ctrl+滚轮缩放 · 拖动平移 · 0 适合窗口 · F11 全窗口预览";
        inlineSurface.PageStepRequested += step =>
        {
            if (inlineDrawings.Count > 0)
                PreviewSelector.SelectedIndex = Math.Clamp(PreviewSelector.SelectedIndex + step, 0, inlineDrawings.Count - 1);
        };
        AutomationProperties.SetName(inlineSurface, "加工图画布");
        PreviewHost.Children.Insert(0, inlineSurface);
        PreviewSelector.SelectionChanged += (_, _) =>
        {
            if (updatingPreviewSelection) return;
            ShowInlineDrawing(PreviewSelector.SelectedIndex);
        };
        grid.CurrentCellChanged += (_, _) => LocateInlineDrawing();
        grid.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is not DependencyObject source) return;
            for (DependencyObject? element = source; element != null;)
            {
                if (element is DataGridCell) { LocateInlineDrawing(); return; }
                if (element == grid) return;
                element = element is Visual || element is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F11 || (e.Key == Key.Escape && inlineExpanded))
            {
                ToggleInlinePreview();
                e.Handled = true;
            }
            else if (inlineSurface.IsKeyboardFocused)
            {
                if (e.Key is Key.Add or Key.OemPlus) inlineSurface.ZoomBy(1.2);
                else if (e.Key is Key.Subtract or Key.OemMinus) inlineSurface.ZoomBy(1 / 1.2);
                else if (e.Key is Key.D0 or Key.NumPad0) inlineSurface.Fit();
                else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down) inlineSurface.PanBy(e.Key);
                else return;
                e.Handled = true;
            }
        };
    }

    internal void SetInlineDrawings(IReadOnlyList<DrawingPreview> drawings)
    {
        inlineDrawings = drawings;
        inlineStale = false;
        updatingPreviewSelection = true;
        try
        {
            PreviewSelector.ItemsSource = drawings.Select((drawing, i) => $"{i + 1}/{drawings.Count}  {drawing.Name}").ToArray();
            PreviewSelector.Visibility = drawings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            PreviewPageLabel.Visibility = PreviewSelector.Visibility;
            PreviewHint.Visibility = drawings.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            PreviewSelector.SelectedIndex = drawings.Count > 0 ? 0 : -1;
        }
        finally { updatingPreviewSelection = false; }
        ShowInlineDrawing(PreviewSelector.SelectedIndex);
        LocateInlineDrawing();
    }

    void ShowInlineDrawing(int index)
    {
        inlineSurface.Drawing = index >= 0 && index < inlineDrawings.Count ? inlineDrawings[index] : null;
        inlineSurface.Fit();
        PreviewState.Text = inlineStale ? "参数已修改，请重新生成预览" : "";
        if (!inlineStale && inlineSurface.Drawing is { } drawing)
            SetStatus($"辊密封 {drawing.Name} · 第 {index + 1} / {inlineDrawings.Count} 页");
    }

    void MarkInlinePreviewStale()
    {
        if (inlineDrawings.Count == 0) return;
        inlineStale = true;
        PreviewState.Text = "参数已修改，请重新生成预览";
    }

    void LocateInlineDrawing()
    {
        if (inlineStale || inlineDrawings.Count == 0 || grid.CurrentCell.Item is not DataRowView item) return;
        string id = Convert.ToString(item.Row["编号"])?.Trim() ?? "";
        if (id.Length == 0) return;
        // Use the actual drawing identifier, not a positional guess after row edits.
        var matching = Enumerable.Range(0, inlineDrawings.Count)
            .Where(i => string.Equals(inlineDrawings[i].Name, id, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matching.Length == 1 && PreviewSelector.SelectedIndex != matching[0])
            PreviewSelector.SelectedIndex = matching[0];
    }

    internal void VerifyInlinePreviewWorkspace()
    {
        var previousCell = grid.CurrentCell;
        var previousDrawings = inlineDrawings;
        var previousIndex = PreviewSelector.SelectedIndex;
        bool previousStale = inlineStale;
        try
        {
            if (grid.Items.Count == 0) throw new InvalidOperationException("预览联动测试缺少参数行。");
            var row = (DataRowView)grid.Items[0];
            string id = Convert.ToString(row.Row["编号"]) ?? "";
            SetInlineDrawings([
                new DrawingPreview("other", new(0, 0, 100, 50), []),
                new DrawingPreview(id, new(0, 0, 100, 50), [])
            ]);
            grid.CurrentCell = new DataGridCellInfo(row, grid.Columns[1]);
            LocateInlineDrawing();
            if (PreviewSelector.SelectedIndex != 1 || inlineSurface.Drawing?.Name != id)
                throw new InvalidOperationException("普通参数单元格没有定位到对应预览。");
            inlineSurface.HandleWheel(120, false);
            if (PreviewSelector.SelectedIndex != 0 || inlineSurface.Zoom != 1)
                throw new InvalidOperationException("滚轮向上没有切换上一页。");
            inlineSurface.HandleWheel(-60, false);
            if (PreviewSelector.SelectedIndex != 0) throw new InvalidOperationException("高精度滚轮提前切页。");
            inlineSurface.HandleWheel(-60, false);
            if (PreviewSelector.SelectedIndex != 1) throw new InvalidOperationException("滚轮向下没有切换下一页。");
            inlineSurface.HandleWheel(-120, false);
            if (PreviewSelector.SelectedIndex != 1) throw new InvalidOperationException("滚轮超出末页边界。");
            inlineSurface.HandleWheel(120, true);
            if (PreviewSelector.SelectedIndex != 1 || Math.Abs(inlineSurface.Zoom - 1.1) > 0.0001)
                throw new InvalidOperationException("Ctrl+滚轮未放大当前页或误切页。");
            inlineSurface.HandleWheel(-120, true);
            if (PreviewSelector.SelectedIndex != 1 || Math.Abs(inlineSurface.Zoom - 0.99) > 0.0001)
                throw new InvalidOperationException("Ctrl+滚轮未缩小当前页。");
            MarkInlinePreviewStale();
            if (!inlineStale || string.IsNullOrWhiteSpace(PreviewState.Text))
                throw new InvalidOperationException("过期预览缺少提示。");
            ToggleInlinePreview();
            if (!inlineExpanded || ParameterPanel.Visibility != Visibility.Collapsed || OutputPanel.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("全窗口预览没有隐藏非预览区。");
            ToggleInlinePreview();
            if (inlineExpanded || ParameterPanel.Visibility != Visibility.Visible || OutputPanel.Visibility != Visibility.Visible)
                throw new InvalidOperationException("退出全窗口预览没有恢复工作区。");
        }
        finally
        {
            if (inlineExpanded) ToggleInlinePreview();
            grid.CurrentCell = previousCell;
            SetInlineDrawings(previousDrawings);
            if (previousIndex >= 0 && previousIndex < previousDrawings.Count)
                PreviewSelector.SelectedIndex = previousIndex;
            if (previousStale) MarkInlinePreviewStale();
        }
    }

    void ToggleInlinePreviewClick(object sender, RoutedEventArgs e) => ToggleInlinePreview();

    void ToggleInlinePreview()
    {
        if (!inlineExpanded)
        {
            savedParameterHeight = ParameterRow.Height;
            savedPreviewHeight = PreviewRow.Height;
            savedOutputWidth = OutputColumn.Width;
            savedParameterMin = ParameterRow.MinHeight;
            savedPreviewMin = PreviewRow.MinHeight;
            savedOutputMin = OutputColumn.MinWidth;
            ParameterRow.MinHeight = 0;
            ParameterRow.Height = new GridLength(0);
            PreviewRow.MinHeight = 0;
            PreviewRow.Height = new GridLength(1, GridUnitType.Star);
            OutputColumn.MinWidth = 0;
            OutputColumn.Width = new GridLength(0);
            SplitColumn.Width = new GridLength(0);
            CommandBar.Visibility = ParameterPanel.Visibility = WorkspaceSplitter.Visibility =
                OutputPanel.Visibility = OutputSplitter.Visibility = StatusPanel.Visibility = Visibility.Collapsed;
            PreviewExpand.Content = "×";
            PreviewExpand.ToolTip = "退出全窗口预览 (F11 / Esc)";
        }
        else
        {
            ParameterRow.MinHeight = savedParameterMin;
            ParameterRow.Height = savedParameterHeight;
            PreviewRow.MinHeight = savedPreviewMin;
            PreviewRow.Height = savedPreviewHeight;
            OutputColumn.MinWidth = savedOutputMin;
            OutputColumn.Width = savedOutputWidth;
            SplitColumn.Width = new GridLength(6);
            CommandBar.Visibility = ParameterPanel.Visibility = WorkspaceSplitter.Visibility =
                OutputPanel.Visibility = OutputSplitter.Visibility = StatusPanel.Visibility = Visibility.Visible;
            PreviewExpand.Content = "⛶";
            PreviewExpand.ToolTip = "全窗口预览 (F11)";
        }
        inlineExpanded = !inlineExpanded;
        inlineSurface.Fit();
    }
}
