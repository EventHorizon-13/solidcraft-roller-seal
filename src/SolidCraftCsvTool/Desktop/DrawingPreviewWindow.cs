using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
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
        DesktopChrome.Apply(this);
        ShowInTaskbar = false;
        var layout = new DockPanel();
        layout.SetResourceReference(Panel.BackgroundProperty, "DesktopBackgroundBrush");
        var toolbar = new DockPanel { Margin = new(16, 8, 16, 8) };
        DockPanel.SetDock(toolbar, Dock.Top);
        layout.Children.Add(toolbar);

        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(actions, Dock.Right);
        toolbar.Children.Add(actions);
        AddCommand("−", "缩小", () => surface.ZoomBy(1 / 1.2));
        AddCommand("+", "放大", () => surface.ZoomBy(1.2));
        AddCommand("适合窗口", "适合窗口 (0)", surface.Fit);
        fullscreen.Margin = new(0, 0, 4, 0);
        fullscreen.Click += (_, _) => ToggleFullscreen();
        actions.Children.Add(fullscreen);
        AddCommand("关闭", "关闭预览 (Esc)", Close);

        var selector = new ComboBox
        {
            ItemsSource = drawings.Select((drawing, i) => $"{i + 1} / {drawings.Count}   {drawing.Name}"),
            MinWidth = 140, MaxWidth = 400, Margin = new(0, 0, 10, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(selector, "预览零件");
        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedIndex < 0) return;
            surface.Drawing = drawings[selector.SelectedIndex];
            surface.Fit();
        };
        surface.PageStepRequested += step =>
        {
            if (drawings.Count > 0) selector.SelectedIndex = Math.Clamp(selector.SelectedIndex + step, 0, drawings.Count - 1);
        };
        selector.SelectedIndex = 0;
        toolbar.Children.Add(selector);

        var status = new DockPanel();
        var zoom = DesktopChrome.Secondary("100%");
        zoom.Margin = new(10, 0, 0, 0);
        DockPanel.SetDock(zoom, Dock.Right);
        status.Children.Add(zoom);
        status.Children.Add(DesktopChrome.Secondary("滚轮切页 · Ctrl+滚轮缩放 · 拖动平移 · F11 全屏"));
        surface.ZoomChanged += value => zoom.Text = $"{value:P0}";
        var footer = DesktopChrome.Footer(status);
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);

        var border = DesktopChrome.Surface(surface, "DesktopDrawingBackground");
        border.Margin = new(16, 0, 16, 10);
        border.ClipToBounds = true;
        layout.Children.Add(border);
        Content = layout;
        surface.Focusable = true;
        AutomationProperties.SetName(surface, "加工图画布");
        void AddCommand(string label, string name, Action action)
        {
            var button = DesktopChrome.Button(label);
            button.Margin = new(0, 0, 4, 0);
            button.Click += (_, _) => action();
            button.ToolTip = name;
            AutomationProperties.SetName(button, name);
            actions.Children.Add(button);
        }

        surface.ToolTip = "滚轮切页，Ctrl+滚轮缩放，拖动平移，F11 切换全屏";
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F11 || e.Key == Key.Escape && expanded) ToggleFullscreen();
            else if (e.Key == Key.Escape) Close();
            else if (e.Key is Key.Add or Key.OemPlus) surface.ZoomBy(1.2);
            else if (e.Key is Key.Subtract or Key.OemMinus) surface.ZoomBy(1 / 1.2);
            else if (e.Key is Key.D0 or Key.NumPad0) surface.Fit();
            else if (surface.IsKeyboardFocused && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
                surface.PanBy(e.Key);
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

    internal sealed class DrawingSurface : FrameworkElement
    {
        public DrawingPreview? Drawing { get; set; }
        double zoom = 1;
        int wheelRemainder;
        public double Zoom => zoom;
        public event Action<int>? PageStepRequested;
        public bool ShowPaper { get; set; }
        Vector pan;
        Point? drag;
        public event Action<double>? ZoomChanged;
        static readonly DependencyProperty PaperProperty = BrushProperty("Paper");
        static readonly DependencyProperty CanvasProperty = BrushProperty("Canvas");
        static readonly DependencyProperty SheetProperty = BrushProperty("Sheet");
        static readonly DependencyProperty SheetInkProperty = BrushProperty("SheetInk");
        static readonly DependencyProperty SheetDimInkProperty = BrushProperty("SheetDimInk");
        static readonly DependencyProperty InkProperty = BrushProperty("Ink");
        static readonly DependencyProperty DimInkProperty = BrushProperty("DimInk");

        public DrawingSurface()
        {
            SetResourceReference(PaperProperty, "DesktopDrawingBackground");
            SetResourceReference(CanvasProperty, "WorkspaceCanvasBrush");
            SetResourceReference(SheetProperty, "WorkspacePaperBrush");
            SetResourceReference(SheetInkProperty, "WorkspacePaperInk");
            SetResourceReference(SheetDimInkProperty, "WorkspacePaperDimensions");
            SetResourceReference(InkProperty, "DesktopDrawingInk");
            SetResourceReference(DimInkProperty, "DesktopDrawingDimensions");
        }

        static DependencyProperty BrushProperty(string name) => DependencyProperty.Register(name, typeof(Brush),
            typeof(DrawingSurface), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

        public void Fit()
        {
            zoom = 1;
            pan = new();
            ZoomChanged?.Invoke(zoom);
            InvalidateVisual();
        }

        public void ZoomBy(double factor, Vector at = default)
        {
            double next = Math.Clamp(zoom * factor, .25, 20);
            pan = at - (at - pan) * (next / zoom);
            zoom = next;
            ZoomChanged?.Invoke(zoom);
            InvalidateVisual();
        }

        public void PanBy(Key direction)
        {
            pan += direction switch
            {
                Key.Left => new Vector(-24, 0), Key.Right => new Vector(24, 0),
                Key.Up => new Vector(0, -24), _ => new Vector(0, 24)
            };
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle((Brush)GetValue(ShowPaper ? CanvasProperty : PaperProperty), null, new Rect(RenderSize));
            if (Drawing is not { } drawing || RenderSize.Width < 1 || RenderSize.Height < 1) return;
            var bounds = drawing.Bounds;
            double scale = Math.Min(Math.Max(1, RenderSize.Width - 48) / Math.Max(1, bounds.Width),
                Math.Max(1, RenderSize.Height - 48) / Math.Max(1, bounds.Height)) * zoom;
            Point origin = new(RenderSize.Width / 2 + pan.X, RenderSize.Height / 2 + pan.Y);
            Point P(Point2 point) => new(origin.X + (point.X - (bounds.MinX + bounds.MaxX) / 2) * scale,
                origin.Y - (point.Y - (bounds.MinY + bounds.MaxY) / 2) * scale);

            if (ShowPaper)
            {
                // A neutral preview backing, not a fabricated export frame or A4 sheet.
                var topLeft = P(new Point2(bounds.MinX, bounds.MaxY));
                var bottomRight = P(new Point2(bounds.MaxX, bounds.MinY));
                var sheet = new Rect(topLeft, bottomRight);
                sheet.Inflate(12 * zoom, 12 * zoom);
                dc.DrawRectangle((Brush)GetValue(SheetProperty), null, sheet);
            }
            var solid = new Pen((Brush)GetValue(ShowPaper ? SheetInkProperty : InkProperty), 1.1);
            var dimension = new Pen((Brush)GetValue(ShowPaper ? SheetDimInkProperty : DimInkProperty), .85);
            var hidden = new Pen((Brush)GetValue(ShowPaper ? SheetDimInkProperty : DimInkProperty), .9) { DashStyle = DashStyles.Dash };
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
                            FlowDirection.LeftToRight, new Typeface(DesktopChrome.FontStack),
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
            HandleWheel(e.Delta, (Keyboard.Modifiers & ModifierKeys.Control) != 0, at);
            e.Handled = true;
        }

        internal void HandleWheel(int delta, bool control, Vector at = default)
        {
            if (control)
            {
                wheelRemainder = 0;
                if (Drawing != null && delta != 0) ZoomBy(Math.Pow(delta > 0 ? 1.1 : 0.9, Math.Abs(delta) / 120d), at);
                return;
            }
            // Windows reports 120 per wheel notch; accumulate high-resolution input.
            if (Math.Sign(wheelRemainder) != Math.Sign(delta)) wheelRemainder = 0;
            wheelRemainder += delta;
            int steps = wheelRemainder / 120;
            wheelRemainder %= 120;
            if (steps != 0) PageStepRequested?.Invoke(-steps);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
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
