namespace SolidCraftCsvTool;

internal static partial class MachiningDxf
{
    sealed record EndGroove(double OuterX,double InnerX,double[] Heights,bool Left);

    static void DrawHoleDiameters(Writer w,Map front,IReadOnlyList<ArcPath> arcs)
    {
        var holes=new List<(Point2 Center,double Radius)>();
        Point2[] points=front.Projection.Polylines.Where(p=>!IsHidden(p.Layer)).SelectMany(p=>p.Points).Select(front.P).ToArray();
        foreach(var arc in arcs.Where(a=>a.Layer=="VISIBLE"&&a.SweepDegrees>=15&&
            (Math.Abs(a.Center.Y-front.Max.Y)<.08||Math.Abs(a.Center.Y-front.Min.Y)<.08)))
        {
            Point2 center=arc.Center;double radius=arc.Radius;
            var fit=points.Where(p=>Math.Abs(Distance(p,center)-radius)<.08).ToArray();
            if(fit.Length>=8&&TryFitCircle(fit,center,out var c,out var r)&&Distance(c,center)<.1&&Math.Abs(r-radius)<.1){center=c;radius=r;}
            if(!holes.Any(h=>Distance(h.Center,center)<.1&&Math.Abs(h.Radius-radius)<.02))holes.Add((center,radius));
        }
        foreach(var group in holes.GroupBy(h=>Math.Round(h.Radius*2,2)))
        {
            var hole=group.OrderByDescending(h=>h.Center.X-h.Radius>=front.Min.X-.05&&h.Center.X+h.Radius<=front.Max.X+.05).First();
            double direction=Math.Abs(hole.Center.Y-front.Max.Y)<.1?-1:1;
            Point2 label=hole.Radius>=w.DimensionTextHeight*1.5 ?
                new(hole.Center.X+hole.Radius*.4,hole.Center.Y+direction*hole.Radius*.3) :
                new(hole.Center.X,front.Max.Y+w.DimensionRow*2);
            w.Placement.Diameter(hole.Center,hole.Radius,label);
        }
    }

