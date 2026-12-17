namespace SolidCraftCsvTool;

internal static partial class MachiningDxf
{
    static bool Intersects(Box2 a, Box2 b, double gap = 0) =>
        a.MinX < b.MaxX + gap && a.MaxX > b.MinX - gap &&
        a.MinY < b.MaxY + gap && a.MaxY > b.MinY - gap;

    // All dimension sources for a view share these tracks: e.g. the 150 mm
    // shoulder and the 200 mm overall width cannot choose their rows in isolation.
    sealed record LinearMark(Point2 A, Point2 B, double Offset, string Label,
        bool Vertical, bool Reference, bool Overall)
    {
        public double Start => Vertical ? A.Y : A.X;
        public double End => Vertical ? B.Y : B.X;
        public Point2 At(double along, double offset) => Vertical ? new(offset,along) : new(along,offset);
    }

    sealed class ViewPlacement(Writer writer, Map map)
    {
        readonly List<LinearMark> dimensions = [];
        readonly List<(Point2 Center, double Radius, Point2 Text)> diameters = [];
        readonly List<Box2> rails = [];
        public List<Box2> Labels { get; } = [];
        public List<Action> Callouts { get; } = [];
        public void Diameter(Point2 center, double radius, Point2 text) => diameters.Add((center,radius,text));
        public void Add(LinearMark mark)
        {
            if (mark.End - mark.Start < .05) return;
            if (writer.SuppressPlanTongueDetail && mark.Label is "1.11" or "1.26") return;
            // The geometry-derived end bevel can also be the explicit cut.
            // Only coalesce identical feature endpoints, never equal values elsewhere.
            if (dimensions.Any(d => d.Vertical == mark.Vertical && Distance(d.A,mark.A)<.01 &&
                Distance(d.B,mark.B)<.01 && Math.Abs(mark.Offset-d.Offset)<.01)) return;
            dimensions.Add(mark);
        }

        public void Render()
        {
            foreach (var dim in dimensions.OrderBy(d=>d.Overall).ThenBy(d=>d.Reference))
                Place(dim);
            foreach (var (center,radius,text) in diameters)
                PlaceDiameter(center,radius,text);
            foreach (var draw in Callouts) draw();
        }

        public bool Clear(Box2 box) =>
            !Labels.Any(b => Intersects(b,box,writer.DimensionTextHeight*.22)) &&
            !rails.Any(b => Intersects(b,box,writer.DimensionTextHeight*.05));

        void Place(LinearMark dim)
        {
            double h = writer.DimensionTextHeight;
            double min = dim.Vertical ? map.Min.X : map.Min.Y;
            double max = dim.Vertical ? map.Max.X : map.Max.Y;
            double side = dim.Offset < (min+max)/2 ? -1 : 1;
            double center = (dim.Start+dim.End)/2;
            string text = dim.Reference ? "("+dim.Label+")" : dim.Label;
            double half = TextWidth(text,h)/2;
            // Short dimensions get a short extension of the dimension line
            // outside the witness lines. Try the nearest end of the part first.
            double left = dim.Start-half-h*.35, right = dim.End+half+h*.35;
            bool nearStart = center < (dim.Vertical ? map.Height : map.Width)/2;
            double[] positions = dim.End-dim.Start >= half*2+h*.12
                ? [center] : nearStart ? [left,right] : [right,left];
            for (int lane=0; ;lane++)
            {
                double offset = dim.Offset + side*writer.DimensionRow*lane;
                foreach (double pos in positions)
                {
                    var at = dim.At(pos,offset+(dim.Vertical?-1:1)*(h/2+writer.TextGap));
                    var box = TextBounds(text,at,h,dim.Vertical?90:0);
                    if (!Clear(box)) continue;
                    double a = Math.Min(dim.Start,pos<dim.Start ? pos-half : pos);
                    double b = Math.Max(dim.End,pos>dim.End ? pos+half : pos);
                    var rail = DrawingResources.BoundsOf([dim.At(a+.01,offset),dim.At(b-.01,offset)]);
                    if (rails.Any(r => (r.Width>0)==(rail.Width>0) && Intersects(rail,r,.005)) ||
                        Labels.Any(t => Intersects(rail,t,h*.05))) continue;
                    rails.Add(rail);
                    Labels.Add(box);
                    writer.DrawLinear(dim,offset,at,text,a,b);
                    return;
                }
            }
        }

        void PlaceDiameter(Point2 center, double radius, Point2 preferred)
        {
            double h = writer.DimensionTextHeight;
            string label = "Ø"+writer.FormatDimension(radius*2);
            // In a normal half-bore keep the label inside the opening. For
            // mixed diameters or offsets try the other side before an outside row.
            double sign = center.Y < map.Height/2 ? 1 : -1;
            IEnumerable<Point2> Candidates()
            {
                yield return preferred;
                yield return new(2*center.X-preferred.X,preferred.Y);
                yield return new(center.X,center.Y+sign*h*.8);
                yield return new(center.X,center.Y+sign*radius*.42);
                for (int i=0; ;i++)
                {
                    yield return new(center.X,map.Max.Y+writer.DimensionRow*(i+1));
                    yield return new(center.X,map.Min.Y-writer.DimensionRow*(i+1));
                }
            }
            foreach (var text in Candidates())
            {
                var box=TextBounds(label,text,h,0);
                if (!Clear(box)) continue;
                double far = double.Hypot(Math.Abs(text.X-center.X)+box.Width/2,Math.Abs(text.Y-center.Y)+box.Height/2);
                if (Distance(center,text) < radius && far > radius-h*.1) continue;
                Labels.Add(box);
                writer.DiameterDimension(center,radius,text);
                return;
            }
        }
    }
}
