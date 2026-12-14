using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SolidCraftCsvTool;

public enum MachiningFace { Front, Top, Left }
public enum CutKind { Step, Notch, Bevel, SlopedStep }
public enum HoleKind { Through, RoundCounterbore, SquareCounterbore }
public sealed record ProfileCut(CutKind Kind, double A, double B = 0, double C = 0, double D = 0,
    int Rotation = 0, bool Mirror = false, double? Depth = null, bool FromOpposite = false);
public sealed record FaceCut(MachiningFace Face, ProfileCut Profile);
public sealed record HoleArray(MachiningFace Face, HoleKind Kind, double U, double V, double Diameter,
    double PocketSize = 0, double Depth = 0, double Radius = 0,
    int Columns = 1, int Rows = 1, double PitchU = 0, double PitchV = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Horizontal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Diameters = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AutoHorizontal = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Vertical = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? PocketHeight = null)
{
    [JsonIgnore] public double PocketWidth => PocketSize;
    [JsonIgnore] public double EffectivePocketHeight => Kind == HoleKind.SquareCounterbore ? PocketHeight ?? PocketSize : PocketSize;
}

public sealed record RollerStep(double Diameter, double Depth, bool FromBack = false)
{
    [JsonIgnore] public string Side => FromBack ? "背面" : "正面";
}

public sealed record CustomMachining(double?[]? RollerDistances = null, FaceCut[]? Cuts = null, HoleArray[]? Holes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? RollerDiameters = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double?[]? RollerChain = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? RollerOffsets = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RollerStep? Step = null)
{
    public const string Column = "非标加工";
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    [JsonIgnore]
    public bool HasCustomDistances => RollerDistances?.Any(value => value.HasValue) == true;
    [JsonIgnore]
    public bool IsEmpty => Step is null && !HasCustomDistances && RollerChain is null && RollerDiameters is null && RollerOffsets is null && Cuts is not { Length: > 0 } && Holes is not { Length: > 0 };

    public static CustomMachining Read(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new();
        try { return JsonSerializer.Deserialize<CustomMachining>(text, Json) ?? throw new JsonException(); }
        catch (JsonException ex) { throw new InvalidDataException("非标加工数据格式无效。", ex); }
    }

    public string Write() => IsEmpty ? "" : JsonSerializer.Serialize(this, Json);

    internal static string FaceName(MachiningFace face) => face switch
    {
        MachiningFace.Front => "主视图",
        MachiningFace.Top => "上视图",
        _ => "左视图"
    };
    internal static readonly string[] CutNames = ["台阶", "凹槽", "斜切角", "斜切台阶"];
    internal static readonly string[] HoleNames = ["圆形通孔", "圆形沉孔", "方形沉孔"];

    internal IEnumerable<string> DrawingNotes()
    {
        static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        foreach (var entry in Cuts ?? [])
        {
            var p = entry.Profile;
            // A through step or bevel is fully defined by its on-view dimensions.
            // Keep notes for blind machining and complex contours.
            if (p.Depth is null && p.Kind is CutKind.Step or CutKind.Bevel) continue;
            double[] dimensions = p.Kind switch
            {
                CutKind.Step => [p.A, p.B],
                CutKind.Notch => [p.A, p.B, p.C, p.D],
                CutKind.Bevel => [p.A, p.B],
                _ => [p.A, p.B, p.C]
            };
            string sizes = string.Join("  ", dimensions.Select((size, i) => $"{(char)('a' + i)}={N(size)}"));
            string depth = p.Depth is double d ? $"  深 {N(d)}（{(p.FromOpposite ? "对侧" : "本侧")}）" : "  贯通";
            yield return $"{FaceName(entry.Face)}  {CutNames[(int)p.Kind]}  {sizes}  转 {p.Rotation}°" + (p.Mirror ? "  镜像" : "") + depth;
        }

    }

}

internal static class MachiningList
{
    public static double[] Read(string input, string label) =>
        Expand(input, label, 500, allowDefault: false).Select(value => value!.Value).ToArray();

    public static double?[] ReadChain(string input) => Expand(input, "辊孔孔距链", 501, allowDefault: true);