    static EndGroove? FindGroove(Map map,bool left)
    {
        var b=map.Projection.Bounds;double outer=left?b.MinX:b.MaxX;
        // A shoulder may be split at projected intersections, or hidden by
        // a bevel. Join collinear fragments before looking for the two shoulders.
        var horizontal=StraightEdges(map.Projection,true)
            .Where(e=>Math.Abs(e.A.Y-e.B.Y)<.01 && Math.Abs(e.A.X-e.B.X)>1e-5)
            .Select(e=>(Y:(e.A.Y+e.B.Y)/2,Lo:Math.Min(e.A.X,e.B.X),Hi:Math.Max(e.A.X,e.B.X)))
            .Where(e=>e.Y>b.MinY+.05 && e.Y<b.MaxY-.05)
            .OrderBy(e=>e.Y).ToArray();

        var joined=new List<Line2>();
        // Collect the actual level first, then sort that level by X. Sorting
        // by raw Y then X interleaves the two ends when a DXF export subdivides
        // a shoulder into sub-millimetre segments with tiny Y round-off.
        for (int start=0;start<horizontal.Length;)
        {
            double y=horizontal[start].Y;
            int end=start+1;
            while(end<horizontal.Length && horizontal[end].Y-y<.02) end++;
            var runs=horizontal[start..end].OrderBy(e=>e.Lo);
            double lo=double.NaN,hi=double.NaN;
            foreach (var edge in runs)
            {
                if (edge.Lo<=hi+.02) hi=Math.Max(hi,edge.Hi);
                else
                {
                    if (double.IsFinite(lo)) joined.Add(new(new(lo,y),new(hi,y),"VISIBLE"));
                    lo=edge.Lo;hi=edge.Hi;
                }
            }
            if (double.IsFinite(lo)) joined.Add(new(new(lo,y),new(hi,y),"VISIBLE"));
            start=end;
        }
        var steps=joined.Where(e=>e.A.Y>b.MinY+.05&&e.A.Y<b.MaxY-.05&&
            Math.Abs(e.A.X-e.B.X)>.2&&Math.Abs(e.A.X-e.B.X)<=Math.Min(b.Width*.18,b.Height*.5)&&
            (Math.Abs(e.A.X-outer)<.05||Math.Abs(e.B.X-outer)<.05)).ToArray();
        if(steps.Length==0)return null;
        var groups=steps.GroupBy(e=>Math.Round(Math.Abs(e.A.X-e.B.X),2)).OrderByDescending(g=>g.Count());
        var pair=groups.FirstOrDefault(g=>g.Select(e=>Math.Round(e.A.Y,2)).Distinct().Count()>=2);
        if(pair==null)return null;
        double depth=pair.Average(e=>Math.Abs(e.A.X-e.B.X));
        return new(outer,outer+(left?depth:-depth),IncludeEnds(pair.Select(e=>e.A.Y).ToArray(),b.MinY,b.MaxY),left);
    }
    static bool HasProjectedTongue(Map map,EndGroove? groove)
    {
        if (groove is not {Left:false, Heights.Length:4}) return false;
        var (min,lo,hi,max)=(groove.Heights[0],groove.Heights[1],groove.Heights[2],groove.Heights[3]);
        var edges=StraightEdges(map.Projection).Where(e=>Math.Abs(e.A.X-e.B.X)<.02).ToArray();
        bool Crosses(double x,double y) => edges.Any(e =>
            Math.Abs((e.A.X+e.B.X)/2-x)<.02 && y>=Math.Min(e.A.Y,e.B.Y)-.02 &&
            y<=Math.Max(e.A.Y,e.B.Y)+.02);
        double lower=(min+lo)/2, upper=(hi+max)/2;
        // The end tip is present only inside the two shoulders. Use the
        // inset shoulder root on both flanks as independent confirmation.
        return Crosses(groove.OuterX,(lo+hi)/2) &&
            !Crosses(groove.OuterX,lower) && !Crosses(groove.OuterX,upper) &&
            Crosses(groove.InnerX,lower) && Crosses(groove.InnerX,upper);
    }
    static void DrawGroove(Writer w,Map map,EndGroove groove)
    {
        int[] lanes=ChainLanes(w,groove.Heights);
        for(int i=1;i<groove.Heights.Length;i++)
        {
            double feature=groove.OuterX+map.Dx;
            double x=feature+(groove.Left?-1:1)*w.DimensionRow*(lanes[i-1]+1);
            Vertical(w,feature,x,map.Dy+groove.Heights[i-1],map.Dy+groove.Heights[i],w.FormatDimension(groove.Heights[i]-groove.Heights[i-1]));
        }
        // Keep the depth dimension at the actual upper shoulder of the joint.
        // Its definition points and text stay beside the groove, not below the sheet.
        double shoulder=map.Dy+groove.Heights[^2];
        double opening=groove.Heights[^2]-groove.Heights[1];
        // Leave room above the number, including the short-label extension
        // outside the groove. Otherwise the shoulder witness runs through 9/10.
        double inset=Math.Min(w.DimensionRow*.9,Math.Max(w.DimensionTextHeight*1.4+w.TextGap,opening*.25));
        Horizontal(w,map.Dx+groove.OuterX,map.Dx+groove.InnerX,shoulder,shoulder-inset,w.FormatDimension(Math.Abs(groove.InnerX-groove.OuterX)));
    }

