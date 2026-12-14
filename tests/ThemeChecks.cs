using SolidCraftCsvTool;

internal static class ThemeChecks
{
    public static void Run()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("Theme: " + reason);
        }

        // RefracDraft Standard light/dark accents and selection backgrounds (not derived from the C# ramps).
        (string Id, int Light, int Dark, int SelectedLight, int SelectedDark)[] expected =
        [
            ("fluent",    0x005FB8, 0x60CDFF, 0xDCECFF, 0x234A61),
            ("paper",     0x13110F, 0xF9F5EE, 0xD4D0CB, 0x423F3B),
            ("ochre",     0xA65313, 0xDB8954, 0xFDE3D2, 0x502100),
            ("gamboge",   0x886603, 0xC49932, 0xF3E8CD, 0x412C01),
            ("malachite", 0x1A7F63, 0x60B394, 0xD8EFE4, 0x023A2C),
            ("prussian",  0x25769B, 0x62AACE, 0xD8ECF7, 0x02354B),
            ("lapis",     0x586B9F, 0x8A9FD3, 0xE2E8F9, 0x242F4D),
            ("mauve",     0x875D81, 0xBB90B3, 0xF2E4EE, 0x3F273C),
            ("madder",    0xB03F64, 0xE77795, 0xFEE0E5, 0x55132D),
            ("cinnabar",  0xBA3B2C, 0xF17661, 0xFFE1DA, 0x580F0B)
        ];
        Check(ThemePalette.Choices.Select(c => c.Id).SequenceEqual(expected.Select(e => e.Id)), "choices/order");
        Check(ThemePalette.Resolve(null).Id == "paper" && ThemePalette.Resolve("unknown").Id == "paper", "invalid theme fallback");
        foreach (var e in expected)
        foreach (bool dark in new[] { false, true })
        {
            var p = new ThemePalette(e.Id, dark);
            string label = $"{e.Id} {(dark ? "dark" : "light")}";
            Check(p.Accent == (dark ? e.Dark : e.Light), $"{label} primary fill");
            Check(p.Selection == (dark ? e.SelectedDark : e.SelectedLight), $"{label} selection");
            Check(p.Surface == (e.Id == "fluent" ? dark ? 0x282828 : 0xFFFFFF : dark ? 0x1E1C19 : 0xEFEDE9),
                $"{label} neutral panel");
            if (e.Id == "paper") Check(p.CheckFill == (dark ? 0x60CDFF : 0x005FB8), $"{label} pin color");
            foreach (var fill in new[] { p.Accent, p.AccentHover, p.AccentPressed })
                Check(fill.Contrast(p.OnAccent) >= 4.5, $"{label} primary text");
            foreach (var bg in new[] { p.Window, p.Surface, p.Alternate, p.Canvas, p.Control, p.Header })
                Check(p.Text.Contrast(bg) >= 4.5 && p.Secondary.Contrast(bg) >= 4.5 && p.Muted.Contrast(bg) >= 4.5,
                    $"{label} ordinary, secondary or muted text");
            Check(p.Text.Contrast(p.Selection) >= 4.5 && p.Text.Contrast(p.Hover) >= 4.5 && p.Text.Contrast(p.Pressed) >= 4.5,
                $"{label} interactive text");
            Check(p.PinTile != p.Window && p.PinInk.Contrast(p.PinTile) >= 4.5 && p.Link.Contrast(p.Surface) >= 4.5,
                $"{label} pin tile and links");
            Check(p.CheckMark.Contrast(p.CheckFill) >= 4.5, $"{label} check mark");
            foreach (var bg in new[] { p.Window, p.Surface, p.Alternate, p.Selection })
                Check(p.CheckFill.Contrast(bg) >= 3, $"{label} checkbox");
            foreach (var bg in new[] { p.Window, p.Surface, p.Control })
                Check(p.Focus.Contrast(bg) >= 3, $"{label} keyboard focus");
        }
        Console.WriteLine("PASS: RefracDraft 10 themes x light/dark, palette fallbacks and contrast");
    }
}
