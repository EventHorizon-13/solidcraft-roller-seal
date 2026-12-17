using System.Globalization;
using SolidCraftCsvTool;

internal static class JointCompletenessChecks
{
    public static async Task RunAsync(string engine,string template,string directory)
    {
        var row=ModelRules.DefaultRow("EqualJoints");
        row[2]="95"; row[3]="115"; row[4]="90";
        row[6]=row[7]=row[8]=row[9]="1";
        row[14]=row[16]="80"; row[15]=row[17]="10";
        var unequal=row.ToArray(); unequal[0]="UnequalJoints";
        unequal[14]="82";unequal[15]="9";unequal[16]="85";
        var noJoints=row.ToArray(); noJoints[0]="WithoutJoints";
        noJoints[6]=noJoints[7]="0";
        var rows=ModelRules.Validate([row,unequal,noJoints]);
        var progress=new InlineProgress<ExportProgress>(_=>{});
        var options=new DrawingOptions{IncludeFrame=false,OverwriteOutput=true,OutputFileName="joints"};
        ControlClient.HeadlessExecutable=Path.GetFullPath(engine);
        try
        {
            Directory.CreateDirectory(directory);
            const string stamp="1217";
            // This is the same measured projection and layout entry point as
            // the Windows Generate Preview action, not a fake rectangle.
            var captured=await Exporter.PreviewAsync(rows,Path.GetFullPath(template),7878,progress,CancellationToken.None);
            for(int i=0;i<captured.Count;i++)
            {
                var drawing=MachiningDxf.CreatePreview(captured[i],options);
                var labels=drawing.Marks.OfType<PreviewLabel>().ToArray();
                int Count(string value,int rotation)=>labels.Count(t=>t.Text==value && t.Rotation==rotation);
                if(i==0 && (Count("575",0)!=2 || Count("585",0)!=2 || Count("10",0)<4 ||
                    Count("80",90)!=2 || Count("60",90)!=4))
                    throw new Exception("The standard symmetric joints must show independent 10s, both 60/80/60 chains, and 575/585 in preview.");
                if(i==1 && (Count("575",0)!=2 || Count("584",0)!=2 || Count("9",0)<2 || Count("10",0)<2 ||
                    Count("85",90)!=1 || Count("82",90)!=1 || Count("57.5",90)!=2 || Count("59",90)!=2))
                    throw new Exception("Unequal socket/tongue sizes must remain independent in preview.");
                if(i==2 && (Count("575",0)!=2 || Count("10",0)!=0 || Count("80",90)!=0))
                    throw new Exception("Disabled joints must not leak into the next preview row.");
                if(labels.Any(t=>t.Text.Contains('=') || t.Text.Contains("加工")))
                    throw new Exception("Joint measurements may not introduce detached machining notes.");
            }
            var request=new ExportOptions(rows,Path.GetFullPath(template),Path.GetFullPath(directory),7878,10,false,true,
                DateStamp:stamp,ExportStep:true,Drawing:options);
            await Exporter.RunAsync(request,progress,CancellationToken.None);
            CheckDxf(Path.Combine(directory,options.ResolvedFileName), "direct generator", checkDisabled:true);

            // Reopening STEP loses the model parameters, so this exercises the
            // geometry-only recovery separately from the direct generator.
            string[] stepFiles=rows.Take(2).Select(r=>Path.Combine(directory,OutputNames.Part(r.Name,stamp)+".step")).ToArray();
            var fromStep=options with {OutputFileName="reopened-step"};
            await StepDrawingExporter.RunAsync(stepFiles,directory,7878,progress,CancellationToken.None,fromStep);
            CheckDxf(Path.Combine(directory,fromStep.ResolvedFileName),"standalone STEP",checkDisabled:false);
            Console.WriteLine("PASS: full symmetric/unequal joint dimensions in actual preview and DXF; STEP fallback; disabled joints do not leak.");
        }
        finally { ControlClient.HeadlessExecutable=null; }
    }

    static void CheckDxf(string path,string source,bool checkDisabled)
    {
        var dxf=netDxf.DxfDocument.Load(path)??throw new Exception("Cannot reopen "+source);
        if(dxf.Entities.Texts.Any(t=>t.Value.Contains("加工") || t.Value.Contains('=')))
            throw new Exception("Unexpected machining note in "+source);
        // netDxf reads its rotated LinearDimension entities as AlignedDimension.
        // Read DXF groups to validate projected measurements at both sides.
        var dimensions=new List<Dictionary<int,string>>();
        Dictionary<int,string>? dim=null;
        var lines=File.ReadAllLines(path);
        for(int i=0;i<lines.Length;i+=2)
        {
            int code=int.Parse(lines[i],CultureInfo.InvariantCulture);
            if(code==0)
            {
                dim=lines[i+1]=="DIMENSION"?new():null;
                if(dim!=null) dimensions.Add(dim);
            }
            else if(dim!=null) dim[code]=lines[i+1];
        }
        static double N(Dictionary<int,string> d,int code)=>double.Parse(d[code],CultureInfo.InvariantCulture);
        var flat=dimensions.Where(d=>((int)N(d,70)&7)==0).ToArray();
        var sheets=flat.GroupBy(d=>N(d,21)>0 ? 0 : N(d,21)>-1000 ? 1 : 2).OrderBy(g=>g.Key).ToArray();
        if(sheets.Length!=(checkDisabled?3:2)) throw new Exception("Unexpected sheet count in "+source);
        // DXF batch naming sorts STEP inputs. Recognize each by its uniquely
        // measured total rather than assuming export order.
        foreach(var data in sheets)
        {
            var axisX=data.Where(d=>Math.Abs(N(d,50))<.01).ToArray();
            var axisY=data.Where(d=>Math.Abs(N(d,50)-90)<.01).ToArray();
            static bool Is(double a,double b)=>Math.Abs(a-b)<.03;
            int Width(double value)=>axisX.Count(d=>Is(Math.Abs(N(d,14)-N(d,13)),value));
            var left=axisY.Where(d=>N(d,13)<axisX.Min(h=>N(h,13))+2).ToArray();
            int LeftHeight(double value)=>left.Count(d=>Is(Math.Abs(N(d,24)-N(d,23)),value));
            bool equal=Width(585)>0, unequal=Width(584)>0;
            if(equal || unequal)
            {
                double overall=equal?585:584;
                if(Width(575)!=2 || Width(overall)!=2 || Width(10)<(equal?4:2) ||
                    (equal ? LeftHeight(80)!=1 || LeftHeight(60)!=2 :
                        LeftHeight(85)!=1 || LeftHeight(57.5)!=2 || Width(9)<2))
                    throw new Exception("Missing baseline or independently measured left joint in "+source);
            }
            else if(!checkDisabled || Width(575)!=2 || Width(10)!=0)
                throw new Exception("Disabled joints must remain disabled in "+source);
        }
    }

    sealed class InlineProgress<T>(Action<T> callback) : IProgress<T>
    {
        public void Report(T value)=>callback(value);
    }
}
