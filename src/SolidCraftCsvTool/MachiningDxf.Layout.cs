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
    static double TextWidth(string value,double height) => Math.Max(height*.7,value.Sum(c => c switch
    {
        '.' or ',' or ' ' => .35, '(' or ')' => .45, 'Ø' => .85, > (char)127 => 1.1, _ => .72
    }) * height);
    static Box2 TextBounds(string value,Point2 at,double height,double rotation)
    {
        double width=TextWidth(value,height);
        return Math.Abs(rotation%180)>45 ? new(at.X-height*.6,at.Y-width/2,at.X+height*.6,at.Y+width/2) :
            new(at.X-width/2,at.Y-height*.6,at.X+width/2,at.Y+height*.6);
    }
    static Map Normalize(Projection2 p) => new(p,-p.Bounds.MinX,-p.Bounds.MinY);
    // Plan each view separately: dimension positions and text extents are part
    // of the view, not an afterthought when placing the three projections.
    static PageViews PlanPage(Writer writer, StepDrawingPage page)
    {
        if (!page.End.Name.Equals("left",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("第一角投影要求左视图位于主视图右侧，不能使用右视图。");
        Map front=Normalize(page.Front),top=Normalize(page.Top),end=Normalize(page.End);
        EndGroove? Joint(bool left, (double Width, double Depth)? size)
        {
            if (size is not { } joint) return page.Joints == null ? FindGroove(top, left) : null;
            var bounds = top.Projection.Bounds;
            double x = left ? bounds.MinX : bounds.MaxX;
            double margin = (bounds.Height - joint.Width) / 2;
            return new EndGroove(x, x + (left ? joint.Depth : -joint.Depth),
                IncludeEnds([bounds.MinY + margin, bounds.MaxY - margin], bounds.MinY, bounds.MaxY), left);
        }
        var socket = Joint(true, page.Joints is {} joints ? joints.Socket : page.Plan?.Socket);
        var tongue = Joint(false, page.Joints is {} observed ? observed.Tongue : page.Plan?.Tongue);
        IReadOnlyList<ArcPath> frontArcs=[];
        Scene View(Map map, MachiningFace face, Action<IReadOnlyList<ArcPath>> annotate) => writer.Record(() =>
        {
            var arcs = DrawView(writer, map);
            writer.Placement = new ViewPlacement(writer, map);
            annotate(arcs);
            DrawMachiningDimensions(writer, map, page.Plan, face);
            writer.Placement.Render();
        });
        var frontScene = View(front, MachiningFace.Front, arcs =>
        {
            frontArcs = arcs;
            DrawFrontAnnotations(writer,front,frontArcs,page.Plan?.UsesExplicitRollerMarks == true, socket, tongue, page.Joints?.Tongue != null || page.Plan?.Tongue != null || HasProjectedTongue(top,tongue));
            DrawExplicitRollerDimensions(writer,front,page.Plan);
        });
        var planScene = View(top, MachiningFace.Top, _ =>
            DrawPlanAnnotations(writer,top,frontArcs.Where(a=>Math.Abs(a.Center.Y-front.Max.Y)<.08||Math.Abs(a.Center.Y-front.Min.Y)<.08).ToArray(),
                CustomPlanBoreEdges(page.Plan, top, page.Plan?.Step?.FromBack == true),
                page.Plan?.Step is { } bore ? CustomPlanBoreEdges(page.Plan, top, !bore.FromBack) : null, socket, tongue, page.Plan?.Step));
        var endScene = View(end, MachiningFace.Left, _ => DrawEndAnnotations(writer,end));
        return new(frontScene, planScene, endScene);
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
        if (plan.Step is { } step && centers.Length > 0)
        {
            double radius = step.Diameter / 2;
            int first = indices.First();
            var center = centers.OrderByDescending(c => c.X - radius >= view.Min.X - .05 &&
                c.X + radius <= view.Max.X + .05).ThenByDescending(c => c.X != centers[first].X).First();
            double side = center.X + radius > view.Max.X + .05 ? -1 : 1;
            w.Placement.Diameter(center, radius, new Point2(center.X + side * radius * .4, center.Y - radius * .65));
        }
        foreach(int i in indices)
        {
            var center=centers[i]; double radius=plan.RollerDiameters[i]/2;
            var label=new Point2(center.X+radius*.4,center.Y-radius*.3);
            w.Placement.Diameter(center,radius,label);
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
        writer.Placement.Callouts.Add(() => DrawLocalHoleDimensions(writer,view,marks.Select(m => (m.Hole,m.Point)).ToArray(),Project));
        // Exact profile parameters, after mirror/rotation. Project both real
        // endpoints of a sloping edge; supplemental dimensions are reference
        // dimensions, not an extra constraint on the manufacturing tolerances.
        double row = writer.DimensionRow;
        foreach (var (cut, polygon) in plan.Cuts.Where(c => c.Cut.Face == face))
        {
            foreach (var (_, a, b) in MachiningPlan.CutDimensions(width, height, cut.Profile))
            {
                var p = Project(a); var q = Project(b);
                if (Math.Abs(p.Y - q.Y) < .05)
                    Horizontal(writer, p.X, q.X, p.Y, p.Y > datum.Y + height/2 ? view.Max.Y + row : view.Min.Y - row,
                        writer.FormatDimension(Math.Abs(p.X - q.X)));
                else
                    Vertical(writer, p.X, p.X > datum.X + width/2 ? view.Max.X + row : view.Min.X - row,
                        p.Y, q.Y, writer.FormatDimension(Math.Abs(p.Y - q.Y)));
            }
            if (cut.Profile.Kind == CutKind.SlopedStep)
            {
                var p = Project(polygon[0]); var q = Project(polygon[^1]);
                var corner = Project(polygon[1]);
                Horizontal(writer,p.X,q.X,p.Y,corner.Y > datum.Y+height/2 ? view.Max.Y+row : view.Min.Y-row,
                    writer.FormatDimension(Math.Abs(p.X-q.X)),q.Y,reference:true);
                Vertical(writer,p.X,corner.X > datum.X+width/2 ? view.Max.X+row : view.Min.X-row,
                    p.Y,q.Y,writer.FormatDimension(Math.Abs(p.Y-q.Y)),q.X,reference:true);
            }
        }

        // A blind cut is located by its start surface and the depth dimension
        // in an orthogonal view. No parameter dump or detached machining note.
        foreach (var (cut, polygon) in plan.Cuts)
        {
            if (cut.Profile.Depth is not double depth) continue;
            bool opposite = cut.Profile.FromOpposite;
            double u = polygon.Average(p => p.X);
            if (face == MachiningFace.Top && cut.Face == MachiningFace.Front)
            {
                double start = opposite ? plan.Width : 0;
                Vertical(writer,datum.X+u,view.Min.X-row,datum.Y+start,datum.Y+start+(opposite?-depth:depth),writer.FormatDimension(depth));
            }
            if (face == MachiningFace.Front && cut.Face == MachiningFace.Top)
            {
                double start = opposite ? 0 : plan.Height;
                Vertical(writer,datum.X+u,view.Max.X+row,datum.Y+start,datum.Y+start+(opposite?depth:-depth),writer.FormatDimension(depth));
            }
            if (face == MachiningFace.Front && cut.Face == MachiningFace.Left)
            {
                double start = opposite ? plan.Length : 0;
                Horizontal(writer,datum.X+start,datum.X+start+(opposite?-depth:depth),datum.Y+polygon.Average(p=>p.Y),
                    view.Min.Y-row,writer.FormatDimension(depth));
            }
        }
    }

    static IEnumerable<(HoleArray Hole, DrillPoint Point)> DrillMarks(MachiningPlan plan, MachiningFace face)
    {
        foreach (var hole in plan.Holes.Where(hole => hole.Face == face))
            foreach (var point in plan.DrillPoints(hole))
                yield return (hole, point);
    }

    // Local callouts point to the actual machined feature. Never replace hole
    // dimensions with an ID or a detached coordinate table.
    static void DrawLocalHoleDimensions(Writer w,Map view,
        IReadOnlyList<(HoleArray Hole,DrillPoint Point)> marks,Func<Point2,Point2> project)
    {
        double h=w.DimensionTextHeight;
        var occupied=w.Placement.Labels;
        var features=marks.Select(m =>
        {
            var c=project(m.Point.Center);
            double rx=(m.Hole.Kind==HoleKind.Through?m.Point.Diameter:m.Hole.PocketWidth)/2;
            double ry=(m.Hole.Kind==HoleKind.Through?m.Point.Diameter:m.Hole.EffectivePocketHeight)/2;
            return new Box2(c.X-rx,c.Y-ry,c.X+rx,c.Y+ry);
        }).ToArray();
        bool Overlaps(Box2 a,Box2 b)=>a.MinX<b.MaxX+h*.3&&a.MaxX>b.MinX-h*.3&&a.MinY<b.MaxY+h*.3&&a.MaxY>b.MinY-h*.3;
        // Location chains already locate every center. Repeated holes with the
        // same size and pocket dimensions share one local callout, otherwise a
        // second identical hole or group adds a redundant leader line.
        var representatives = marks
            .GroupBy(m => (m.Hole.Kind, m.Point.Diameter, m.Hole.PocketWidth,
                m.Hole.EffectivePocketHeight, m.Hole.Depth, m.Hole.Radius))
            .Select(group => group.OrderBy(m => m.Point.Center.Y).ThenBy(m => m.Point.Center.X).First());
        foreach(var mark in representatives.Select((m,i)=>(m.Hole,m.Point,Index:i)))
        {
            var c=project(mark.Point.Center); var hole=mark.Hole;
            string diameter="Ø"+w.FormatDimension(mark.Point.Diameter);
            bool pocket=hole.Kind!=HoleKind.Through;
            double rx=(pocket?hole.PocketWidth:mark.Point.Diameter)/2;
            double ry=(pocket?hole.EffectivePocketHeight:mark.Point.Diameter)/2;
            string[] lines=pocket
                ? [diameter+" 通",hole.Kind==HoleKind.RoundCounterbore
                    ? "沉 Ø"+w.FormatDimension(hole.PocketWidth)+" 深"+w.FormatDimension(hole.Depth)
                    : "沉 "+w.FormatDimension(hole.PocketWidth)+"×"+w.FormatDimension(hole.EffectivePocketHeight)+" 深"+w.FormatDimension(hole.Depth)+(hole.Radius>0?" R"+w.FormatDimension(hole.Radius):"")]
                : [diameter];
            double width=lines.Max(line=>TextWidth(line,h));
            double blockHeight=pocket?h*2.9:h*1.2;
            var candidates=new List<(Point2 Tip,Point2 Elbow,Point2 Text,Box2 Box,double Score)>();
            // Prefer compact placement beside the feature, not above the entire view.
            foreach(int side in new[]{1,-1})
                for(int lane=0;lane<16;lane++)
                    foreach(int vertical in new[]{1,-1})
                    {
                        double dx=rx+h*2+lane*h*.65;
                        double dy=vertical*(ry+h*(.9+lane*1.4));
                        // The leader starts on the actual left/right boundary,
                        // including rectangular pockets with unequal sides.
                        var tip=new Point2(c.X+side*rx,c.Y);
                        var elbow=new Point2(c.X+side*dx,c.Y+dy);
                        var center=new Point2(elbow.X+side*(width/2+h*.5),elbow.Y);
                        var box=new Box2(center.X-width/2,center.Y-blockHeight/2,center.X+width/2,center.Y+blockHeight/2);
                        if(features.Any(f=>Overlaps(box,f))||!w.Placement.Clear(box))continue;
                        double outside=Math.Max(0,view.Min.X-box.MinX)+Math.Max(0,box.MaxX-view.Max.X)+
                            Math.Max(0,view.Min.Y-box.MinY)+Math.Max(0,box.MaxY-view.Max.Y);
                        candidates.Add((tip,elbow,center,box,dx+Math.Abs(dy)+outside*2));
                    }
            // Dense arrays may require more space; extend beside the view, not into a table.
            if(candidates.Count==0)
            {
                double right=Math.Max(view.Max.X,occupied.Select(f=>f.MaxX).DefaultIfEmpty(view.Max.X).Max())+h*2;
                var center=new Point2(right+width/2,c.Y);
                var box=new Box2(right,c.Y-blockHeight/2,right+width,c.Y+blockHeight/2);
                candidates.Add((new(c.X+rx,c.Y),new(right-h*.5,c.Y),center,box,double.MaxValue));
            }
            var best=candidates.OrderBy(v=>v.Score).First();
            occupied.Add(best.Box);
            if(!pocket)
            {
                w.DiameterDimension(c,mark.Point.Diameter/2,best.Text);
                continue;
            }
            double sideSign=Math.Sign(best.Elbow.X-c.X);
            var shelfEnd=new Point2(best.Text.X+sideSign*(width/2+h*.25),best.Elbow.Y);
            w.Line(best.Tip,best.Elbow);
            w.Line(best.Elbow,shelfEnd);
            Arrow(w,best.Tip,best.Elbow,Math.Min(w.ArrowSize,Math.Min(rx,ry)*.7));
            // Two compact rows above/below the shelf, immediately at the hole.
            w.Text(lines[0],new(best.Text.X,best.Elbow.Y+h*.85),h);
            w.Text(lines[1],new(best.Text.X,best.Elbow.Y-h*.85),h);
        }
    }

    static double[]? CustomPlanBoreEdges(MachiningPlan? plan, Map top, bool large)
    {
        if (plan?.UsesExplicitRollerMarks != true || top.Projection.ModelOrigin is not { } origin) return null;
        var edges = new List<double>();
        for (int i = 0; i < plan.RollerCenters.Length; i++)
        {
            double radius = (large ? plan.Step!.Diameter : plan.RollerDiameters[i]) / 2;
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

    sealed record PageViews(Scene Front, Scene Top, Scene End)
    {
        public Scene Arrange(Writer writer, out double factor)
        {
            var frame = writer.Resources.Frame;
            double width = frame?.Boundary.Width ?? 1190, height = frame?.Boundary.Height ?? 849;
            // The built-in border is inset 20 mm, with its title line at 135.
            double inset = frame == null ? 20 : 0;
            double bottom = frame == null ? 135 : frame.TitleTop - frame.Boundary.MinY;
            double usableX = width - 2 * inset, usableY = height - inset - bottom;
            double margin = writer.Options.FrameMargin, gap = writer.Options.ViewGap;
            if (usableX <= 2 * margin || usableY <= 2 * margin)
                throw new InvalidDataException("图框内容区不足，请减小图框边距。");

            // Keep the two shared projection axes fixed. Use both views when
            // measuring a row/column so a long leader cannot enter another view.
            Box2 f = Front.Bounds, t = Top.Bounds, e = End.Bounds;
            double columnRight = Math.Max(f.MaxX,t.MaxX), rowBottom = Math.Min(f.MinY,e.MinY);
            double occupiedX = columnRight - Math.Min(f.MinX,t.MinX) + e.Width;
            double occupiedY = Math.Max(f.MaxY,e.MaxY) - rowBottom + t.Height;
            factor = Math.Max(1,Math.Max((occupiedX+gap)/(usableX-2*margin),(occupiedY+gap)/(usableY-2*margin)));

            // Equalize the two margins and the inter-view space on each axis,
            // subject to the user's minimum clearances. Do not scale geometry.
            double Gap(double free, double minMargin) => Math.Max(gap,Math.Min(free/3,free-2*minMargin));
            double dx = Gap(usableX*factor-occupiedX,margin*factor);
            double dy = Gap(usableY*factor-occupiedY,margin*factor);
            var scene = new Scene();
            scene.Include(Front);
            scene.Include(Top,0,rowBottom-dy-t.MaxY);
            scene.Include(End,columnRight+dx-e.MinX,0);
            return scene;
        }
    }

    static Box2 RenderSheet(Writer writer, StepDrawingPage page, string outputName, int number, int count,
        double? previousBottom = null)
    {
        var frame = writer.Resources.Frame;
        double width = frame?.Boundary.Width ?? 1190, height = frame?.Boundary.Height ?? 849;
        double bottom = frame == null ? 135 : frame.TitleTop-frame.Boundary.MinY;
        double inset = frame == null ? 20 : 0;
        var scene = PlanPage(writer,page).Arrange(writer,out double factor);
        double sheetWidth = width*factor, sheetHeight = height*factor;
        double sheetY = previousBottom is double y ? y - sheetHeight - writer.Options.SheetGap : 0;
        if(writer.Options.IncludeFrame) writer.DrawFrame(sheetY,factor,sheetWidth,sheetHeight,DrawingName(page.Name,number),number);
        writer.DrawFooter(sheetY, sheetWidth, sheetHeight, outputName, number, count);
        var b = scene.Bounds;
        scene.Render((sheetWidth-b.Width)/2-b.MinX, sheetY+((height-inset+bottom)*factor-b.Height)/2-b.MinY);
        return new(0, sheetY, sheetWidth, sheetY+sheetHeight);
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