    static double?[] Expand(string input, string label, int limit, bool allowDefault)
    {
        var values = new List<double?>();
        foreach (string item in input.Split([',', '，', '、'], StringSplitOptions.TrimEntries))
        {
            string token = item.Replace('×', '*').Replace('＊', '*');
            if (allowDefault && token == "*")
            {
                if (values.Count == limit) throw new InvalidDataException($"{label}最多允许 {limit} 项。");
                values.Add(null);
                continue;
            }
            var bits = token.Split('*', StringSplitOptions.TrimEntries);
            int count = 1;
            if (bits.Length > 2 || (bits.Length == 2 &&
                (!int.TryParse(bits[1], NumberStyles.None, CultureInfo.InvariantCulture, out count) || count < 1)))
                throw new InvalidDataException($"{label}中的“{item}”格式无效。请用数值*次数，例如 120*3。");
            if (!double.TryParse(bits[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
                throw new InvalidDataException($"{label}中的“{item}”不是有效数值。");
            if (count > limit - values.Count) throw new InvalidDataException($"{label}展开后最多允许 {limit} 项。");
            values.AddRange(Enumerable.Repeat((double?)value, count));
        }
        return values.ToArray();
    }

    public static string Display(IEnumerable<double?> values)
    {
        var parts = new List<string>();
        foreach (var range in values.ChunkRuns())
        {
            string value = range.Value?.ToString("G", CultureInfo.InvariantCulture) ?? "*";
            if (range.Value == null)
                parts.AddRange(Enumerable.Repeat("*", range.Count));
            else
                parts.Add(range.Count == 1 ? value : $"{value}*{range.Count}");
        }
        return string.Join(", ", parts);
    }

    static IEnumerable<(double? Value, int Count)> ChunkRuns(this IEnumerable<double?> values)
    {
        using var enumerator = values.GetEnumerator();
        if (!enumerator.MoveNext()) yield break;
        double? value = enumerator.Current;
        int count = 1;
        while (enumerator.MoveNext())
        {
            if (value == enumerator.Current) { count++; continue; }
            yield return (value, count);
            value = enumerator.Current;
            count = 1;
        }
        yield return (value, count);
    }
}

internal sealed record DrillPoint(Point2 Center, double Diameter);

internal sealed class MachiningPlan
{
    public double Height { get; }
    public double Width { get; }
    public double Diameter { get; }
    public double Length { get; }
    public bool LeftHalf { get; }
    public bool RightHalf { get; }
    public double[] Distances { get; }
    public double[] RollerCenters { get; }
    public double[] RollerDiameters { get; }
    public double[] RollerOffsets { get; }
    public RollerStep? Step { get; }
    public (double Width, double Depth)? Socket { get; set; }
    public (double Width, double Depth)? Tongue { get; set; }
    public double CountForTemplate => RollerCenters.Length - (LeftHalf ? .5 : 0) - (RightHalf ? .5 : 0);
    public bool DefinesRollerLayout { get; }
    public bool UsesExplicitRollerMarks { get; }
    public bool HasCustomRollers { get; }
    public IReadOnlyList<(FaceCut Cut, Point2[] Points)> Cuts { get; }
    public IReadOnlyList<HoleArray> Holes { get; }

    public MachiningPlan(PreparedRow row)
    {
        double Get(string name) => double.Parse(row.Parameters[name], CultureInfo.InvariantCulture);
        Width = Get("密封宽度");
        Height = Get("实体高度");
        Diameter = Get("辊径");
        double pitch = Get("辊距");
        var custom = row.Machining ?? new();
        bool standardLeft = Get("左半孔开关") == 1;
        bool standardRight = Get("右半孔开关") == 1;
        DefinesRollerLayout = custom.RollerChain is not null;
        Step = custom.Step;
        UsesExplicitRollerMarks = Step != null || DefinesRollerLayout || custom.RollerOffsets is not null;
        HasCustomRollers = UsesExplicitRollerMarks || custom.HasCustomDistances || custom.RollerDiameters is not null;

        int count;
        if (custom.RollerChain is { } chain)
        {
            if (chain.Length is < 2 or > 501)
                throw new InvalidDataException("辊孔孔距链须包含两个端距，可设置 1 至 500 个辊孔。");
            count = chain.Length - 1;
            Distances = chain.Select((value, index) => value ?? (index == 0 ? (standardLeft ? 0 : pitch / 2) :
                index == count ? (standardRight ? 0 : pitch / 2) : pitch)).ToArray();
            LeftHalf = Distances[0] == 0;
            RightHalf = Distances[^1] == 0;
        }
        else
        {
            LeftHalf = standardLeft;
            RightHalf = standardRight;
            double total = Math.Floor(Get("孔数")) + (LeftHalf || RightHalf ? 1 : 0);
            if (total > 500) throw new InvalidDataException("非标加工最多支持 500 个辊孔。");
            count = (int)total;
            Distances = Enumerable.Repeat(pitch, count + 1).ToArray();
            Distances[0] = LeftHalf ? 0 : pitch / 2;
            Distances[^1] = RightHalf ? 0 : pitch / 2;
            if (custom.RollerDistances is { Length: > 0 } legacy && legacy.Length != count + 1)
                throw new InvalidDataException($"需要 {count + 1} 段距离（左端距、相邻孔中心距、右端距）。孔数或半孔设置改变后请重新确认。");
            if (custom.HasCustomDistances)
                for (int i = 0; i < Distances.Length; i++)
                {
                    double distance = custom.RollerDistances![i] ?? Distances[i];
                    bool half = i == 0 && LeftHalf || i == count && RightHalf;
                    if (half ? distance != 0 : distance <= 0)
                        throw new InvalidDataException(half ? "半孔中心必须落在端面，端距为 0。"
                            : $"第 {i + 1} 段距离必须大于 0。");
                    Distances[i] = distance;
                }
        }
        if (Distances.Any(d => !double.IsFinite(d)))
            throw new InvalidDataException("辊孔各段距离须为有限数值。");
        if (Distances.Skip(1).Take(Math.Max(0, count - 1)).Any(d => d <= 0))
            throw new InvalidDataException("相邻辊孔中心距必须大于 0。只有首尾端距允许填 0 或负数。");

        RollerCenters = new double[count];
        double x = 0;
        for (int i = 0; i < count; i++) RollerCenters[i] = x += Distances[i];
        Length = x + Distances[^1];
        if (!double.IsFinite(Length) || Length <= 0) throw new InvalidDataException("基体长度必须大于 0。");
        RollerDiameters = ExpandDiameters(custom.RollerDiameters ?? [Diameter], count, "辊孔");
        RollerOffsets = ExpandPerRoller(custom.RollerOffsets ?? [0], count, "辊孔圆心上下偏移");
        if (UsesExplicitRollerMarks || custom.RollerDiameters is not null) ValidateRollers(RollerDiameters);
        if (Step is { } step)
        {
            if (!double.IsFinite(step.Depth) || step.Depth <= 0 || step.Depth >= Width)
                throw new InvalidDataException($"变径深度必须大于 0 且小于密封宽度 {Width:g} mm。");
            if (!double.IsFinite(step.Diameter) || step.Diameter <= RollerDiameters.Max())
                throw new InvalidDataException("变径大径必须大于所有辊孔的小径。");
            ValidateRollers(Enumerable.Repeat(step.Diameter, count).ToArray());
        }

        Cuts = (custom.Cuts ?? []).Select(cut =>
        {
            if (cut?.Profile == null) throw new InvalidDataException("缺少异形切参数。");
            var (w, h, thickness) = Size(cut.Face);
            if (cut.Profile.Depth is double depth && (!double.IsFinite(depth) || depth <= 0 || depth >= thickness))
                throw new InvalidDataException($"{CustomMachining.FaceName(cut.Face)}的盲切深度必须大于 0 且小于 {thickness:g} mm。贯通切留空。");
            return (cut, CutPolygon(w, h, cut.Profile));
        }).ToArray();
        Holes = custom.Holes ?? [];
        var occupied = new HashSet<(MachiningFace Face, Point2 Center)>();
        foreach (var hole in Holes)
        {
            var points = DrillPoints(hole);
            foreach (var drill in points)
            {
                var center = drill.Center;
                string position = $"{CustomMachining.FaceName(hole.Face)} 左距 {center.X:g}、下距 {center.Y:g}";
                if (!occupied.Add((hole.Face, center)))
                    throw new InvalidDataException($"{position} 的孔位重复。");
                double z = hole.Face == MachiningFace.Front ? center.Y - Height : 0;
                if (RollerCenters.Where((x, i) =>
                    Math.Pow(x - center.X, 2) + Math.Pow(RollerOffsets[i] - z, 2) <= Math.Pow(OpeningDiameter(i, hole.Face, center.Y) / 2, 2)).Any())
                    throw new InvalidDataException($"{position} 的孔中心落在辊孔开口内。");
            }
        }
    }

    double OpeningDiameter(int i, MachiningFace face, double y)
    {
        if (Step is null) return RollerDiameters[i];
        double fromFront = face == MachiningFace.Top ? y : 0;
        return (Step.FromBack ? Width - fromFront : fromFront) <= Step.Depth
            ? Step.Diameter : RollerDiameters[i];
    }

    static double[] ExpandPerRoller(double[] values, int count, string label)
    {
        if (count == 0 && values.Length == 1 && values[0] == 0) return [];
        if (count < 1 || (values.Length != 1 && values.Length != count) || values.Any(value => !double.IsFinite(value)))
            throw new InvalidDataException($"{label}可填一个共用值，或依次填写 {count} 个数值。");
        return values.Length == 1 ? Enumerable.Repeat(values[0], count).ToArray() : values;
    }

    void ValidateRollers(double[] diameters)
    {
        for (int i = 0; i < RollerCenters.Length; i++)
        {
            double x = RollerCenters[i], z = RollerOffsets[i], radius = diameters[i] / 2;
            double outsideX = Math.Max(0, Math.Max(-x, x - Length));
            double above = Math.Max(0, z);
            if (double.Hypot(outsideX, above) >= radius)
                throw new InvalidDataException($"辊孔 {i + 1} 切不到基体，请核对端距、上下偏移和直径。");
            if (z - radius <= -Height)
                throw new InvalidDataException($"辊孔 {i + 1} 切到基体底面，请减少向下偏移或减小直径。");
            double halfWidth = Math.Sqrt(radius * radius - above * above);
            bool allowLeftOpening = i == 0 && (DefinesRollerLayout || LeftHalf);
            bool allowRightOpening = i == RollerCenters.Length - 1 && (DefinesRollerLayout || RightHalf);
            if ((!allowLeftOpening && x <= halfWidth) || (!allowRightOpening && Length - x <= halfWidth))
                throw new InvalidDataException($"辊孔 {i + 1} 会切到未指定开口的端面，请核对孔径与端距。");
            for (int j = i - 1; j >= 0; j--)
            {
                if (double.Hypot(x - RollerCenters[j], z - RollerOffsets[j]) <= radius + diameters[j] / 2)
                    throw new InvalidDataException($"辊孔 {j + 1} 和 {i + 1} 相交或相切，请核对中心距、直径与偏移。");
            }
        }
    }

    public (double U, double V, double Thickness) Size(MachiningFace face) => face switch
    {
        MachiningFace.Front => (Length, Height, Width),
        MachiningFace.Top => (Length, Width, Height),
        MachiningFace.Left => (Width, Height, Length),
        _ => throw new InvalidDataException("加工视图无效。")
    };

    // Dimension endpoints use the same local coordinate transform as CutPolygon.
    internal static (string Label, Point2 A, Point2 B)[] CutDimensions(double width, double height, ProfileCut cut)
    {
        var (a, b, c, d) = (cut.A, cut.B, cut.C, cut.D);
        var (w, h) = cut.Rotation is 90 or 270 ? (height, width) : (width, height);
        (string Label, Point2 A, Point2 B)[] segments = cut.Kind switch
        {
            CutKind.Step => [("a", new(0, 0), new(a, 0)), ("b", new(a, 0), new(a, b))],
            CutKind.Notch => [("a", new(0, 0), new(0, a)), ("b", new(0, a), new(b, a)), ("c", new(b, a), new(b, a+c)), ("d", new(b, a+c), new(b-d, a+c))],
            CutKind.Bevel => [("a", new(0, h), new(a, h)), ("b", new(0, h-b), new(0, h))],
            CutKind.SlopedStep => [("a", new(0, 0), new(a, 0)), ("b", new(w-b, h-c), new(w, h-c)), ("c", new(w, h-c), new(w, h))],
            _ => []
        };
        Point2 Transform(Point2 p)
        {
            double u = cut.Mirror ? w-p.X : p.X;
            return cut.Rotation switch
            {
                90 => new(h-p.Y,u), 180 => new(w-u,h-p.Y), 270 => new(p.Y,w-u), _ => new(u,p.Y)
            };
        }
        return segments.Select(s => (s.Label, Transform(s.A), Transform(s.B))).ToArray();
    }

    internal static Point2[] CutPolygon(double width, double height, ProfileCut cut)
    {
        var (a, b, c, d) = (cut.A, cut.B, cut.C, cut.D);
        int rotation = cut.Rotation;
        if (rotation is not (0 or 90 or 180 or 270))
            throw new InvalidDataException("异形切方向只能为 0°、90°、180° 或 270°。");
        var (w, h) = rotation is 90 or 270 ? (height, width) : (width, height);
        static bool Between(double value, double max) => double.IsFinite(value) && value > 0 && value < max;
        Point2[] outline = cut.Kind switch
        {
            CutKind.Step when Between(a, w) && Between(b, h) =>
                [new(0, 0), new(a, 0), new(a, b), new(0, b)],
            CutKind.Notch when Between(a, h) && Between(c, h - a) && Between(b, w) && d == b =>
                [new(0, a), new(b, a), new(b, a + c), new(0, a + c)],
            CutKind.Notch when Between(a, h) && Between(c, h - a) && Between(b, w) && Between(b - d, w) =>
                [new(0, a), new(b, a), new(b, a + c), new(b - d, a + c), new(b - d, h), new(0, h)],
            CutKind.Bevel when double.IsFinite(a) && double.IsFinite(b) && a > 0 && a <= w && b > 0 && b <= h && (a < w || b < h) =>
                [new(0, h - b), new(a, h), new(0, h)],
            CutKind.SlopedStep when Between(a, w) && Between(b, w - a) && Between(c, h) =>
                [new(a, 0), new(w, 0), new(w, h - c), new(w - b, h - c)],
            _ => throw new InvalidDataException("异形切尺寸超出当前面的有效范围。请检查 a、b、c、d 以及旋转方向。")
        };
        return outline.Distinct().Select(p =>
        {
            double u = cut.Mirror ? w - p.X : p.X;
            return rotation switch
            {
                90 => new Point2(h - p.Y, u),
                180 => new Point2(w - u, h - p.Y),
                270 => new Point2(p.Y, w - u),
                _ => new Point2(u, p.Y)
            };
        }).ToArray();
    }

    internal static double[] ChainFromCenters(double[] centers) =>
        centers.Select((center, i) => i == 0 ? center : center - centers[i - 1]).ToArray();

    public double[] DefaultDrillChain()
    {
        if (RollerCenters.Length < 2)
            throw new InvalidDataException("自动孔位需要至少两个辊孔。请填写水平位置 / 间距。");
        return ChainFromCenters(RollerCenters.Zip(RollerCenters.Skip(1), (left, right) => (left + right) / 2).ToArray());
    }

    internal static double[] ExpandDiameters(double[] diameters, int count, string label)
    {
        if (diameters.Length == 0 || (diameters.Length != 1 && diameters.Length != count) ||
            diameters.Any(diameter => !double.IsFinite(diameter) || diameter <= 0))
            throw new InvalidDataException($"{label}直径须为正数。可填一个共用直径，或按顺序填 {count} 个直径。");
        return diameters.Length == 1 ? Enumerable.Repeat(diameters[0], count).ToArray() : diameters;
    }

    public DrillPoint[] DrillPoints(HoleArray hole)
    {
        if (hole == null || hole.Face is not (MachiningFace.Front or MachiningFace.Top) || !Enum.IsDefined(hole.Kind))
            throw new InvalidDataException("打孔仅支持主视图和上视图。");
        var (width, height, thickness) = Size(hole.Face);
        if (!new[] { hole.V, hole.PocketSize, hole.Depth, hole.Radius, hole.PitchV, hole.EffectivePocketHeight }.All(double.IsFinite))
            throw new InvalidDataException("打孔尺寸必须为有限数值。");
        double[] chain = hole.AutoHorizontal ? DefaultDrillChain() : hole.Horizontal ?? LegacyDrillChain(hole);
        double[] vertical = hole.Vertical ?? LegacyVerticalDrillChain(hole);
        if (chain.Length == 0 || vertical.Length == 0 || (long)vertical.Length * chain.Length > 500)
            throw new InvalidDataException("每组须有 1 至 500 个孔，请核对水平及竖向位置 / 间距。");
        if (chain.Any(d => !double.IsFinite(d) || d <= 0))
            throw new InvalidDataException("首孔离左端及水平中心距均须大于 0。");
        double[] diameters = ExpandDiameters(hole.Diameters ?? [hole.Diameter], chain.Length, "通孔");
        if (hole.Kind != HoleKind.Through &&
            (Math.Min(hole.PocketWidth, hole.EffectivePocketHeight) <= diameters.Max() || hole.Depth <= 0 || hole.Depth >= thickness))
            throw new InvalidDataException("沉孔外尺寸必须大于每个通孔直径，沉孔深度须大于 0 且小于贯穿厚度。");
        if (hole.Kind == HoleKind.SquareCounterbore && (hole.Radius < 0 || hole.Radius >= Math.Min(hole.PocketWidth, hole.EffectivePocketHeight) / 2))
            throw new InvalidDataException("四角圆角半径须为 0 或小于矩形短边的一半。");

        double[] radiiX = diameters.Select(d => (hole.Kind == HoleKind.Through ? d : hole.PocketWidth) / 2).ToArray();
        double[] radiiY = diameters.Select(d => (hole.Kind == HoleKind.Through ? d : hole.EffectivePocketHeight) / 2).ToArray();
        if (vertical.Any(d => !double.IsFinite(d) || d <= 0))
            throw new InvalidDataException("首排离下边及竖向中心距均须大于 0。");
        if (vertical.Skip(1).Any(d => d <= 2 * radiiY.Max()))
            throw new InvalidDataException("竖向中心距必须大于最大的孔外尺寸。");
        var ys = new double[vertical.Length];
        double y = 0;
        for (int j = 0; j < vertical.Length; j++) ys[j] = y += vertical[j];

        var centers = new double[chain.Length];
        double x = 0;
        double lastY = ys[^1];
        for (int i = 0; i < centers.Length; i++)
        {
            centers[i] = x += chain[i];
            double rx = radiiX[i], ry = radiiY[i];
            if (i > 0 && chain[i] <= rx + radiiX[i - 1])
                throw new InvalidDataException($"第 {i}、{i + 1} 列孔相交或相切，请增大水平中心距。");
            if (x <= rx || x + rx >= width || ys[0] <= ry || lastY + ry >= height)
                throw new InvalidDataException($"第 {i + 1} 列孔超出基体边界，须留有边缘余量。");
        }
        var result = new List<DrillPoint>(vertical.Length * chain.Length);
        foreach (double centerY in ys)
            for (int i = 0; i < centers.Length; i++)
                result.Add(new(new Point2(centers[i], centerY), diameters[i]));
        return result.ToArray();
    }

    public static double[] LegacyVerticalDrillChain(HoleArray hole)
    {
        if (hole.Rows is < 1 or > 500)
            throw new InvalidDataException("竖向孔数须在 1 至 500 之间。");
        return [hole.V, .. Enumerable.Repeat(hole.PitchV, hole.Rows - 1)];
    }

    public static double[] LegacyDrillChain(HoleArray hole)
    {
        if (hole.Columns is < 1 or > 500)
            throw new InvalidDataException("水平孔数须在 1 至 500 之间。");
        return [hole.U, .. Enumerable.Repeat(hole.PitchU, hole.Columns - 1)];
    }
}
