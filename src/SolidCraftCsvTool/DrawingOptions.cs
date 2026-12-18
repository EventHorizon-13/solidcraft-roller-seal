using netDxf;
using netDxf.Entities;
using netDxf.Tables;

namespace SolidCraftCsvTool;

public sealed record SheetFooterOptions(bool Visible = true, double X = 9, double Y = 19, double TextHeight = 2.4, double MaxWidth = 154, bool AvoidFrameText = true)
{
    internal void Validate()
    {
        if (!double.IsFinite(X) || !double.IsFinite(Y) || X < 0 || X > 280 || Y < 0 ||
            !double.IsFinite(TextHeight) || TextHeight is < 0.5 or > 20 || Y + TextHeight > 195 ||
            !double.IsFinite(MaxWidth) || MaxWidth is < 5 or > 285)
            throw new InvalidDataException("文件名和页码的位置或尺寸超出有效范围。X 为 0～280 mm，Y 不小于 0，字高为 0.5～20 mm，Y + 字高不超过 195 mm，最大宽度为 5～285 mm。");
    }
}

public sealed record DrawingOptions
{
    public bool OverwriteOutput { get; init; }
    public string OutputFileName { get; init; } = "";
    public string ResolvedFileName => OutputNames.FileName(OutputFileName,".dxf");
    public string TemplatePath { get; init; } = "";
    public string FontDirectory { get; init; } = "";
    public string DimensionStyleName { get; init; } = "_5";
    public double HiddenLineScale { get; init; } = 2;
    public double ViewGap { get; init; } = 60;
    public double FrameMargin { get; init; } = 35;
    public double SheetGap { get; init; } = 100;
    public bool IncludeFrame { get; init; } = true;
    // Empty values keep the template's text; absent/empty TITLE keeps the per-part automatic name.
    public Dictionary<string, string> TitleBlockAttributes { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public SheetFooterOptions SheetFooter { get; init; } = new();
    internal SheetFooterOptions EffectiveSheetFooter => SheetFooter ?? new();
    public void Validate()
    {
        _=ResolvedFileName;
        EffectiveSheetFooter.Validate();
        if (!double.IsFinite(HiddenLineScale) || HiddenLineScale < 0.05 || HiddenLineScale > 100 ||
            !double.IsFinite(ViewGap) || ViewGap < 10 || ViewGap > 5000 ||
            !double.IsFinite(FrameMargin) || FrameMargin < 10 || FrameMargin > 1000 ||
            !double.IsFinite(SheetGap) || SheetGap < 10 || SheetGap > 5000)
            throw new InvalidDataException("出图间距或隐藏线比例超出有效范围。");
        if (!string.IsNullOrWhiteSpace(TemplatePath) && !File.Exists(TemplatePath))
            throw new FileNotFoundException("找不到图框与标注模板，请重新选择 DXF 文件。", TemplatePath);
        if (!string.IsNullOrWhiteSpace(FontDirectory) && !Directory.Exists(FontDirectory))
            throw new DirectoryNotFoundException("找不到 SHX 字体文件夹，请重新选择字体目录。 " + FontDirectory);
    }
}

internal sealed record FrameSource(Box2 Boundary, double TitleTop, IReadOnlyList<Insert> Components)
{
    // Find the upper edge of printed text in the bottom band that can occupy
    // the footer's horizontal lane. Exclude title cells to the right of that lane.
    internal double FooterTextTop(double left, double right)
    {
        double top = Boundary.MinY;
        void Include(string? value, Vector3 position, double width, double minY, double maxY, int anchor, double angle)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            double x = -width * anchor / 2;
            double yaw = angle * Math.PI / 180, cos = Math.Cos(yaw), sin = Math.Sin(yaw);
            var box = DrawingResources.BoundsOf(from dx in new[] { x, x + width }
                from dy in new[] { minY, maxY }
                select new Point2(position.X + dx * cos - dy * sin, position.Y + dx * sin + dy * cos));
            if (box.MaxX > left && box.MinX < right && box.MaxY >= Boundary.MinY && box.MinY <= TitleTop)
                top = Math.Max(top, box.MaxY);
        }
        void Single(string? value, Vector3 position, double height, double widthFactor, TextAlignment alignment, double rotation)
        {
            string kind = alignment.ToString();
            int anchor = kind.EndsWith("Right", StringComparison.Ordinal) ? 2 :
                kind.EndsWith("Center", StringComparison.Ordinal) || alignment == TextAlignment.Middle ? 1 : 0;
            double offset = kind.StartsWith("Top", StringComparison.Ordinal) ? -height :
                kind.StartsWith("Middle", StringComparison.Ordinal) ? -height / 2 : 0;
            Include(value, position, (value?.Length ?? 0) * height * widthFactor * 1.39,
                offset - height * .25, offset + height * 1.25, anchor, rotation);
        }
        void Visit(Insert insert, int depth)
        {
            if (depth > 8 || !insert.IsVisible || !insert.Layer.IsVisible || insert.Layer.IsFrozen) return;
            foreach (var a in insert.Attributes.Where(a => a.IsVisible && a.Layer.IsVisible && !a.Layer.IsFrozen))
                Single(Convert.ToString(a.Value), a.Position, a.Height, a.WidthFactor, a.Alignment, a.Rotation);
            foreach (var entity in insert.Explode().Where(e => e.IsVisible && e.Layer.IsVisible && !e.Layer.IsFrozen))
            {
                switch (entity)
                {
                    case Insert child: Visit(child, depth + 1); break;
                    case Text t: Single(t.Value, t.Position, t.Height, t.WidthFactor, t.Alignment, t.Rotation); break;
                    case MText m:
                        string value = m.PlainText();
                        double available = m.RectangleWidth;
                        var lines = value.Replace("\r", "").Split('\n');
                        double estimate = lines.Max(l => l.Length * m.Height * 1.39);
                        int count = lines.Sum(l => available > 0 ? Math.Max(1, (int)Math.Ceiling(l.Length * m.Height * 1.39 / available)) : 1);
                        double stacked = m.Height * (1 + Math.Max(0, count - 1) * 1.67 * m.LineSpacingFactor);
                        int align = (int)m.AttachmentPoint - 1;
                        double y = stacked * (align / 3 - 2) / 2;
                        Include(value, m.Position, available > 0 ? available : estimate,
                            y - .3 * m.Height, y + stacked + .3 * m.Height, align % 3, m.Rotation);
                        break;
                }
            }
        }
        foreach (var insert in Components) Visit(insert, 0);
        return top;
    }
}
internal sealed record DrawingResources(DimensionStyle Style, FrameSource? Frame)
{
    public static IReadOnlyList<KeyValuePair<string, string>> TitleFields(DrawingOptions options)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<netDxf.Blocks.Block>();
        void Read(Insert insert)
        {
            foreach (var attribute in insert.Attributes) fields.TryAdd(attribute.Tag, Convert.ToString(attribute.Value) ?? "");
            if (!visited.Add(insert.Block)) return;
            foreach (var definition in insert.Block.AttributeDefinitions.Values) fields.TryAdd(definition.Tag, Convert.ToString(definition.Value) ?? "");
            foreach (var child in insert.Block.Entities.OfType<Insert>()) Read(child);
        }
        if (string.IsNullOrWhiteSpace(options.TemplatePath)) return fields.ToArray();
        var document = DxfDocument.Load(options.TemplatePath) ?? throw new InvalidDataException("无法读取 DXF 模板。");
        var frame = FindFrame(document);
        if (frame != null) foreach (var insert in frame.Components) Read(insert);
        return fields.ToArray();
    }

    public double TextHeight => Style.TextHeight * Math.Max(1, Style.DimScaleOverall);
    public double Scale => Math.Max(1, Style.DimScaleOverall);
    public static DrawingResources Load(DrawingOptions options)
    {
        options.Validate();
        if (string.IsNullOrWhiteSpace(options.TemplatePath)) return new(DefaultStyle(), null);
        DxfDocument template = DxfDocument.Load(options.TemplatePath) ?? throw new InvalidDataException("无法读取 DXF 模板。");
        if (!template.DimensionStyles.Contains(options.DimensionStyleName))
            throw new InvalidDataException($"模板不含标注样式“{options.DimensionStyleName}”，请在出图设置中选择。");
        // netDxf can read anonymous blocks but Clone rejects their reserved * names.
        // Rename only the in-memory template, including nested logo blocks, before cloning.
        foreach(var block in template.Blocks.Where(b=>b.Name.StartsWith("*U",StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            string stem="TEMPLATE_"+block.Name[1..],name=stem;int suffix=2;
            while(template.Blocks.Contains(name))name=stem+"_"+suffix++;
            block.Name=name;
        }
        var style = (DimensionStyle)template.DimensionStyles[options.DimensionStyleName].Clone();
        FrameSource? frame = options.IncludeFrame ? FindFrame(template) : null;
        if (options.IncludeFrame && frame == null) throw new InvalidDataException("模板中没有找到独立的矩形图框块；请关闭图框或使用含图框块的 DXF。");
        return new(style, frame);
    }
    public static DimensionStyle DefaultStyle() => new("_5")
    {
        TextStyle = new TextStyle("SYMBOLS", "isocp.shx") { BigFont = "extfont.shx" },
        TextHeight = 0.6, DimScaleOverall = 20, ArrowSize = 0.2, ExtLineOffset = 0.2,
        ExtLineExtend = 0.4, DimBaselineSpacing = 1, TextOffset = 0.1, DimRoundoff = 0.01,
        LengthPrecision = 3, SuppressLinearTrailingZeros = true, TextColor = new AciColor(3), DimLineColor = new AciColor(4), ExtLineColor = new AciColor(4),
        TextVerticalPlacement = DimensionStyleTextVerticalPlacement.Above
    };

    // CAD assigns *U names to anonymous drawing blocks after some block/logo edits.
    // Keep these candidates; the geometry and title-band checks still select the frame.
    static bool IsNonDrawingBlock(string name)=>name.StartsWith('*')&&!name.StartsWith("*U",StringComparison.OrdinalIgnoreCase);

    static FrameSource? FindFrame(DxfDocument template)
    {
        var candidates = new List<(Insert Insert, Box2 Bounds)>();
        foreach (Insert insert in template.Entities.Inserts)
        {
            if (IsNonDrawingBlock(insert.Block.Name) || Math.Abs(insert.Rotation) > 0.001 || insert.Scale.X <= 0 || insert.Scale.Y <= 0) continue;
            foreach (Polyline2D poly in insert.Block.Entities.OfType<Polyline2D>())
            {
                if (!poly.IsClosed || poly.Vertexes.Count != 4 || poly.Vertexes.Any(v => Math.Abs(v.Bulge) > 1e-8)) continue;
                var points = poly.Vertexes.Select(v => new Point2(v.Position.X, v.Position.Y)).ToArray();
                var local = BoundsOf(points);
                if (local.Width < 1 || local.Height < 1 || points.Any(p =>
                    Math.Min(Math.Abs(p.X-local.MinX), Math.Abs(p.X-local.MaxX)) > .01 ||
                    Math.Min(Math.Abs(p.Y-local.MinY), Math.Abs(p.Y-local.MaxY)) > .01)) continue;
                var world = new Box2(insert.Position.X + (local.MinX-insert.Block.Origin.X)*insert.Scale.X,
                    insert.Position.Y + (local.MinY-insert.Block.Origin.Y)*insert.Scale.Y,
                    insert.Position.X + (local.MaxX-insert.Block.Origin.X)*insert.Scale.X,
                    insert.Position.Y + (local.MaxY-insert.Block.Origin.Y)*insert.Scale.Y);
                if (world.Width/world.Height is >= 1.1 and <= 2.1) candidates.Add((insert,world));
            }
        }
        var selected = candidates.OrderByDescending(c => c.Bounds.Width*c.Bounds.Height).FirstOrDefault();
        if (selected.Insert == null) return null;
        Box2 border = selected.Bounds;
        var components = new List<Insert> { selected.Insert };
        double titleTop = border.MinY + border.Height*.15;
        foreach (Insert insert in template.Entities.Inserts)
        {
            if (ReferenceEquals(insert,selected.Insert) || IsNonDrawingBlock(insert.Block.Name) || Math.Abs(insert.Rotation) > .001) continue;
            Box2? b = EntityBounds(insert);
            if (b == null || b.Width < border.Width*.2 || b.Height > border.Height*.3) continue;
            if (b.MinX >= border.MinX-1 && b.MaxX <= border.MaxX+1 && b.MinY >= border.MinY-1 && b.MaxY <= border.MinY+border.Height*.3)
            { components.Add(insert); titleTop = Math.Max(titleTop,b.MaxY); }
        }
        return new(border,titleTop,components);
    }

    internal static Box2 BoundsOf(IEnumerable<Point2> points)
    {
        Point2[] p = points.ToArray();
        return new(p.Min(v=>v.X),p.Min(v=>v.Y),p.Max(v=>v.X),p.Max(v=>v.Y));
    }
    internal static Box2? EntityBounds(EntityObject entity, int depth=0)
    {
        if (depth > 8) throw new InvalidDataException("图框嵌套层级过深。");
        IEnumerable<Point2> points = entity switch
        {
            Line l => [new(l.StartPoint.X,l.StartPoint.Y),new(l.EndPoint.X,l.EndPoint.Y)],
            Polyline2D p => p.Vertexes.Select(v=>new Point2(v.Position.X,v.Position.Y)),
            Arc a => [new(a.Center.X-a.Radius,a.Center.Y-a.Radius),new(a.Center.X+a.Radius,a.Center.Y+a.Radius)],
            Circle c => [new(c.Center.X-c.Radius,c.Center.Y-c.Radius),new(c.Center.X+c.Radius,c.Center.Y+c.Radius)],
            Text t => [new(t.Position.X,t.Position.Y)],
            MText t => [new(t.Position.X,t.Position.Y)],
            Insert i => i.Explode().Select(e=>EntityBounds(e,depth+1)).Where(b=>b!=null).SelectMany(b=>new[]{new Point2(b!.MinX,b.MinY),new Point2(b.MaxX,b.MaxY)}),
            _ => []
        };
        Point2[] all = points.ToArray();
        return all.Length == 0 ? null : BoundsOf(all);
    }
}
