using System.Windows;
using System.Windows.Media;

namespace SolidCraftCsvTool;

internal static class ThemeResources
{
    // Replace one dictionary per preview, not hundreds of live resources one by one.
    // The native Fluent styles continue to own control templates, focus and keyboard behavior.
    public static ResourceDictionary Create(string theme, bool dark, bool highContrast)
    {
        var resources = new ResourceDictionary();
        var p = new ThemePalette(theme, dark);
        void Set(ThemeColor color, Brush? system, params string[] keys)
        {
            // In Windows contrast themes, leave native Fluent resources entirely to the OS.
            if (highContrast && system == null) return;
            var brush = highContrast ? system! : new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            if (!highContrast) brush.Freeze();
            foreach (string key in keys) resources.Add(key, brush);
        }

        Set(p.Window, SystemColors.WindowBrush, "DesktopBackgroundBrush");
        Set(p.Surface, SystemColors.WindowBrush, "DesktopSurfaceBrush");
        Set(p.Alternate, SystemColors.WindowBrush, "DesktopRowAlternateBrush");
        Set(p.Header, SystemColors.WindowBrush, "DesktopHeaderBrush");
        Set(p.Text, SystemColors.WindowTextBrush, "DesktopTextBrush");
        Set(p.Secondary, SystemColors.WindowTextBrush, "DesktopSecondaryBrush", "TabUnselectedForegroundBrush");
        Set(p.Border, SystemColors.WindowTextBrush, "DesktopBorderBrush");
        Set(p.PinTile, SystemColors.HighlightBrush, "DesktopPinTileBrush");
        Set(p.PinInk, SystemColors.HighlightTextBrush, "DesktopPinInkBrush");
        Set(p.CheckFill, SystemColors.HighlightBrush, "DesktopGridCheckFillBrush");
        Set(p.CheckMark, SystemColors.HighlightTextBrush, "DesktopGridCheckMarkBrush");
        Set(p.Selection, SystemColors.HighlightBrush, "GridSelectionBackgroundBrush", "TabSelectedBackgroundBrush");
        Set(p.Text, SystemColors.HighlightTextBrush, "GridSelectionForegroundBrush");
        Set(p.Focus, SystemColors.HighlightTextBrush, "GridSelectionBorderBrush", "TabSelectedBorderBrush");
        Set(p.Focus, SystemColors.HighlightBrush, "GridCurrentCellBorderBrush");
        Set(p.Focus, SystemColors.HotTrackBrush, "TabIndicatorBrush");
        Set(p.Grid, SystemColors.WindowTextBrush, "GridCellBorderBrush");
        Set(p.Control, SystemColors.ControlBrush, "GridActionBackgroundBrush", "WorkspaceControlBrush");
        Set(p.Text, SystemColors.ControlTextBrush, "GridActionForegroundBrush");
        Set(p.Hover, SystemColors.ControlBrush, "TabHoverBackgroundBrush", "WorkspaceControlHoverBrush");
        Set(p.Pressed, SystemColors.ControlBrush, "WorkspaceControlPressedBrush");
        Set(p.Canvas, SystemColors.WindowBrush, "WorkspaceCanvasBrush");
        Set(p.Accent, SystemColors.HighlightBrush, "WorkspacePrimaryBrush");
        Set(p.OnAccent, SystemColors.HighlightTextBrush, "WorkspacePrimaryTextBrush");
        Set(p.AccentHover, SystemColors.HighlightBrush, "WorkspacePrimaryHoverBrush");
        Set(p.AccentPressed, SystemColors.HighlightBrush, "WorkspacePrimaryPressedBrush");
        Set(p.Muted, SystemColors.GrayTextBrush, "WorkspaceMutedBrush");

        // Drawing/annotation inks remain independent of UI accent and never enter the exporters.
        Set(theme == ThemePalette.Classic ? dark ? 0x181818 : 0xFFFFFF : p.Canvas,
            SystemColors.WindowBrush, "DesktopDrawingBackground");
        Set(dark ? 0xE5E7EB : 0x212733, SystemColors.WindowTextBrush, "DesktopDrawingInk");
        Set(dark ? 0x9EC9FF : 0x355579, SystemColors.WindowTextBrush, "DesktopDrawingDimensions");

        Set(p.Link, null, "HyperlinkForeground", "HyperlinkForegroundPointerOver");
        Set(p.Window, null, "WindowBackground", "TabViewBackground");
        Set(p.Surface, null, "ComboBoxDropDownBackground", "ContextMenuBackground", "FlyoutBackground", "TextControlBackgroundFocused");
        Set(p.Control, null, "ButtonBackground", "ComboBoxBackground", "TextControlBackground");
        Set(p.Border, null, "ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed",
            "ComboBoxDropDownBorderBrush", "FlyoutBorderBrush", "ContextMenuBorderBrush", "TabViewBorderBrush");
        Set(p.ControlBorder, null, "ComboBoxBorderBrush", "ComboBoxBorderBrushPointerOver", "ComboBoxBorderBrushPressed",
            "TextControlElevationBorderBrush", "TextControlBorderBrushPointerOver", "CheckBoxCheckBackgroundStrokeUnchecked");
        Set(p.Hover, null, "ButtonBackgroundPointerOver", "ComboBoxBackgroundPointerOver", "TextControlBackgroundPointerOver",
            "CheckBoxCheckBackgroundFillUncheckedPointerOver", "ListBoxItemUnselectedBackgroundPointerOverThemeBrush");
        Set(p.Pressed, null, "ButtonBackgroundPressed", "ComboBoxBackgroundPressed", "CheckBoxCheckBackgroundFillUncheckedPressed");
        Set(p.Text, null, "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed",
            "ComboBoxForeground", "ComboBoxForegroundPointerOver", "ComboBoxForegroundPressed", "ComboBoxItemForegroundSelected",
            "TextControlForeground", "TextControlForegroundFocused", "TextControlForegroundPointerOver",
            "CheckBoxForegroundUnchecked", "LabelForeground", "ContextMenuForeground", "TabViewForeground",
            "ListBoxItemForeground", "ListBoxItemSelectedForegroundThemeBrush", "DataGridRowSelectedForegroundThemeBrush");
        Set(p.Selection, null, "ComboBoxItemBackgroundSelected", "ListBoxItemSelectedBackgroundThemeBrush",
            "ListBoxItemSelectedBackgroundPointerOverThemeBrush", "DataGridRowSelectedBackgroundThemeBrush", "MenuBarItemBackgroundSelected");
        Set(p.Focus, null, "ComboBoxItemPillFillBrush", "TextControlBorderBrushFocused", "TextControlSelectionHighlightColor",
            "CheckBoxCheckBackgroundStrokeUncheckedPointerOver", "CheckBoxCheckBackgroundStrokeUncheckedPressed", "ProgressBarForeground");
        Set(p.Accent, null, "AccentButtonBackground", "AccentButtonBorderBrush");
        Set(p.AccentHover, null, "AccentButtonBackgroundPointerOver", "AccentButtonBorderBrushPointerOver");
        Set(p.AccentPressed, null, "AccentButtonBackgroundPressed", "AccentButtonBorderBrushPressed");
        Set(p.OnAccent, null, "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed");
        Set(p.CheckMark, null, "CheckBoxCheckGlyphForeground", "CheckBoxCheckGlyphForegroundPressed");
        foreach (string state in new[] { "Checked", "Indeterminate" })
            foreach (string interaction in new[] { "", "PointerOver", "Pressed" })
                Set(p.CheckFill, null, $"CheckBoxCheckBackgroundFill{state}{interaction}", $"CheckBoxCheckBackgroundStroke{state}{interaction}");
        return resources;
    }
}
