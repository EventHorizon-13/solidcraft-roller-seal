using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;

namespace SolidCraftCsvTool;

internal static class DesktopChrome
{
    public const string FontStack = "Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI";

    public static void EnableShiftWheel(DataGrid grid)
    {
        grid.PreviewMouseWheel += (_, e) => e.Handled = TryScrollGridHorizontally(grid, e.Delta, Keyboard.Modifiers);
    }

    internal static bool TryScrollGridHorizontally(DataGrid grid, int delta, ModifierKeys modifiers)
    {
        if (modifiers != ModifierKeys.Shift || delta == 0 ||
            grid.Template?.FindName("DG_ScrollViewer", grid) is not ScrollViewer { ScrollableWidth: > 0 } viewer)
            return false;

        // Positive wheel deltas move left. Keep the wheel from falling back to
        // vertical scrolling when the table is already at either horizontal edge.
        const double distancePerNotch = 96;
        double distance = distancePerNotch * delta / Mouse.MouseWheelDeltaForOneLine;
        viewer.ScrollToHorizontalOffset(Math.Clamp(viewer.HorizontalOffset - distance, 0, viewer.ScrollableWidth));
        return true;
    }

    public static void Apply(Window window)
    {
        window.FontFamily = new FontFamily(FontStack);
        window.FontSize = 13;
        window.UseLayoutRounding = true;
        window.SetResourceReference(Control.BackgroundProperty, "DesktopBackgroundBrush");
        window.SetResourceReference(Control.ForegroundProperty, "DesktopTextBrush");
    }

    public static StackPanel Header(string title, string? description = null)
    {
        var header = new StackPanel { Margin = new(14, 10, 14, 8) };
        header.Children.Add(Heading(title, 20));
        if (description != null)
        {
            var hint = Secondary(description);
            hint.Margin = new(0, 4, 0, 0);
            header.Children.Add(hint);
        }
        return header;
    }

    public static TextBlock Heading(string text, double size = 20) => new()
    {
        Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
    };

