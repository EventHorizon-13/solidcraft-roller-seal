namespace SolidCraftCsvTool;

// Keep palette generation independent of WPF: the same calculations are checked on every platform.
internal readonly record struct ThemeColor(byte R, byte G, byte B)
{
    public static implicit operator ThemeColor(int rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public ThemeColor Mix(ThemeColor other, double amount)
    {
        byte Blend(int a, int b) => (byte)Math.Round(a + (b - a) * amount);
        return new(Blend(R, other.R), Blend(G, other.G), Blend(B, other.B));
    }

    static double Linear(byte value)
    {
        double s = value / 255d;
        return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4);
    }

    double Luminance => .2126 * Linear(R) + .7152 * Linear(G) + .0722 * Linear(B);

    public double Contrast(ThemeColor other)
    {
        double a = Luminance, b = other.Luminance;
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }

    public ThemeColor Readable(ThemeColor toward, double minimum, params ThemeColor[] backgrounds)
    {
        for (int step = 0; step < 100; step++)
        {
            var candidate = Mix(toward, step / 100d);
            if (backgrounds.All(bg => candidate.Contrast(bg) >= minimum)) return candidate;
        }
        return toward;
    }
}

internal sealed record Pigment(ThemeColor P100, ThemeColor P200, ThemeColor P300, ThemeColor P400,
    ThemeColor P500, ThemeColor P600, ThemeColor P700, ThemeColor P800, ThemeColor P900, ThemeColor P950);

internal sealed record ThemeChoice(string Id, string Name, Pigment? Ramp = null);

internal sealed class ThemePalette
{
    public const string Default = "paper";
    public const string Classic = "fluent";

    // RefracDraft Standard 0.8.24: 600/400 accents, 100/900 selections, neutral work surfaces.
    public static IReadOnlyList<ThemeChoice> Choices { get; } =
    [
        new(Classic, "Fluent · 经典"),
        new(Default, "Paper · 中性"),
        new("ochre", "Ochre · 赭石", new(0xFDE3D2, 0xF7C7AA, 0xEDA77B, 0xDB8954, 0xC16C32, 0xA65313, 0x8D4305, 0x6E3100, 0x502100, 0x341301)),
        new("gamboge", "Gamboge · 藤黄", new(0xF3E8CD, 0xE7D09E, 0xD7B466, 0xC49932, 0xA97E08, 0x886603, 0x755501, 0x5A4001, 0x412C01, 0x2A1B01)),
        new("malachite", "Malachite · 孔雀石绿", new(0xD8EFE4, 0xB3DECB, 0x87C9AE, 0x60B394, 0x3C997A, 0x1A7F63, 0x066B52, 0x03523F, 0x023A2C, 0x00251B)),
        new("prussian", "Prussian · 普鲁士蓝", new(0xD8ECF7, 0xB3D9ED, 0x87C2E0, 0x62AACE, 0x418FB5, 0x25769B, 0x186384, 0x0A4B67, 0x02354B, 0x012131)),
        new("lapis", "Lapis · 青金石", new(0xE2E8F9, 0xC6D2F1, 0xA7B8E4, 0x8A9FD3, 0x6F84B9, 0x586B9F, 0x485987, 0x35436A, 0x242F4D, 0x151D32)),
        new("mauve", "Mauve · 淡紫", new(0xF2E4EE, 0xE3CADE, 0xD0ACC9, 0xBB90B3, 0xA1759A, 0x875D81, 0x714C6D, 0x583954, 0x3F273C, 0x281726)),
        new("madder", "Madder · 茜草红", new(0xFEE0E5, 0xFEBFCB, 0xF898AF, 0xE77795, 0xCC597B, 0xB03F64, 0x963154, 0x752140, 0x55132D, 0x380A1C)),
        new("cinnabar", "Cinnabar · 朱砂", new(0xFFE1DA, 0xFEC2B5, 0xFE9A86, 0xF17661, 0xD65743, 0xBA3B2C, 0x9E2D21, 0x7D1D15, 0x580F0B, 0x3D0705))
    ];

    public static ThemeChoice Resolve(string? id) =>
        Choices.FirstOrDefault(theme => theme.Id == id) ?? Choices.First(theme => theme.Id == Default);

    public ThemeColor Window { get; }
    public ThemeColor Surface { get; }
    public ThemeColor Canvas { get; }
    public ThemeColor Header { get; }
    public ThemeColor Alternate { get; }
    public ThemeColor Text { get; }
    public ThemeColor Secondary { get; }
    public ThemeColor Muted { get; }
    public ThemeColor Border { get; }
    public ThemeColor Grid { get; }
    public ThemeColor Control { get; }
    public ThemeColor ControlBorder { get; }
    public ThemeColor Hover { get; }
    public ThemeColor Pressed { get; }
    public ThemeColor Accent { get; }
    public ThemeColor AccentHover { get; }
    public ThemeColor AccentPressed { get; }
    public ThemeColor OnAccent { get; }
    public ThemeColor Selection { get; }
    public ThemeColor Focus { get; }
    public ThemeColor CheckFill { get; }
    public ThemeColor CheckMark { get; }
    public ThemeColor PinTile { get; }
    public ThemeColor PinInk { get; }
    public ThemeColor Link { get; }