    static void DrawPlanGrooves(Writer w,Map map,IReadOnlyList<ArcPath> frontArcs,double[]? explicitBoreEdges,double[]? lowerEdges,EndGroove? left,EndGroove? right,RollerStep? step)
    {

        var b=map.Projection.Bounds;
        // A real 1 mm end fragment may connect the last half-hole tangent to the
        // body end. Ignore only degenerate geometry; dropping this fragment shortens
        // the plan span and makes the final dimension chain 1 mm short.
        var topEdges=StraightEdges(map.Projection).Where(e=>Math.Abs(e.A.Y-b.MaxY)<.02&&Math.Abs(e.B.Y-b.MaxY)<.02&&Math.Abs(e.A.X-e.B.X)>.05).ToArray();
        double bodyMin=topEdges.Length==0?b.MinX:topEdges.Min(e=>Math.Min(e.A.X,e.B.X));
        double bodyMax=topEdges.Length==0?b.MaxX:topEdges.Max(e=>Math.Max(e.A.X,e.B.X));
        // Front-view circles and plan-view bore edges share the aligned X axis.
        // Use fitted circle tangents, never tessellation vertices or unrelated
        // joint lines, for edge-to-bore / bore-width / web-width dimensions.
        var circles=frontArcs.Where(a=>a.Layer=="VISIBLE"&&a.SweepDegrees>=15).ToArray();
        // Match the middle holes to actual plan edges. The two projections can
        // have different clipping bounds at their ends; normalizing both to zero
        // alone shifts the first and last measurements while middle widths agree.
        var planEdges=StraightEdges(map.Projection).Where(e=>Math.Abs(e.A.X-e.B.X)<.01&&Math.Abs(e.A.Y-e.B.Y)>=b.Height*.4)
            .Select(e=>(e.A.X+e.B.X)/2).Where(x=>x>bodyMin+.05&&x<bodyMax-.05&&
                (left==null||Math.Abs(x-left.InnerX)>.05)&&(right==null||Math.Abs(x-right.InnerX)>.05)).Distinct().ToArray();
        var references=circles.Where(a=>a.SweepDegrees>=170).ToArray();
        if(references.Length==0)references=circles;
        var offsets=new List<double>();
        foreach(var arc in references)
            if(planEdges.Length>=2)
            {
                double a=arc.Center.X-arc.Radius+b.MinX,z=arc.Center.X+arc.Radius+b.MinX;
                double nearA=planEdges.MinBy(p=>Math.Abs(p-a)),nearZ=planEdges.MinBy(p=>Math.Abs(p-z));
                double tolerance=Math.Max(.1,arc.Radius*.35);
                if(nearZ-nearA>.2&&Math.Abs((nearZ-nearA)-arc.Radius*2)<.2&&
                    Math.Abs(nearA-a)<=tolerance&&Math.Abs(nearZ-z)<=tolerance)
                    offsets.Add(((nearA-a)+(nearZ-z))/2);
            }
        // A lone projection fragment is not enough to calibrate a hole pair.
        if(offsets.Count==0)planEdges=[];
        offsets.Sort();
        double alignment=offsets.Count==0?0:offsets.Count%2==1?offsets[offsets.Count/2]:(offsets[offsets.Count/2-1]+offsets[offsets.Count/2])/2;
        double[] boreEdges=circles.SelectMany(a=>new[]{a.Center.X-a.Radius+b.MinX+alignment,a.Center.X+a.Radius+b.MinX+alignment})
            // Keep analytic tangents after alignment. A nearby projected joint
            // or clipping edge is not the bore tangent, especially at half holes.
            .Where(x=>x>=bodyMin-.05&&x<=bodyMax+.05).ToArray();
        // Explicit cuts can have a chord smaller than the diameter, or be entirely below the top.
        var marks=(explicitBoreEdges ?? (boreEdges.Length>0 ? boreEdges : AxisMarks(map.Projection,true)))
            .Where(x=>x>=bodyMin-.05&&x<=bodyMax+.05&&
                (left==null||Math.Abs(x-left.InnerX)>.05||Math.Abs(x-bodyMin)<.05||Math.Abs(x-bodyMax)<.05)&&
                (right==null||Math.Abs(x-right.InnerX)>.05||Math.Abs(x-bodyMin)<.05||Math.Abs(x-bodyMax)<.05)).ToArray();
        marks=IncludeEnds(marks,bodyMin,bodyMax);
        if(marks.Length>2)DrawHorizontalChain(w,map,marks,map.Max.Y+w.DimensionRow);
        int reservedRows = 0;
        if (lowerEdges != null)
        {
            var lower = IncludeEnds(lowerEdges.Where(x => x >= bodyMin - .05 && x <= bodyMax + .05).ToArray(), bodyMin, bodyMax);
            if (lower.Length > 2)
            {
                DrawHorizontalChainBelow(w, map, lower, map.Min.Y - w.DimensionRow);
                reservedRows = 1 + ChainLanes(w, lower).DefaultIfEmpty(0).Max();
            }
        }
        DrawLowerDimensions(w,map,reservedRows);
        double heightColumn=left==null?1:2+ChainLanes(w,left.Heights).DefaultIfEmpty(0).Max();
        if (step != null)
        {
            double split = step.FromBack ? map.Max.Y - step.Depth : map.Min.Y + step.Depth;
            double lane = map.Min.X - heightColumn * w.DimensionRow;
            Vertical(w, map.Min.X, lane, map.Min.Y, split, w.FormatDimension(split - map.Min.Y));
            Vertical(w, map.Min.X, lane, split, map.Max.Y, w.FormatDimension(map.Max.Y - split));
            heightColumn++;
        }
        Vertical(w,map.Min.X,map.Min.X-w.DimensionRow*heightColumn,map.Min.Y,map.Max.Y,w.FormatDimension(map.Height),overall:true);
        if(left!=null)DrawGroove(w,map,left);
        if(right!=null)DrawGroove(w,map,right);
    }

