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
    int Columns = 1, int Rows = 1, double PitchU = 0, double PitchV = 0);

public sealed record CustomMachining(double?[]? RollerDistances = null, FaceCut[]? Cuts = null, HoleArray[]? Holes = null)
{
    public const string Column = "非标加工";
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    [JsonIgnore]
    public bool HasCustomDistances => RollerDistances?.Any(value => value.HasValue) == true;
    [JsonIgnore]
    public bool IsEmpty => !HasCustomDistances && Cuts is not { Length: > 0 } && Holes is not { Length: > 0 };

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
        const string format = "0.###";
        if (HasCustomDistances)
        {
            yield return "辊孔尺寸链（左端距 / 相邻中心距 / 右端距，＊为默认）";
            foreach (var segment in RollerDistances!.Select((value, i) =>
                $"{i + 1}={value?.ToString(format, CultureInfo.InvariantCulture) ?? "＊"}").Chunk(8))
                yield return string.Join("   ", segment);
        }
        foreach (var entry in Cuts ?? [])
        {
            var p = entry.Profile;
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
        if (Holes is { Length: > 0 }) yield return "孔位 U、V 从各加工面的基体左下角起算";
        foreach (var hole in Holes ?? [])
        {
            string size = hole.Kind switch
            {
                HoleKind.RoundCounterbore => $"  沉 Ø{N(hole.PocketSize)} 深 {N(hole.Depth)}",
                HoleKind.SquareCounterbore => $"  沉 □{N(hole.PocketSize)} 深 {N(hole.Depth)}" +
                    (hole.Radius > 0 ? $"  四角 R{N(hole.Radius)}" : ""),
                _ => ""
            };
            string array = hole.Columns > 1 || hole.Rows > 1
                ? $"  {hole.Columns}列×{hole.Rows}行  U距 {N(hole.Columns > 1 ? hole.PitchU : 0)}  V距 {N(hole.Rows > 1 ? hole.PitchV : 0)}"
                : "";
            yield return $"{FaceName(hole.Face)}  U{N(hole.U)} V{N(hole.V)}  Ø{N(hole.Diameter)} 通{size}{array}";
        }
    }

}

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
    public bool HasCustomDistances { get; }
    public IReadOnlyList<(FaceCut Cut, Point2[] Points)> Cuts { get; }
    public IReadOnlyList<HoleArray> Holes { get; }

    public MachiningPlan(PreparedRow row)
    {
        double Get(string name) => double.Parse(row.Parameters[name], CultureInfo.InvariantCulture);
        Width = Get("密封宽度");
        Height = Get("实体高度");
        Diameter = Get("辊径");
        double pitch = Get("辊距");
        LeftHalf = Get("左半孔开关") == 1;
        RightHalf = Get("右半孔开关") == 1;
        double total = Math.Floor(Get("孔数")) + (LeftHalf || RightHalf ? 1 : 0);
        if (total > 500) throw new InvalidDataException("非标加工最多支持 500 个辊孔。");
        int count = (int)total;
        var custom = row.Machining ?? new();
        HasCustomDistances = custom.HasCustomDistances;
        if (custom.RollerDistances is { Length: > 0 } overrides && overrides.Length != count + 1)
            throw new InvalidDataException($"需要 {count + 1} 段距离（左端距、相邻孔中心距、右端距）。孔数或半孔设置改变后请重新确认。");
        Distances = Enumerable.Repeat(pitch, count + 1).ToArray();
        Distances[0] = LeftHalf ? 0 : pitch / 2;
        Distances[^1] = RightHalf ? 0 : pitch / 2;
        if (HasCustomDistances)
        {
            for (int i = 0; i < Distances.Length; i++)
            {
                Distances[i] = custom.RollerDistances![i] ?? Distances[i];
                bool half = i == 0 && LeftHalf || i == count && RightHalf;
                double distance = Distances[i];
                if (!double.IsFinite(distance) || (half ? distance != 0 : distance <= 0))
                    throw new InvalidDataException(half ? "半孔中心必须落在端面，端距为 0。"
                        : $"第 {i + 1} 段距离必须大于 0。");
            }
        }
        RollerCenters = new double[count];
        double x = 0;
        for (int i = 0; i < count; i++) RollerCenters[i] = x += Distances[i];
        Length = x + Distances[^1];
        if (!double.IsFinite(Length) || Length <= 0) throw new InvalidDataException("基体长度必须大于 0。");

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
            ValidateHole(hole);
            foreach (var center in HoleCenters(hole))
            {
                if (!occupied.Add((hole.Face, center)))
                    throw new InvalidDataException($"{CustomMachining.FaceName(hole.Face)} U{center.X:g} V{center.Y:g} 的孔位重复。");
                double vertical = hole.Face == MachiningFace.Front ? Height - center.Y : 0;
                double radius = Diameter / 2;
                if (RollerCenters.Any(x => (x - center.X) * (x - center.X) + vertical * vertical <= radius * radius))
                    throw new InvalidDataException($"{CustomMachining.FaceName(hole.Face)} U{center.X:g} V{center.Y:g} 的孔中心落在辊孔开口内。");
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

    void ValidateHole(HoleArray hole)
    {
        if (hole == null || hole.Face is not (MachiningFace.Front or MachiningFace.Top) || !Enum.IsDefined(hole.Kind))
            throw new InvalidDataException("打孔仅支持主视图和上视图。");
        var (w, h, thickness) = Size(hole.Face);
        if (!new[] { hole.U, hole.V, hole.Diameter, hole.PocketSize, hole.Depth, hole.Radius, hole.PitchU, hole.PitchV }.All(double.IsFinite))
            throw new InvalidDataException("打孔尺寸必须为有限数值。");
        double size = hole.Kind == HoleKind.Through ? hole.Diameter : hole.PocketSize;
        if (hole.Diameter <= 0 || (hole.Kind != HoleKind.Through &&
            (hole.PocketSize <= hole.Diameter || hole.Depth <= 0 || hole.Depth >= thickness)))
            throw new InvalidDataException("通孔直径必须为正，沉孔外尺寸必须大于通孔直径，沉孔深度必须小于贯穿厚度。");
        if (hole.Kind == HoleKind.SquareCounterbore && (hole.Radius < 0 || hole.Radius >= size / 2))
            throw new InvalidDataException("四角圆角半径须为 0 或小于方形边长的一半。");
        if (hole.Rows < 1 || hole.Columns < 1 || (long)hole.Rows * hole.Columns > 500)
            throw new InvalidDataException("阵列行列数必须是正整数，每组最多 500 孔。");
        if (hole.Columns > 1 && hole.PitchU <= size || hole.Rows > 1 && hole.PitchV <= size)
            throw new InvalidDataException("阵列间距必须大于相应孔的外尺寸。");

        double r = size / 2;
        double maxU = hole.U + (hole.Columns - 1) * hole.PitchU;
        double maxV = hole.V + (hole.Rows - 1) * hole.PitchV;
        if (hole.U <= r || hole.V <= r || maxU + r >= w || maxV + r >= h)
            throw new InvalidDataException("孔或阵列超出基体边界，须留有边缘余量。");
    }

    public static IEnumerable<Point2> HoleCenters(HoleArray hole)
    {
        for (int i = 0; i < hole.Rows; i++)
            for (int j = 0; j < hole.Columns; j++)
                yield return new(hole.U + j * hole.PitchU, hole.V + i * hole.PitchV);
    }
}
