namespace SolidCraftCsvTool;

internal static partial class MachiningDxf
{
    sealed class Scene
    {
        public List<(Action<double,double> Draw, Box2 Box)> Items { get; } = [];
        public Box2 Bounds => Items.Count == 0 ? new(0,0,0,0) : Union(Items.Select(i=>i.Box));
        public void Add(Action<double,double> draw, Box2 box) => Items.Add((draw,box));
        public void Include(Scene scene, double x=0, double y=0)
        {
            foreach (var item in scene.Items) Add((ox,oy)=>item.Draw(ox+x,oy+y),Shift(item.Box,x,y));
        }
        public void Render(double x,double y) { foreach (var item in Items) item.Draw(x,y); }
    }
    static Box2 Shift(Box2 b,double x,double y) => new(b.MinX+x,b.MinY+y,b.MaxX+x,b.MaxY+y);
    static Box2 Union(IEnumerable<Box2> boxes)
    {
        var all=boxes.ToArray();
        return new(all.Min(b=>b.MinX),all.Min(b=>b.MinY),all.Max(b=>b.MaxX),all.Max(b=>b.MaxY));
    }
    static double TextWidth(string value,double height) => Math.Max(height*.7,value.Sum(c=>c>127 ? 1.1 : .72)*height);
    static Box2 TextBounds(string value,Point2 at,double height,double rotation)
    {
        double width=TextWidth(value,height);
        return Math.Abs(rotation%180)>45 ? new(at.X-height*.6,at.Y-width/2,at.X+height*.6,at.Y+width/2) :
            new(at.X-width/2,at.Y-height*.6,at.X+width/2,at.Y+height*.6);
    }
    static Map Normalize(Projection2 p) => new(p,-p.Bounds.MinX,-p.Bounds.MinY);
    static Scene PlanPage(Writer writer,StepDrawingPage page,int? sequence)
    {
        if (!page.End.Name.Equals("left",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("第一角投影要求左视图位于主视图右侧，不能使用右视图。");
        Map front=Normalize(page.Front),top=Normalize(page.Top),end=Normalize(page.End);
        IReadOnlyList<ArcPath> frontArcs=[];
        var frontScene=writer.Record(() =>
        {
            frontArcs=DrawView(writer,front);
            DrawFrontAnnotations(writer,front,frontArcs,page.Plan?.UsesExplicitRollerMarks == true);
            DrawExplicitRollerDimensions(writer,front,page.Plan);
            DrawDrillMarks(writer,front,page.Plan,MachiningFace.Front);
            DrawMachiningDimensions(writer,front,page.Plan,MachiningFace.Front);
        });
        var planScene=writer.Record(() =>
        {
            DrawView(writer,top);
            DrawPlanAnnotations(writer,top,frontArcs.Where(a=>Math.Abs(a.Center.Y-front.Max.Y)<.08||Math.Abs(a.Center.Y-front.Min.Y)<.08).ToArray(),
                CustomPlanBoreEdges(page.Plan, top));
            DrawDrillMarks(writer,top,page.Plan,MachiningFace.Top);
            DrawMachiningDimensions(writer,top,page.Plan,MachiningFace.Top);
        });
        var endScene=writer.Record(()=> {DrawView(writer,end);DrawEndAnnotations(writer,end);DrawMachiningDimensions(writer,end,page.Plan,MachiningFace.Left);});
        double sideX=frontScene.Bounds.MaxX+writer.Options.ViewGap-endScene.Bounds.MinX;
        double planY=frontScene.Bounds.MinY-writer.Options.ViewGap-planScene.Bounds.MaxY;
        var result=new Scene();result.Include(frontScene);result.Include(planScene,0,planY);result.Include(endScene,sideX,0);
        if (page.Machining is { } machining)
        {
            double y = result.Bounds.MinY - writer.DimensionRow;
            var notes = writer.Record(() =>
            {
                foreach (string note in machining.DrawingNotes().Concat(DrillNotes(page.Plan)))
                {
                    double textHeight = writer.DimensionTextHeight;
                    writer.Text(note, new(TextWidth(note, textHeight)/2, y), textHeight);
                    y -= textHeight * 1.55;
                }
            });
            result.Include(notes);
        }
        return result;
    }

    static void DrawExplicitRollerDimensions(Writer w, Map view, MachiningPlan? plan)
    {
        if (plan?.UsesExplicitRollerMarks != true || view.Projection.ModelOrigin is not { } origin) return;
        var centers = plan.RollerCenters.Select((x,i) => view.At(origin.X+x,origin.Y+plan.RollerOffsets[i])).ToArray();
        // Use the actual model datum and centers, including centers outside the body.
        var points = new[] { view.At(origin.X,origin.Y) }.Concat(centers)
            .Append(view.At(origin.X+plan.Length,origin.Y)).ToArray();
        int lane=0;
        for(int i=1;i<points.Length;i++)
        {
            var a=points[i-1]; var b=points[i];
            if(Math.Abs(b.X-a.X)<.05) continue; // A half-hole has zero end distance.
            // An outside center reverses the end interval. Put it on its own row.
            double y=Math.Max(view.Max.Y,centers.Max(c=>c.Y))+w.DimensionRow*(b.X<a.X?2:1);
            if(Math.Abs(b.X-a.X)<w.DimensionTextHeight*2) y+=w.DimensionRow*(++lane%2);
            Horizontal(w,a.X,b.X,a.Y,y,w.FormatDimension(Math.Abs(b.X-a.X)),b.Y);
        }
        // For a common diameter, one complete bore is sufficient. For mixed
        // diameters mark every bore so repeated sizes cannot become ambiguous.
        bool uniform=plan.RollerDiameters.All(d=>Math.Abs(d-plan.RollerDiameters[0])<.001);
        var indices=Enumerable.Range(0,centers.Length);
        if(uniform) indices=indices.OrderByDescending(i=>centers[i].X-plan.RollerDiameters[i]/2>=view.Min.X-.05 &&
            centers[i].X+plan.RollerDiameters[i]/2<=view.Max.X+.05).Take(1);
        foreach(int i in indices)
        {
            var center=centers[i]; double radius=plan.RollerDiameters[i]/2;
            var label=new Point2(center.X+radius*.4,center.Y-radius*.3);
            w.DiameterDimension(center,radius,label);
        }
        for(int i=0;i<centers.Length;i++)
        {
            var center=centers[i]; double radius=plan.RollerDiameters[i]/2;
            if(Math.Abs(plan.RollerOffsets[i])>.05)
                Vertical(w,center.X,center.X-radius*.65,view.At(origin.X,origin.Y).Y,center.Y,w.FormatDimension(Math.Abs(plan.RollerOffsets[i])));
        }
    }

    static void DrawMachiningDimensions(Writer writer, Map view, MachiningPlan? plan, MachiningFace face)
    {
        if (plan == null || view.Projection.ModelOrigin is not { } origin) return;
        var (width, height, _) = plan.Size(face);
        double baseX = origin.X + (face == MachiningFace.Left ? -plan.Width / 2 : 0);
        double baseY = origin.Y + (face == MachiningFace.Top ? -plan.Width / 2 : -plan.Height);
        Point2 Project(Point2 p) => view.At(baseX+p.X, baseY+p.Y);
        var datum = Project(new(0,0));
        var marks = DrillMarks(plan, face).ToArray();
        var drills = marks.Select(m => m.Point.Center).ToArray();
        bool complex = NeedsDrillNotes(plan, face);
        double drillRow = face==MachiningFace.Front && Math.Abs(view.Width-plan.Length)>.05 ? 3 : 2;
        // Chain dimensions along the two datum axes locate every drilled center.
        // Repeated coordinates share a dimension rather than duplicating labels.
        var xs = drills.Select(p => p.X).Append(0).Distinct().OrderBy(x => x).ToArray();
        var ys = drills.Select(p => p.Y).Append(0).Distinct().OrderBy(y => y).ToArray();
        for (int i=1;i<xs.Length;i++)
        {
            double x1=datum.X+xs[i-1], x2=datum.X+xs[i];
            double y=drills.First(p=>p.X==xs[i]).Y+datum.Y;
            double previousY=xs[i-1]==0 ? datum.Y : drills.First(p=>p.X==xs[i-1]).Y+datum.Y;
            Horizontal(writer,x1,x2,previousY,view.Min.Y-writer.DimensionRow*drillRow,writer.FormatDimension(xs[i]-xs[i-1]),y);
        }
        for (int i=1;i<ys.Length;i++)
        {
            double y1=datum.Y+ys[i-1], y2=datum.Y+ys[i];
            double x=drills.First(p=>p.Y==ys[i]).X+datum.X;
            Vertical(writer,x,view.Min.X-writer.DimensionRow*2,y1,y2,writer.FormatDimension(ys[i]-ys[i-1]));
        }
        // Add true diameter dimensions to the actual drilled holes, not only their IDs.
        foreach (var mark in complex ? Array.Empty<(string Id,HoleArray Hole,DrillPoint Point)>() : marks)
        {
            var center=Project(mark.Point.Center);
            double radius=mark.Point.Diameter/2;
            var label=new Point2(center.X+radius+writer.DimensionTextHeight*2,center.Y+writer.DimensionTextHeight*1.1);
            writer.DiameterDimension(center,radius,label);
        }
        // Exact profile parameters, after mirror/rotation, not inferred from tessellated edges.
        int lane=0;
        foreach (var (cut, _) in plan.Cuts.Where(c=>c.Cut.Face==face))
        {
            foreach (var (_, a, b) in MachiningPlan.CutDimensions(width,height,cut.Profile))
            {
                var p=Project(a);var q=Project(b);
                double distance=Math.Abs(p.X-q.X)+Math.Abs(p.Y-q.Y);
                if (distance<.05) continue;
                double gap=writer.DimensionRow*(.65+lane*.45);
                if (Math.Abs(p.Y-q.Y)<.05)
                {
                    double dimY=p.Y>datum.Y+height/2?p.Y+gap:p.Y-gap;
                    Horizontal(writer,p.X,q.X,p.Y,dimY,writer.FormatDimension(distance));
                }
                else
                {
                    double dimX=p.X>datum.X+width/2?p.X+gap:p.X-gap;
                    Vertical(writer,p.X,dimX,p.Y,q.Y,writer.FormatDimension(distance));
                }
            }
            lane++;
        }
    }

    static bool NeedsRollerNotes(MachiningPlan plan) => plan.UsesExplicitRollerMarks &&
        (plan.RollerOffsets.Any(v=>Math.Abs(v)>.001) || plan.Distances[0]<0 || plan.Distances[^1]<0);

    static bool NeedsDrillNotes(MachiningPlan plan, MachiningFace face)
    {
        var marks=DrillMarks(plan,face).ToArray();
        return marks.Any(m=>m.Hole.Kind!=HoleKind.Through) ||
            marks.Select(m=>m.Point.Center.Y).Distinct().Count()>1;
    }

    static void DrawDrillMarks(Writer writer, Map view, MachiningPlan? plan, MachiningFace face)
    {
        if (plan == null || view.Projection.ModelOrigin is not { } origin) return;
        double bottom = face == MachiningFace.Front ? -plan.Height : -plan.Width / 2;
        var lanes = new List<double>();
        bool showDrillIds = NeedsDrillNotes(plan,face);
        var locations = DrillMarks(plan, face).Where(_=>showDrillIds).Select(mark => (mark.Id, mark.Point.Center,
            Radius: (mark.Hole.Kind == HoleKind.Through ? mark.Point.Diameter : Math.Min(mark.Hole.PocketWidth, mark.Hole.EffectivePocketHeight)) / 2));
        if (face == MachiningFace.Front && NeedsRollerNotes(plan))
            locations = locations.Concat(plan.RollerCenters.Select((x, i) =>
                ($"R{i + 1}", new Point2(x, plan.Height + plan.RollerOffsets[i]), plan.RollerDiameters[i] / 2)));
        foreach (var (id, point, radius) in locations.OrderBy(mark => mark.Center.X))
        {
            var center = view.At(origin.X + point.X, origin.Y + bottom + point.Y);
            double textHeight = writer.DimensionTextHeight;
            double labelWidth = TextWidth(id, textHeight);
            int lane = lanes.FindIndex(end => center.X - labelWidth / 2 > end + textHeight * 0.5);
            if (lane < 0) { lane = lanes.Count; lanes.Add(0); }
            double y = view.Max.Y + writer.DimensionRow * (2.5 + lane);
            // Center marks and leaders identify the exact holes in the coordinate table.
            double cross = Math.Min(radius * .6, textHeight);
            writer.Line(new(center.X - cross, center.Y), new(center.X + cross, center.Y));
            writer.Line(new(center.X, center.Y - cross), new(center.X, center.Y + cross));
            writer.Line(new(center.X, center.Y + cross), new(center.X + textHeight, y - textHeight * .7));
            writer.Text(id, new(center.X + textHeight, y), textHeight);
            lanes[lane] = center.X + textHeight + labelWidth / 2;
        }
    }

    static IEnumerable<(string Id, HoleArray Hole, DrillPoint Point)> DrillMarks(MachiningPlan plan, MachiningFace face)
    {
        string prefix = face == MachiningFace.Front ? "F" : "T";
        int number = 0;
        foreach (var hole in plan.Holes.Where(hole => hole.Face == face))
            foreach (var point in plan.DrillPoints(hole))
                yield return ($"{prefix}{++number}", hole, point);
    }

    static IEnumerable<string> DrillNotes(MachiningPlan? plan)
    {
        if (plan == null) yield break;
        static string N(double value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        if (NeedsRollerNotes(plan))
        {
            yield return "辊孔（mm，左距以基体左端为零，圆心偏移以上表面为零，向上为正）";
            yield return $"辊孔端距  左 {N(plan.Distances[0])}  右 {N(plan.Distances[^1])}";
        }
        if (NeedsRollerNotes(plan))
            foreach (var line in plan.RollerCenters.Select((x, i) => plan.UsesExplicitRollerMarks
                ? $"R{i + 1}  左距 {N(x)}  Ø{N(plan.RollerDiameters[i])}  偏移 {N(plan.RollerOffsets[i])}"
                : $"孔{i + 1}  左距 {N(x)}  Ø{N(plan.RollerDiameters[i])}").Chunk(plan.UsesExplicitRollerMarks ? 2 : 3))
                yield return "辊孔  " + string.Join("    /    ", line);

        foreach (var face in new[] { MachiningFace.Front, MachiningFace.Top })
        {
            var marks = DrillMarks(plan, face).ToArray();
            if (marks.Length == 0 || !NeedsDrillNotes(plan,face)) continue;
            yield return $"{CustomMachining.FaceName(face)}打孔（左距、下距从基体左下角起算，mm）";
            foreach (var line in marks.Select(mark =>
            {
                var (id, hole, point) = mark;
                var p = point.Center;
                string pocket = hole.Kind switch
                {
                    HoleKind.RoundCounterbore => $"  沉 Ø{N(hole.PocketSize)} 深 {N(hole.Depth)}",
                    HoleKind.SquareCounterbore => $"  沉 {N(hole.PocketWidth)}×{N(hole.EffectivePocketHeight)} 深 {N(hole.Depth)}" +
                        (hole.Radius > 0 ? $"  四角 R{N(hole.Radius)}" : ""),
                    _ => ""
                };
                return $"{id}  左距 {N(p.X)}  下距 {N(p.Y)}  Ø{N(point.Diameter)} 通{pocket}";
            }).Chunk(2))
                yield return string.Join("    /    ", line);
        }
    }

    static double[]? CustomPlanBoreEdges(MachiningPlan? plan, Map top)
    {
        if (plan?.UsesExplicitRollerMarks != true || top.Projection.ModelOrigin is not { } origin) return null;
        var edges = new List<double>();
        for (int i = 0; i < plan.RollerCenters.Length; i++)
        {
            double radius = plan.RollerDiameters[i] / 2;
            double offset = plan.RollerOffsets[i];
            if (Math.Abs(offset) >= radius) continue;
            double halfWidth = Math.Sqrt(radius * radius - offset * offset);
            double x = origin.X + plan.RollerCenters[i];
            edges.Add(x - halfWidth);
            edges.Add(x + halfWidth);
        }
        return edges.ToArray();
    }

    internal static string DrawingName(string name,int sequence)
    {
        var dated=System.Text.RegularExpressions.Regex.Match(name,@"^辊密封_\d{4}_(.+)$");
        if(dated.Success)return "辊密封"+dated.Groups[1].Value;
        var match=System.Text.RegularExpressions.Regex.Match(name,@"^(?:\d{3}_)?(.+?)_辊密封(?:_|$)");
        string id=match.Success?match.Groups[1].Value:
            System.Text.RegularExpressions.Regex.IsMatch(name,@"^[A-Za-z]*\d+[A-Za-z0-9-]*$")?name:sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return "辊密封"+id;
    }

    static void RenderSheets(Writer writer,IReadOnlyList<StepDrawingPage> pages)
    {
        var scenes=pages.Select((p,i)=>PlanPage(writer,p,i+1)).ToArray();
        double margin=writer.Options.FrameMargin;
        var frame=writer.Resources.Frame;
        double baseWidth=frame?.Boundary.Width ?? 1190,baseHeight=frame?.Boundary.Height ?? 849;
        double bottom=(frame==null ? 155 : frame.TitleTop-frame.Boundary.MinY)+margin;
        double availableWidth=baseWidth-2*margin,availableHeight=baseHeight-bottom-margin;
        if(availableWidth<=0 || availableHeight<=0)throw new InvalidDataException("图框内容区不足，请减小图框边距。");
        double factor=Math.Max(1,scenes.Max(s=>Math.Max(s.Bounds.Width/availableWidth,s.Bounds.Height/availableHeight)));
        double sheetWidth=baseWidth*factor,sheetHeight=baseHeight*factor;
        for(int i=0;i<scenes.Length;i++)
        {
            double sheetY=-i*(sheetHeight+writer.Options.SheetGap);
            if(writer.Options.IncludeFrame)writer.DrawFrame(sheetY,factor,sheetWidth,sheetHeight,DrawingName(pages[i].Name,i+1),i+1);
            Scene scene=scenes[i];Box2 b=scene.Bounds;
            double x=margin*factor+(availableWidth*factor-b.Width)/2-b.MinX;
            double y=sheetY+bottom*factor+(availableHeight*factor-b.Height)/2-b.MinY;
            scene.Render(x,y);
        }
    }

    // Assign close labels to separate dimension rows; numeric values and
    // extension origins stay unchanged when labels need more room.
    static int[] ChainLanes(Writer writer,double[] marks)
    {
        var ends=new List<double>();var lanes=new int[Math.Max(0,marks.Length-1)];
        for(int i=1;i<marks.Length;i++)
        {
            double width=TextWidth(writer.FormatDimension(marks[i]-marks[i-1]),writer.DimensionTextHeight);
            double left=(marks[i]+marks[i-1])/2-width/2,right=left+width;
            int lane=ends.FindIndex(e=>left>e+writer.DimensionTextHeight*.4);
            if(lane<0){lane=ends.Count;ends.Add(right);}else ends[lane]=right;
            lanes[i-1]=lane;
        }
        return lanes;
    }
}