    static void DrawEndSizeAndBevel(Writer w,Map map)
    {
        var b=map.Projection.Bounds;
        bool On(double value,double edge)=>Math.Abs(value-edge)<.03;
        var bevels=StraightEdges(map.Projection).Where(e=>Math.Abs(e.A.X-e.B.X)>.2&&Math.Abs(e.A.Y-e.B.Y)>.2&&
            ((On(e.A.X,b.MinX)||On(e.A.X,b.MaxX))&&(On(e.B.Y,b.MinY)||On(e.B.Y,b.MaxY))||
             (On(e.B.X,b.MinX)||On(e.B.X,b.MaxX))&&(On(e.A.Y,b.MinY)||On(e.A.Y,b.MaxY))))
            .DistinctBy(e=>(Math.Round(Math.Min(e.A.X,e.B.X),2),Math.Round(Math.Min(e.A.Y,e.B.Y),2),Math.Round(Math.Max(e.A.X,e.B.X),2),Math.Round(Math.Max(e.A.Y,e.B.Y),2))).ToArray();
        bool left=bevels.Any(e=>On(e.A.X,b.MinX)||On(e.B.X,b.MinX));
        bool top=bevels.Any(e=>On(e.A.Y,b.MaxY)||On(e.B.Y,b.MaxY));
        Horizontal(w,map.Min.X,map.Max.X,map.Max.Y,map.Max.Y+w.DimensionRow*(top?2:1),w.FormatDimension(map.Width),overall:true);
        Vertical(w,map.Min.X,map.Min.X-w.DimensionRow*(left?2:1),map.Min.Y,map.Max.Y,w.FormatDimension(map.Height),overall:true);
        foreach(var edge in bevels)
        {
            bool atLeft=On(edge.A.X,b.MinX)||On(edge.B.X,b.MinX),atTop=On(edge.A.Y,b.MaxY)||On(edge.B.Y,b.MaxY);
            double featureY=atTop?map.Max.Y:map.Min.Y,featureX=atLeft?map.Min.X:map.Max.X;
            Horizontal(w,map.Dx+edge.A.X,map.Dx+edge.B.X,featureY,featureY+(atTop?1:-1)*w.DimensionRow,w.FormatDimension(Math.Abs(edge.A.X-edge.B.X)));
            Vertical(w,featureX,featureX+(atLeft?-1:1)*w.DimensionRow,map.Dy+edge.A.Y,map.Dy+edge.B.Y,w.FormatDimension(Math.Abs(edge.A.Y-edge.B.Y)));
        }
    }
}
