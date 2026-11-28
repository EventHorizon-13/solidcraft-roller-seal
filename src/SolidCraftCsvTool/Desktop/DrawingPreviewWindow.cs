using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SolidCraftCsvTool;

internal sealed class DrawingPreviewWindow : Window
{
    readonly DrawingSurface surface = new();
    readonly Button fullscreen = new() { Content = "全屏" };
    WindowState savedState;
    bool expanded;
    Rect savedBounds;
    ResizeMode savedResizeMode;

    public DrawingPreviewWindow(Window owner, IReadOnlyList<DrawingPreview> drawings)
    {
        Owner = owner;
        Title = "加工图预览";
        Width = Math.Min(SystemParameters.WorkArea.Width, 1120);
        Height = Math.Min(SystemParameters.WorkArea.Height, 780);
        MinWidth = 540;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = owner.FontFamily;
        FontSize = owner.FontSize;
        SetResourceReference(BackgroundProperty, "WindowBackground");
        var layout = new DockPanel();
        var toolbar = new DockPanel { Margin = new(12, 8, 12, 8) };
        DockPanel.SetDock(toolbar, Dock.Top);
        layout.Children.Add(toolbar);

        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(actions, Dock.Right);
        toolbar.Children.Add(actions);
        Button fit = new() { Content = "适合窗口", Margin = new(0, 0, 6, 0) };
        fit.Click += (_, _) => surface.Fit();
        actions.Children.Add(fit);
        fullscreen.Click += (_, _) => ToggleFullscreen();
        actions.Children.Add(fullscreen);
        var close = new Button { Content = "关闭", Margin = new(6, 0, 0, 0) };
        close.Click += (_, _) => Close();
        actions.Children.Add(close);
        var selector = new ComboBox
        {
            ItemsSource = drawings.Select((drawing, i) => $"{i + 1} / {drawings.Count}   {drawing.Name}"),
            HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 170, MaxWidth = 450,
            ToolTip = "选择预览的零件"
        };
        System.Windows.Automation.AutomationProperties.SetName(selector, "预览零件");
        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedIndex < 0) return;
            surface.Drawing = drawings[selector.SelectedIndex];
            surface.Fit();
        };
        selector.SelectedIndex = 0;
        toolbar.Children.Add(selector);
        var border = new Border { Child = surface, Margin = new(12, 0, 12, 12), BorderThickness = new(1), ClipToBounds = true };
        border.SetResourceReference(Border.BorderBrushProperty, "GridCellBorderBrush");
        layout.Children.Add(border);
        Content = layout;
        surface.ToolTip = "滚轮缩放，拖动平移，F11 切换全屏";
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F11 || e.Key == Key.Escape && expanded) ToggleFullscreen();
            else if (e.Key == Key.Escape) Close();
            else return;
            e.Handled = true;
        };
    }

    void ToggleFullscreen()
    {
        if (!expanded)
        {
            savedState = WindowState;
            savedBounds = RestoreBounds;
            savedResizeMode = ResizeMode;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = savedResizeMode;
            if (!savedBounds.IsEmpty)
            {
                Left = savedBounds.Left; Top = savedBounds.Top;
                Width = savedBounds.Width; Height = savedBounds.Height;
            }
            WindowState = savedState;
        }
        expanded = !expanded;
        fullscreen.Content = expanded ? "退出全屏" : "全屏";
        surface.Fit();
    }

    sealed class DrawingSurface : FrameworkElement
    {
        public DrawingPreview? Drawing { get; set; }
        double zoom = 1;
        Vector pan;
        Point? drag;
        static readonly Brush Ink = Brushes.Black;
        static readonly Brush DimensionInk = new SolidColorBrush(Color.FromRgb(50, 71, 96));
        static readonly Brush HiddenInk = Brushes.Gray;

        public void Fit()
        {
            zoom = 1;
            pan = new();
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
            if (Drawing is not { } drawing || RenderSize.Width < 1 || RenderSize.Height < 1) return;
            var bounds = drawing.Bounds;
            double scale = Math.Min(Math.Max(1, RenderSize.Width - 48) / Math.Max(1, bounds.Width),
                Math.Max(1, RenderSize.Height - 48) / Math.Max(1, bounds.Height)) * zoom;
            Point origin = new(RenderSize.Width / 2 + pan.X, RenderSize.Height / 2 + pan.Y);
            Point P(Point2 point) => new(origin.X + (point.X - (bounds.MinX + bounds.MaxX) / 2) * scale,
                origin.Y - (point.Y - (bounds.MinY + bounds.MaxY) / 2) * scale);

            var solid = new Pen(Ink, 1.1);
            var dimension = new Pen(DimensionInk, .85);
            var hidden = new Pen(HiddenInk, .9) { DashStyle = DashStyles.Dash };
            foreach (var mark in drawing.Marks)
            {
                Pen pen = mark.Layer switch { "HIDDEN" => hidden, "DIM" or "TEXT" => dimension, _ => solid };
                switch (mark)
                {
                    case PreviewPath path:
                        Path(dc, path.Points.Select(P), path.Closed, pen);
                        break;
                    case PreviewArc arc:
                        double sweep = arc.End - arc.Start;
                        if (sweep < 0) sweep += 360;
                        int segments = Math.Max(4, (int)Math.Ceiling(sweep / 4));
                        Path(dc, Enumerable.Range(0, segments + 1).Select(i =>
                        {
                            double angle = (arc.Start + sweep * i / segments) * Math.PI / 180;
                            return P(new(arc.Center.X + arc.Radius * Math.Cos(angle), arc.Center.Y + arc.Radius * Math.Sin(angle)));
                        }), false, pen);
                        break;
                    case PreviewLabel label:
                        Point position = P(label.Position);
                        var formatted = new FormattedText(label.Text, CultureInfo.GetCultureInfo("zh-CN"),
                            FlowDirection.LeftToRight, new Typeface("Segoe UI, Microsoft YaHei UI"),
                            Math.Max(1, scale * label.Height), pen.Brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                        dc.PushTransform(new RotateTransform(-label.Rotation, position.X, position.Y));
                        dc.DrawText(formatted, new Point(position.X - formatted.Width / 2, position.Y - formatted.Height / 2));
                        dc.Pop();
                        break;
                }
            }
        }

        static void Path(DrawingContext dc, IEnumerable<Point> points, bool closed, Pen pen)
        {
            Point[] line = points.ToArray();
            if (line.Length < 2) return;
            if (line.Length == 2) { dc.DrawLine(pen, line[0], line[1]); return; }
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(line[0], false, closed);
                context.PolyLineTo(line[1..], true, false);
            }
            dc.DrawGeometry(null, pen, geometry);
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            var at = e.GetPosition(this) - new Point(RenderSize.Width / 2, RenderSize.Height / 2);
            double next = Math.Clamp(zoom * Math.Pow(1.2, e.Delta / 120d), .25, 20);
            pan = at - (at - pan) * (next / zoom);
            zoom = next;
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            drag = e.GetPosition(this);
            CaptureMouse();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (drag is not Point previous || !IsMouseCaptured) return;
            Point current = e.GetPosition(this);
            pan += current - previous;
            drag = current;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
        protected override void OnLostMouseCapture(MouseEventArgs e) { drag = null; base.OnLostMouseCapture(e); }
    }
}
