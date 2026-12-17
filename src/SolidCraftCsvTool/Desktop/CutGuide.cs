using System.Globalization;

namespace SolidCraftCsvTool;

// UI-only. A proposed profile is never a saved cut. Read() and MachiningPlan still
// validate the actual grid contents on OK, independently of this illustration.
internal sealed record CutGuide(ProfileCut Profile, string Missing, string? Error, string Description, string Limits)
{
    public bool CanFill => Missing.Length > 0 && Error == null;
    public bool IsExample => Error != null || Missing.Length > 0;

    public static string Required(CutKind kind) => kind switch
    {
        CutKind.Notch => "abcd", CutKind.SlopedStep => "abc", _ => "ab"
    };

    public double Value(char key) => key switch
    {
        'a' => Profile.A, 'b' => Profile.B, 'c' => Profile.C, 'd' => Profile.D,
        _ => throw new ArgumentOutOfRangeException(nameof(key))
    };

    // 0 right, 1 top, 2 left, 3 bottom. Use one dimension lane per side, also
    // for d=0 where the two real extension points deliberately coincide.
    static int Side(int direction, int rotation, bool mirror) =>
        ((mirror && direction % 2 == 0 ? direction + 2 : direction) + rotation / 90) % 4;

    public int DimensionSide(char key)
    {
        int side = (Profile.Kind, key) switch
        {
            (CutKind.Notch, 'a') => 2, (CutKind.Notch, 'b') => 3, (CutKind.Notch, 'd') => 1,
            (CutKind.Bevel, 'a') => 1, (CutKind.SlopedStep, 'b') => 1,
            (_, 'a') => 3, (_, 'b') => 2, _ => 0
        };
        return Side(side, Profile.Rotation, Profile.Mirror);
    }

