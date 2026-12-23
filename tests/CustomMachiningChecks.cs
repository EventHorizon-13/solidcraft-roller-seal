using SolidCraftCsvTool;

internal static class CustomMachiningChecks
{
    public static void CheckRollerChains()
    {
        var standard = ModelRules.Validate([ModelRules.DefaultRow()])[0];
        var defaults = new MachiningPlan(standard);
        CutGuideChecks.Run(defaults);
        foreach (bool back in new[] { false, true })
        {
            var step = new RollerStep(100, 160, back);
            var row = new[] { "A", "5", "80", "115", "110", "200", "1", "1", "1", "1", "0", "0", "30", "30",
                "82", "9", "85", "10", new CustomMachining(Step: step).Write() };
            var prepared = ModelRules.Validate([row])[0];
            var plan = new MachiningPlan(prepared);
            if (plan.Step != step || plan.Width - step.Depth != 40 || plan.RollerCenters.Length != 6 ||
                plan.RollerCenters[^1] != 575 || !plan.HasCustomRollers)
                throw new InvalidOperationException("Stepped roller layout or CSV roundtrip failed.");
            foreach (var invalid in new[] { step with { Depth = 0 }, step with { Depth = 200 },
                step with { Diameter = 80 }, step with { Diameter = 115 } })
                Reject(() => new MachiningPlan(prepared with { Machining = new CustomMachining(Step: invalid) }));
        }
        if (defaults.HasCustomRollers || defaults.RollerOffsets.Any(value => value != 0) ||
            !defaults.Distances.SequenceEqual(new double[] { 60, 120, 120, 120, 120, 60 }))
            throw new InvalidOperationException("Blank roller fields must preserve the standard layout.");

        foreach (var (holeCount,left,right,chain,expected) in new (string,bool,bool,double?[],double[])[] {
            ("3.5",false,true,[102.5,155,155,164],[102.5,155,155,164,0]),
            ("3.5",true,false,[164,155,155,102.5],[0,164,155,155,102.5]),
            ("3",true,true,[155,155,164],[0,155,155,164,0]),
            ("3.5",false,true,[102.5,155,155,164,0],[102.5,155,155,164,0]),
            ("3",true,true,[0,155,155,164],[0,155,155,164,0]),
            ("3",true,true,[155,155,164,0],[0,155,155,164,0])
        })
        {
            var row=ModelRules.DefaultRow();
            row[1]=holeCount; row[2]="135"; row[4]=row[5]="120"; row[6]="1"; row[7]="0";
            row[8]=left?"1":"0"; row[9]=right?"1":"0";
            row[^1]=new CustomMachining(RollerChain:chain).Write();
            var plan=new MachiningPlan(ModelRules.Validate([row])[0]);
            if(!plan.Distances.SequenceEqual(expected)||plan.LeftHalf!=left||plan.RightHalf!=right||
               plan.RollerCenters.Length!=4||plan.Length!=expected.Sum())
                throw new Exception("Implicit zero for checked end half hole failed.");
        }
        foreach (var (input, count, length, left, right) in new (string, double, double, bool, bool)[]
        {
            ("60,120*2,130*3,60", 6, 750, false, false),
            ("0,120,130,120*3,0", 5, 610, true, true),
            ("0,120,130,120*2,60", 4.5, 550, true, false),
            ("60,120*2,130,120,0", 4.5, 550, false, true),
            ("-10,120*4,-8", 5, 462, false, false),
            ("10,120,10", 2, 140, false, false),
            ("*,120*4,*", 5, 600, false, false)
        })
        {
            var plan = With(new CustomMachining(RollerChain: MachiningList.ReadChain(input)));
            if ((plan.CountForTemplate, plan.Length, plan.LeftHalf, plan.RightHalf) != (count, length, left, right))
                throw new InvalidOperationException($"Unexpected count or end type for {input}.");
        }
        var edge = With(new CustomMachining(RollerChain: MachiningList.ReadChain("-10,120*4,-8"),
            RollerDiameters: MachiningList.Read("90×2，85，88*2", "孔径"),
            RollerOffsets: MachiningList.Read("5,-7,0*3", "上下偏移")));
        if (edge.RollerCenters[0] != -10 || edge.RollerCenters[^1] != edge.Length + 8 ||
            !edge.RollerDiameters.SequenceEqual(new double[] { 90, 90, 85, 88, 88 }) ||
            !edge.RollerOffsets.SequenceEqual(new double[] { 5, -7, 0, 0, 0 }))
            throw new InvalidOperationException("Signed ends, repeated diameters and per-center offsets must reach the model plan.");
        Reject(() => MachiningList.Read("120*0", "孔距"));
        Reject(() => MachiningList.Read("120*501", "孔距"));
        Reject(() => With(new CustomMachining(RollerChain: MachiningList.ReadChain("60,-1,60"))));
        Reject(() => With(new CustomMachining(RollerChain: MachiningList.ReadChain("-45,120,60"))));
        Reject(() => With(new CustomMachining(RollerChain: MachiningList.ReadChain("-40,120,60"), RollerOffsets: [30, 0])));
        var (_, height, _) = defaults.Size(MachiningFace.Top);
        double first = height / 5, pitch = height / 5;
        var legacyHole = new HoleArray(MachiningFace.Top,HoleKind.Through,65,first,2,Columns:2,Rows:3,PitchU:120,PitchV:pitch);
        var verticalHole = legacyHole with { Vertical = [first,pitch,pitch/2] };
        var actual = defaults.DrillPoints(verticalHole);
        if (actual.Length != 6 || actual[0].Center.Y != first || actual[2].Center.Y != first+pitch ||
            Math.Abs(actual[4].Center.Y-(first+pitch+pitch/2)) > 1e-9)
            throw new InvalidOperationException("Nonuniform vertical hole chain did not reach drill coordinates.");
        if (!defaults.DrillPoints(legacyHole).SequenceEqual(defaults.DrillPoints(legacyHole with { Vertical = MachiningPlan.LegacyVerticalDrillChain(legacyHole) })))
            throw new InvalidOperationException("Legacy vertical pitch migration changed geometry.");
        var serialized = CustomMachining.Read(new CustomMachining(Holes:[verticalHole]).Write());
        if (!serialized.Holes![0].Vertical!.SequenceEqual(verticalHole.Vertical!))
            throw new InvalidOperationException("Vertical chain did not survive CSV JSON roundtrip.");
        Reject(() => defaults.DrillPoints(verticalHole with { Vertical = [first,0] }));
        Reject(() => defaults.DrillPoints(verticalHole with { Vertical = [first,height] }));
        var rectangular = legacyHole with { Kind = HoleKind.SquareCounterbore, PocketSize = 30, PocketHeight = 20, Depth = 5, Radius = 3, Vertical = [30,25], Horizontal = [65,40] };
        if(defaults.DrillPoints(rectangular).Length != 4)
            throw new InvalidOperationException("Rectangular counterbore rejected valid 25 mm vertical pitch.");
        Reject(() => defaults.DrillPoints(rectangular with { Horizontal = [65,25] }));
        Reject(() => defaults.DrillPoints(rectangular with { Radius = 10 }));
        var restored = CustomMachining.Read(new CustomMachining(Holes:[rectangular]).Write()).Holes![0];
        if(restored.PocketWidth != 30 || restored.EffectivePocketHeight != 20 || (rectangular with { PocketHeight = null }).EffectivePocketHeight != 30)
            throw new InvalidOperationException("Rectangular counterbore serialization or square migration failed.");
        Console.WriteLine("PASS: standard defaults, repeated values, half holes, offsets, vertical hole chains and rectangular counterbores.");

        MachiningPlan With(CustomMachining machining) => new(standard with { Machining = machining });
        static void Reject(Action action)
        {
            try { action(); } catch (InvalidDataException) { return; }
            throw new InvalidOperationException("An invalid roller list was accepted.");
        }
    }

