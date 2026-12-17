using netDxf;
using netDxf.Entities;
using SolidCraftCsvTool;

internal static class DrawingLayoutChecks
{
    public static void Run(string directory)
    {
        // Two independently generated dimensions used to occupy 0.35 of
        // one row: at 12 mm text height their baselines were only 10.08 apart.
        var cut = new FaceCut(MachiningFace.Left,new(CutKind.SlopedStep,15,47.5,150,Rotation:90));
        var machining = new CustomMachining(Cuts:[cut]);
        var row = ModelRules.DefaultRow();
        row[4]="90"; row[5]="200"; row[^1]=machining.Write();
        var plan = new MachiningPlan(ModelRules.Validate([row])[0]);
        Projection2 Rect(string name,double w,double h) => new(name,[],
            [new([new(0,0),new(w,0),new(w,h),new(0,h)],true,"VISIBLE")],new(0,0,w,h));
        var front = Rect("front",plan.Length,90);
        var top = Rect("top",plan.Length,200);
        var end = new Projection2("left",[],
            [new([new(0,0),new(200,0),new(200,15),new(150,42.5),new(150,90),new(0,90)],true,"VISIBLE")],
            new(0,0,200,90),new(100,90));
        var page = new StepDrawingPage("1",front,top,end,DxfFeatureDetector.Analyze(front,top),machining,plan);
        var preview = MachiningDxf.CreatePreview(page,new());
        var labels = preview.Marks.OfType<PreviewLabel>().ToArray();
        if (labels.Any(l=>l.Text.Contains('=') || l.Text.Contains("贯通")) ||
            !new[]{"15","47.5","150","(50)","(27.5)"}.All(value=>labels.Any(l=>l.Text==value)))
            throw new Exception("A rotated step needs on-view dimensions without a machining summary.");
        var shoulder = labels.Single(l=>l.Text=="150");
        var overall = labels.Single(l=>l.Text=="200" && l.Rotation==0);
        if (overall.Position.Y-shoulder.Position.Y < shoulder.Height*2)
            throw new Exception("Left-view 150 and 200 must use separate rows, with 200 outside.");
        var path=Path.Combine(directory,"sloped-step-layout.dxf");
        MachiningDxf.Write(path,page);
        var doc=DxfDocument.Load(path);
        var dims=doc.Entities.Dimensions.ToArray();
        if (dims.Length!=labels.Length || doc.Entities.Texts.Any(t=>t.Layer.Name=="TEXT"))
            throw new Exception("DXF contains a detached machining summary or lost a dimension.");
        // netDxf reads its own rotated linear DIMENSIONs as AlignedDimension
        // (both versions), so verify the projected measurements from group
        // codes rather than the diagonal that its reader would report.
        var records = new List<Dictionary<int,string>>();
        Dictionary<int,string>? record=null;
        var lines=File.ReadAllLines(path);
        for (int i=0;i<lines.Length;i+=2)
        {
            int code=int.Parse(lines[i],System.Globalization.CultureInfo.InvariantCulture);
            if (code==0)
            {
                record=lines[i+1]=="DIMENSION" ? new() : null;
                if (record!=null) records.Add(record);
            }
            else if (record!=null) record[code]=lines[i+1];
        }
        double N(Dictionary<int,string> d,int code)=>double.Parse(d[code],System.Globalization.CultureInfo.InvariantCulture);
        var refs=records.Where(d=>d[1]=="(<>)" && ((int)N(d,70)&7)==0).ToArray();
        if (refs.Length!=2 ||
            !refs.Any(d=>N(d,50)==0 && Math.Abs(N(d,14)-N(d,13)-50)<.01 && Math.Abs(N(d,21)-N(d,20)-8)<.01) ||
            !refs.Any(d=>N(d,50)==90 && Math.Abs(N(d,24)-N(d,23)-27.5)<.01 && Math.Abs(N(d,10)-N(d,11)-8)<.01))
            throw new Exception("The two true slope projections need native dimensions with correctly offset labels.");
        var origin=dims.Single(d=>Math.Abs(d.Measurement-150)<.01).TextReferencePoint;
        foreach (var label in labels)
        {
            double x=origin.X + label.Position.X-shoulder.Position.X;
            double y=origin.Y + label.Position.Y-shoulder.Position.Y;
            if (!dims.Any(d=>Math.Abs(d.TextReferencePoint.X-x)<.01 && Math.Abs(d.TextReferencePoint.Y-y)<.01 &&
                d.Block.Entities.OfType<MText>().Any(t=>t.Value==label.Text &&
                    Math.Abs(t.Position.X-x)<.01 && Math.Abs(t.Position.Y-y)<.01)))
                throw new Exception("Preview, editable reference and cached DXF text differ: "+label.Text);
        }
        Console.WriteLine("PASS: 90° sloped step, native 50 / 27.5 projections, separate 150 / 200 rows, matching preview and DXF.");
    }
}