    public static CutGuide Create((double U, double V, double Thickness) size, CutKind kind, int rotation,
        bool mirror, string a, string b, string c, string d, string depth)
    {
        if (!Enum.IsDefined(kind) || rotation is not (0 or 90 or 180 or 270))
            throw new InvalidDataException("请选择切口类型及有效的旋转方向。");
        var (w, h) = rotation is 90 or 270 ? (size.V, size.U) : (size.U, size.V);
        string required = Required(kind);
        string missing = "";
        string? error = null;
        double? Read(char key, string text)
        {
            if (!required.Contains(key)) return null;
            if (string.IsNullOrWhiteSpace(text)) { missing += key; return null; }
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number))
                return number;
            error ??= $"{key} 请输入有效数字。";
            return null;
        }
        var a0 = Read('a', a);
        var b0 = Read('b', b);
        var c0 = Read('c', c);
        var d0 = Read('d', d);

        // Prefer tidy millimetres, but never round onto an excluded endpoint.
        static double Suggest(double desired, double limit, double lower = 0)
        {
            double value = desired > lower && desired < limit ? desired : lower + (limit - lower) / 2;
            double rounded = Math.Round(value, 2);
            return rounded > lower && rounded < limit ? rounded : value;
        }
        ProfileCut Propose(double? aa = null, double? bb = null, double? cc = null, double? dd = null)
        {
            if (kind == CutKind.Notch)
            {
                double x = bb ?? Suggest(w * .15, Math.Min(w, w + (dd ?? 0)), Math.Max(0, dd ?? 0));
                return new(kind, aa ?? Suggest(h * .25, h - (cc ?? 0)), x,
                    cc ?? Suggest(h * .2, h - (aa ?? 0)), dd ?? Suggest(x / 2, x), rotation, mirror);
            }
            bool sloped = kind == CutKind.SlopedStep;
            return new(kind, aa ?? Suggest(w * .15, sloped ? w - (bb ?? 0) : w),
                bb ?? (sloped ? Suggest(w * .2, w - (aa ?? 0)) : Suggest(h * .2, h)),
                sloped ? cc ?? Suggest(h * .2, h) : 0, Rotation: rotation, Mirror: mirror);
        }

        // Axis directions after horizontal mirroring followed by CCW rotation.
        string[] directions = ["右", "上", "左", "下"];
        string Dir(int direction) => directions[Side(direction, rotation, mirror)];
        string description = kind switch
        {
            CutKind.Step => $"a 从{Dir(2)}边切入，b 从{Dir(3)}边切入。",
            CutKind.Bevel => $"a 沿{Dir(1)}边、b 沿{Dir(2)}边，从同一角量起。",
            CutKind.SlopedStep => $"a {Dir(3)}边保留长度，b 从{Dir(0)}边切入，c 从{Dir(1)}边量到台阶。",
            _ => $"a 从{Dir(3)}边到槽口，b 从{Dir(2)}边切入，c {(rotation is 90 or 270 ? "槽宽" : "槽高")}。d 是{Dir(1)}段相对槽底的偏移，正向{Dir(2)}、负向{Dir(0)}，0 齐平。"
        };
        static string F(double n) => n.ToString("G12", CultureInfo.InvariantCulture);
        string limits = kind switch
        {
            CutKind.Notch => $"a、c > 0，a+c < {F(h)}；0 < b < {F(w)}；" +
                (b0 is > 0 && b0 < w ? $"{F(b0.Value - w)} < d ≤ {F(b0.Value)}" : $"b−{F(w)} < d ≤ b"),
            CutKind.SlopedStep => $"a、b > 0，a+b < {F(w)}；0 < c < {F(h)}",
            CutKind.Bevel => $"0 < a ≤ {F(w)}，0 < b ≤ {F(h)}，不能同时取上限",
            _ => $"0 < a < {F(w)}，0 < b < {F(h)}"
        };

        // The authoritative polygon validator decides validity. Explain its
        // rejection in terms of the entered dimensions, never the sample values.
        string ExplainLimit()
        {
            foreach (var (key, number) in new[] { ("a", a0), ("b", b0), ("c", c0) })
                if (number is <= 0) return $"{key} = {F(number.Value)}，须大于 0。";
            double maxA = kind == CutKind.Notch ? h : w;
            double maxB = kind is CutKind.SlopedStep or CutKind.Notch ? w : h;
            bool bevel = kind == CutKind.Bevel;
            string relation = bevel ? "不大于" : "小于";
            if (a0 is double x && (bevel ? x > maxA : x >= maxA))
                return $"a = {F(x)}，须{relation} {F(maxA)} mm。";
            if (b0 is double y && (bevel ? y > maxB : y >= maxB))
                return $"b = {F(y)}，须{relation} {F(maxB)} mm。";
            if (bevel) return $"a、b 不能同时取上限 {F(w)}、{F(h)} mm。";
            if (kind == CutKind.SlopedStep && a0 is double a1 && b0 is double b1 && b1 >= w - a1)
                return $"a+b = {F(a1 + b1)}，须小于 {F(w)} mm；保持 a 时，b 须小于 {F(w - a1)} mm。";
            if (kind == CutKind.Notch && a0 is double a2 && c0 is double c2 && c2 >= h - a2)
                return $"a+c = {F(a2 + c2)}，须小于 {F(h)} mm；保持 a 时，c 须小于 {F(h - a2)} mm。";
            if (c0 is double z && z >= h) return $"c = {F(z)}，须小于 {F(h)} mm。";
            if (kind == CutKind.Notch && d0 is double offset)
                return b0 is double b2
                    ? $"d = {F(offset)}，当前须满足 {F(b2 - w)} < d ≤ {F(b2)} mm。"
                    : $"d = {F(offset)}，须在 −{F(w)} 与 {F(w)} mm 之间才能补 b。";
            return $"尺寸超限：{limits}。";
        }

        var profile = Propose(a0, b0, c0, d0);
        if (error == null)
        {
            try { _ = MachiningPlan.CutPolygon(size.U, size.V, profile); }
            catch (InvalidDataException) { error = ExplainLimit(); }
        }
        if (error != null) profile = Propose(); // Illustrate the kind, not a silently clamped version of the user's part.
        if (!string.IsNullOrWhiteSpace(depth) &&
            (!double.TryParse(depth, NumberStyles.Float, CultureInfo.InvariantCulture, out double z) ||
             !double.IsFinite(z) || z <= 0 || z >= size.Thickness))
            error ??= $"切深须大于 0 且小于 {F(size.Thickness)} mm，贯通留空。";
        return new(profile, missing, error, description, limits);
    }
}