    public static async Task RunAsync(string engine, string template, string work)
    {
        ControlClient.HeadlessExecutable = Path.GetFullPath(engine);
        Directory.CreateDirectory(work);

        static void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException(description);
        }
        static void Reject(Action action, string description)
        {
            try { action(); } catch (InvalidDataException) { return; }
            throw new InvalidOperationException(description);
        }

        var settings = new CustomMachining(
            [70, 130, null, 145, null, 75],
            [
                new(MachiningFace.Front, new(CutKind.Step, 14, 11)),
                new(MachiningFace.Top, new(CutKind.Notch, 20, 23, 10, -4, Depth: 7, FromOpposite: true)),
                new(MachiningFace.Left, new(CutKind.Bevel, 15, 10))
            ],
            [
                new(MachiningFace.Front, HoleKind.Through, 125, 22, 8, Columns: 2, Rows: 2, PitchU: 43, PitchV: 18),
                new(MachiningFace.Top, HoleKind.RoundCounterbore, 135, 65, 8, 16, 7, Rows: 2, PitchV: 50),
                new(MachiningFace.Top, HoleKind.SquareCounterbore, 260, 35, 8, 20, 6, 3, Rows: 2, PitchV: 36),
                new(MachiningFace.Front, HoleKind.Through, 0, 18, 0, Horizontal: [65, 150, 130], Diameters: [8, 10, 8])
            ],
            RollerDiameters: [90, 86, 92, 88, 90], RollerOffsets: [4, -7, 0, 0, 0]);
        var custom = ModelRules.DefaultRow("CUSTOM");
        custom[6] = custom[7] = "1";
        custom[10] = "1";
        custom[^1] = settings.Write();
        var standard = ModelRules.DefaultRow("STANDARD");
        standard[6] = standard[7] = "1";
        var legacy = standard[..^1];
        var edge = ModelRules.DefaultRow("EDGE");
        edge[6] = edge[7] = "1";
        edge[^1] = new CustomMachining(RollerChain: MachiningList.ReadChain("-10,140,0"),
            RollerDiameters: [84, 88], RollerOffsets: [5, -7]).Write();
        var clean=ModelRules.DefaultRow("CLEAN");
        clean[6]=clean[7]="0";
        clean[^1]=new CustomMachining(RollerChain: MachiningList.ReadChain("60,130*3,0"),
            Cuts:[new(MachiningFace.Left,new(CutKind.Step,20,50,Rotation:90))],
            Holes:[new(MachiningFace.Front,HoleKind.Through,120,35,8,Columns:2,PitchU:260)]).Write();
        var rows = ModelRules.Validate([custom, legacy, edge, clean]);
        var plan = new MachiningPlan(rows[0]);
        Check(plan.Length == 660 && plan.RollerCenters.SequenceEqual(new double[] { 70, 200, 320, 465, 585 }),
            "independent end and center distances");
        Check(plan.DrillPoints(settings.Holes![0]).Last().Center == new Point2(168, 40), "legacy 2D array expansion");
        Check(plan.DefaultDrillChain().SequenceEqual(new double[] { 135, 125, 132.5, 132.5 }) &&
            plan.Length - plan.DefaultDrillChain().Sum() == 135, "midpoints incorporate both end distances and nonuniform spacing");
        var individual = plan.DrillPoints(settings.Holes[^1]);
        Check(individual.Select(p => p.Center.X).SequenceEqual(new double[] { 65, 215, 345 }) &&
            individual.Select(p => p.Diameter).SequenceEqual(new double[] { 8, 10, 8 }), "per-hole horizontal spacing and diameter");
        Check(plan.DrillPoints(settings.Holes[^1] with { AutoHorizontal = true, Diameters = [8] }).Length == 4,
            "automatic chain accepts a common diameter");
        Reject(() => plan.DrillPoints(settings.Holes[^1] with { Diameters = [8, 10] }), "mismatched diameter count");
        Reject(() => plan.DrillPoints(settings.Holes[^1] with { Horizontal = [65, 8, 130] }), "mixed diameter overlap");
        Check(OutputNames.SharedBase("job.DXF", "1128") == "job" && OutputNames.SharedBase("", "1128") == "辊密封_1128_",
            "shared output base removes supported extensions and follows the dated default");
        Check(rows[1].Machining == null, "legacy data must keep the standard template plan");
        Reject(() => new MachiningPlan(rows[0] with { Machining = settings with { RollerDistances = [70, 130] } }),
            "segment count mismatch must be rejected");
        Reject(() => new MachiningPlan(rows[0] with
        {
            Machining = settings with { Holes = [settings.Holes[0] with { PitchU = 4 }] }
        }), "overlapping array spacing must be rejected");
        var half = ModelRules.DefaultRow("HALF");
        half[1] = "1.5";
        half[8] = "1";
        half[^1] = new CustomMachining([null, 140, 68], RollerDiameters: [84, 88]).Write();
        var halfPlan = new MachiningPlan(ModelRules.Validate([half])[0]);
        Check(halfPlan.RollerCenters.SequenceEqual(new double[] { 0, 140 }) && halfPlan.Length == 208, "half hole stays on end face");