    public static TextBlock Secondary(string text)
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        label.SetResourceReference(TextBlock.ForegroundProperty, "DesktopSecondaryBrush");
        return label;
    }

    public static Border Surface(UIElement child, string brush = "DesktopSurfaceBrush")
    {
        var border = new Border { Child = child, CornerRadius = new(4), BorderThickness = new(1) };
        border.SetResourceReference(Border.BackgroundProperty, brush);
        border.SetResourceReference(Border.BorderBrushProperty, "DesktopBorderBrush");
        return border;
    }

    public static Button Button(string label, bool primary = false)
    {
        var button = new Button { Content = label, MinHeight = 28, Padding = new(10, 3, 10, 3) };
        if (primary) button.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        return button;
    }

    public static Border Footer(UIElement actions)
    {
        var footer = new Border { Child = actions, BorderThickness = new(0, 1, 0, 0), Padding = new(14, 7, 14, 7) };
        footer.SetResourceReference(Border.BorderBrushProperty, "DesktopBorderBrush");
        footer.SetResourceReference(Border.BackgroundProperty, "DesktopHeaderBrush");
        return footer;
    }

    public static DockPanel Dialog(UIElement body, UIElement actions, UIElement? header = null)
    {
        var root = new DockPanel();
        root.SetResourceReference(Panel.BackgroundProperty, "DesktopBackgroundBrush");
        if (header != null)
        {
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);
        }
        var footer = Footer(actions);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(body);
        return root;
    }

    public static Style TabStyle()
    {
        var style=new Style(typeof(TabItem));
        style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(10,4,10,7)));
        style.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderBrushProperty,Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(1,1,1,0)));
        style.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("TabUnselectedForegroundBrush")));
        style.Setters.Add(new Setter(Control.FontWeightProperty,FontWeights.Normal));

        style.Setters.Add(new Setter(Control.FocusVisualStyleProperty,new DynamicResourceExtension("DefaultControlFocusVisualStyle")));
        var border=new FrameworkElementFactory(typeof(Border),"TabBorder");
        border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));
        var panel=new FrameworkElementFactory(typeof(Grid));
        var content=new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.ContentSourceProperty,"Header");
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Center);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty,VerticalAlignment.Center);
        content.SetValue(FrameworkElement.MarginProperty,new TemplateBindingExtension(Control.PaddingProperty));
        panel.AppendChild(content);
        var indicator=new FrameworkElementFactory(typeof(Border),"SelectionIndicator");
        indicator.SetValue(Border.HeightProperty,3d);
        indicator.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Stretch);
        indicator.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Bottom);
        indicator.SetResourceReference(Border.BackgroundProperty,"TabIndicatorBrush");
        indicator.SetValue(UIElement.VisibilityProperty,Visibility.Collapsed);
        panel.AppendChild(indicator);border.AppendChild(panel);

        var template=new ControlTemplate(typeof(TabItem)){VisualTree=border};
        var showIndicator=new Trigger{Property=TabItem.IsSelectedProperty,Value=true};
        showIndicator.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Visible,"SelectionIndicator"));
        template.Triggers.Add(showIndicator);
        style.Setters.Add(new Setter(Control.TemplateProperty,template));

        var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};
        hover.Setters.Add(new Setter(Control.BackgroundProperty,new DynamicResourceExtension("TabHoverBackgroundBrush")));
        style.Triggers.Add(hover);
        var selected=new Trigger{Property=TabItem.IsSelectedProperty,Value=true};
        selected.Setters.Add(new Setter(Control.BackgroundProperty,new DynamicResourceExtension("TabSelectedBackgroundBrush")));
        selected.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("GridSelectionForegroundBrush")));
        selected.Setters.Add(new Setter(Control.BorderBrushProperty,new DynamicResourceExtension("TabSelectedBorderBrush")));
        selected.Setters.Add(new Setter(Control.FontWeightProperty,FontWeights.SemiBold));
        style.Triggers.Add(selected);
        return style;
    }
    public static void Notice(Window owner, string title, string message, bool warning = false,
        string? secondaryLabel = null, Action? secondaryAction = null, string closeLabel = "确定")
    {
        var dialog = new Window
        {
            Owner = owner, Title = title, Width = Math.Min(540, SystemParameters.WorkArea.Width),
            SizeToContent = SizeToContent.Height, MaxHeight = SystemParameters.WorkArea.Height * .85,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
        };
        Apply(dialog);
        var body = new StackPanel { Margin = new(20, 18, 20, 18) };
        var heading = Heading(title);
        if (warning)
        {
            var headingRow = new DockPanel();
            var icon = new TextBlock { Text = "\uE7BA", FontSize = 18, Margin = new(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "DesktopIconFont");
            DockPanel.SetDock(icon, Dock.Left);
            headingRow.Children.Add(icon);
            headingRow.Children.Add(heading);
            body.Children.Add(headingRow);
        }
        else body.Children.Add(heading);
        var details = new TextBox
        {
            Text = message, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
            Padding = new(0), Margin = new(0, 8, 0, 0), BorderThickness = new(0),
            Background = Brushes.Transparent, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = Math.Max(80, dialog.MaxHeight - 160)
        };
        AutomationProperties.SetName(details, "详细信息");
        body.Children.Add(details);
        var close = Button(closeLabel, primary: true);
        close.IsDefault = close.IsCancel = true;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Click += (_, _) => dialog.Close();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (secondaryLabel != null && secondaryAction != null)
        {
            var secondary = Button(secondaryLabel);
            secondary.Margin = new(0, 0, 8, 0);
            secondary.Click += (_, _) => { dialog.Close(); secondaryAction(); };
            actions.Children.Add(secondary);
        }
        actions.Children.Add(close);
        dialog.Content = Dialog(body, actions);
        dialog.ShowDialog();
    }
}