    public ThemePalette(string? id, bool dark)
    {
        var theme = Resolve(id);
        if (theme.Id == Classic)
        {
            Window = dark ? 0x202020 : 0xF3F3F3;
            Surface = dark ? 0x282828 : 0xFFFFFF;
            Canvas = dark ? 0x181818 : 0xE9EDF1;
            Header = dark ? 0x252525 : 0xF8F8F8;
            Alternate = dark ? 0x2D2D2D : 0xFAFAFA;
            Text = dark ? 0xF5F5F5 : 0x1B1B1B;
            Secondary = dark ? 0xC4C4C4 : 0x505050;
            Muted = dark ? 0xA1A1A1 : 0x666666;
            Border = dark ? 0x444444 : 0xDEDEDE;
            Grid = dark ? 0x393939 : 0xE9E9E9;
            Control = dark ? 0x323232 : 0xFEFEFE;
            ControlBorder = dark ? 0x646464 : 0x858585;
            Hover = dark ? 0x3D3D3D : 0xEAEAEA;
            Pressed = dark ? 0x494949 : 0xE0E0E0;
            Accent = dark ? 0x60CDFF : 0x005FB8;
            AccentHover = dark ? 0x7AD5FF : 0x0054A5;
            AccentPressed = dark ? 0x51B7E3 : 0x00478A;
            OnAccent = dark ? 0x10202A : 0xFFFFFF;
            Selection = dark ? 0x234A61 : 0xDCECFF;
            Focus = Accent;
        }
        else
        {
            Window = dark ? 0x13110F : 0xF9F5EE;
            Surface = dark ? 0x1E1C19 : 0xEFEDE9;
            Canvas = dark ? 0x13110F : 0xE5E1DD;
            Header = dark ? 0x2B2925 : 0xE5E1DD;
            Alternate = dark ? 0x24211E : 0xF4F1EB;
            Text = dark ? 0xEFEDE9 : 0x13110F;
            Secondary = dark ? 0xA8A49E : 0x5B5853;
            Muted = dark ? 0x8E8A84 : 0x75726C;
            Border = Grid = dark ? 0x423F3B : 0xD4D0CB;
            Control = Surface;
            ControlBorder = dark ? 0x75726C : 0xA8A49E;
            Hover = Header;
            Pressed = Border;
            OnAccent = dark ? 0x13110F : 0xF9F5EE;
            if (theme.Ramp is { } p)
            {
                Window = Window.Mix(dark ? p.P950 : p.P200, .05);
                Header = Header.Mix(dark ? p.P700 : p.P300, .12);
                Border = Border.Mix(dark ? p.P800 : p.P400, .12);
                Grid = Grid.Mix(dark ? p.P800 : p.P300, .08);
                ControlBorder = ControlBorder.Mix(p.P500, .10);
                Hover = Hover.Mix(dark ? p.P800 : p.P200, .10);
                Pressed = Pressed.Mix(dark ? p.P700 : p.P300, .12);
                Accent = dark ? p.P400 : p.P600;
                AccentHover = dark ? p.P300 : p.P700;
                AccentPressed = dark ? p.P400 : p.P800;
                Selection = dark ? p.P900 : p.P100;
                Focus = Accent;
            }
            else
            {
                Accent = dark ? 0xF9F5EE : 0x13110F;
                AccentHover = dark ? 0xE5E1DD : 0x2B2925;
                AccentPressed = dark ? 0xC1BDB7 : 0x423F3B;
                Selection = Border;
                Focus = dark ? 0xC1BDB7 : 0x5B5853;
            }
        }

        ThemeColor ink = dark ? 0xEFEDE9 : 0x13110F;
        Focus = Focus.Readable(ink, 3, Window, Surface, Control);
        Muted = Muted.Readable(ink, 4.5, Window, Surface, Canvas, Header, Alternate, Control);
        Secondary = Secondary.Readable(ink, 4.5, Window, Surface, Canvas, Header, Alternate, Control);

        // Keep one legible label across all three button states.
        double WorstContrast(ThemeColor label) =>
            Math.Min(label.Contrast(Accent), Math.Min(label.Contrast(AccentHover), label.Contrast(AccentPressed)));
        if (WorstContrast(OnAccent) < 4.5)
            OnAccent = WorstContrast(0x13110F) >= WorstContrast(0xFFFFFF) ? 0x13110F : 0xFFFFFF;
        ThemeColor toward = OnAccent == 0x13110F ? 0xFFFFFF : 0x13110F;
        Accent = Accent.Readable(toward, 4.5, OnAccent);
        AccentHover = AccentHover.Readable(toward, 4.5, OnAccent);
        AccentPressed = AccentPressed.Readable(toward, 4.5, OnAccent);

        // Paper uses Fluent blue so that checked/pinned states stand out from neutral text.
        ThemeColor check = theme.Ramp is { } ramp ? dark ? ramp.P400 : ramp.P600 : dark ? 0x60CDFF : 0x005FB8;
        PinTile = Window.Mix(check, dark ? .10 : .08);
        PinInk = check.Readable(Text, 4.5, Window, PinTile);
        Link = check.Readable(Text, 4.5, Window, Surface);
        CheckFill = check.Readable(dark ? 0xFFFFFF : 0, 3, Window, Surface, Alternate, Selection);
        CheckMark = CheckFill.Contrast(0xFFFFFF) >= CheckFill.Contrast(0) ? 0xFFFFFF : 0;
    }
}