        string csv = Path.Combine(work, "custom.csv");
        CsvFiles.Write(csv, [custom, legacy]);
        var reloaded = ModelRules.Validate(CsvFiles.Read(csv));
        Check(reloaded[0].Machining?.Write() == settings.Write(), "CSV round-trip");
        Console.WriteLine("PASS: spacing, half holes, array validation and CSV round-trip.");

        var progress = new Progress<ExportProgress>(p => Console.WriteLine(p.Message));
        var pages = await Exporter.PreviewAsync(rows, Path.GetFullPath(template), 0, progress, CancellationToken.None);
        Check(pages.Count == 4 && Math.Abs(pages[0].Front.Bounds.Width - pages[1].Front.Bounds.Width - 60) < .1,
            "custom length must reach CAD projections and not leak into the next row");
        var page = MachiningDxf.CreatePreview(pages[0], new() { IncludeFrame = false });
        var localLabels=page.Marks.OfType<PreviewLabel>().Select(x=>x.Text).ToArray();
        Check(localLabels.Any(x=>x.Contains("沉 20×20 深6 R3")) &&
              localLabels.Any(x=>x=="Ø10") && localLabels.Any(x=>x=="Ø86"),
              "preview must show actual hole and roller dimensions in place");
        Check(localLabels.Count(x=>x=="Ø8")==1 && localLabels.Count(x=>x=="Ø10")==1 &&
              localLabels.Count(x=>x=="Ø8 通")==2 &&
              localLabels.Count(x=>x.Contains("沉 Ø16 深7"))==1 &&
              localLabels.Count(x=>x.Contains("沉 20×20 深6 R3"))==1,
              "each identical hole size must share one local callout instead of repeating leaders");
        Check(!localLabels.Any(x=>System.Text.RegularExpressions.Regex.IsMatch(x,@"^[FTR]\d+$") ||
              x.Contains("打孔（") || x.Contains("左距") || x.Contains("辊孔端距")),
              "preview must not substitute ID leaders or coordinate tables for dimensions");
        var endPage = MachiningDxf.CreatePreview(pages[2], new() { IncludeFrame = false });
        var endLabels=endPage.Marks.OfType<PreviewLabel>().Select(x=>x.Text).ToArray();
        Check(endLabels.Contains("Ø84") && endLabels.Contains("10") && endLabels.Contains("5"),
              "negative end, centered right half-hole and offset must be dimensioned directly");
        var cleanPage=MachiningDxf.CreatePreview(pages[3], new() { IncludeFrame=false });
        var cleanLabels=cleanPage.Marks.OfType<PreviewLabel>().Select(l=>l.Text).ToArray();
        Check(new[]{"60","130","Ø90","120","260","35","Ø8","50","20"}.All(cleanLabels.Contains) &&
              cleanLabels.Count(t=>t=="130")>=3, "explicit half-hole layout must show all graphical spacing, hole and cut dimensions");
        Check(!cleanLabels.Any(t=>t=="R1" || t=="F1" || t.Contains("辊孔端距") || t.Contains("打孔（")),
            "simple machining must not duplicate dimensions with ID leaders and coordinate notes");
        string output = Path.Combine(work, "export");
        var drawing = new DrawingOptions { IncludeFrame = false, OverwriteOutput = true, OutputFileName = "machining.dxf" };
        await Exporter.RunAsync(new(rows, Path.GetFullPath(template), output, 0, 0, false, true,
            DateStamp: "1128", ExportCsv: true, Drawing: drawing), progress, CancellationToken.None);
        Check(Directory.GetFiles(output, "*.step").Length == 4 && Directory.GetFiles(output, "*.solidcraft").Length == 4,
            "both native and STEP exports");
        var exported = netDxf.DxfDocument.Load(Path.Combine(output, "machining.dxf"));
        Check(exported != null && exported.Entities.Texts.Any(x => x.Value.Contains("沉 20×20 深6 R3")), "DXF round-trip");
        Check(exported!.Entities.Dimensions.OfType<netDxf.Entities.DiametricDimension>().Any(d=>Math.Abs(d.Measurement-90)<.01) &&
            exported.Entities.Dimensions.OfType<netDxf.Entities.DiametricDimension>().Any(d=>Math.Abs(d.Measurement-8)<.01),
            "native DXF dimensions must include actual roller and drilled diameters");
        var final = CsvFiles.Read(Directory.GetFiles(output, "*.csv").Single());
        Check(ModelRules.Validate(final)[0].Machining?.Write() == settings.Write(), "generated CSV retains machining");
        Console.WriteLine("PASS: actual three-view previews, custom/standard isolation, SolidCraft, STEP, DXF and CSV exports.");
    }
}
