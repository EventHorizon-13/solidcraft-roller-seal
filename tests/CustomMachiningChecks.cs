using SolidCraftCsvTool;

internal static class CustomMachiningChecks
{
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
            RollerDiameters: [90, 86, 92, 88, 90]);
        var custom = ModelRules.DefaultRow("CUSTOM");
        custom[10] = "1";
        custom[^1] = settings.Write();
        var standard = ModelRules.DefaultRow("STANDARD");
        var legacy = standard[..^1];
        var rows = ModelRules.Validate([custom, legacy]);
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
        Check(pages.Count == 2 && Math.Abs(pages[0].Front.Bounds.Width - pages[1].Front.Bounds.Width - 60) < .1,
            "custom length must reach CAD projections and not leak into the next row");
        var page = MachiningDxf.CreatePreview(pages[0], new() { IncludeFrame = false });
        Check(page.Marks.OfType<PreviewLabel>().Any(x => x.Text.Contains("四角 R3")) &&
            page.Marks.OfType<PreviewLabel>().Any(x => x.Text.Contains("左距 215  下距 18  Ø10")) &&
            page.Marks.OfType<PreviewLabel>().Any(x => x.Text.Contains("左距 200  Ø86")),
            "preview contains hole and array annotations");
        var paths = page.Marks.OfType<PreviewPath>().Where(p => p.Layer == "DIM" && p.Points.Count == 2).ToArray();
        var arcs = page.Marks.OfType<PreviewArc>().Where(a => a.Layer == "VISIBLE").ToArray();
        foreach (string id in new[] { "F6", "T1" })
        {
            var label = page.Marks.OfType<PreviewLabel>().Single(p => p.Text == id);
            var leader = paths.Single(p => Math.Abs(p.Points[1].X - label.Position.X) < 1e-6 &&
                Math.Abs(p.Points[1].Y - label.Position.Y + label.Height * .7) < 1e-6);
            var tip = leader.Points[0];
            var match = arcs.Where(a => Math.Abs(a.Center.X - tip.X) < .06 &&
                tip.Y >= a.Center.Y && tip.Y - a.Center.Y < label.Height + .06).ToArray();
            Check(match.Length > 0, $"{id} leader at {tip} must point to the actual projected hole. Visible arcs: " +
                string.Join(", ", arcs.Select(a => $"{a.Center} r={a.Radius:g3}")));
        }
        string output = Path.Combine(work, "export");
        var drawing = new DrawingOptions { IncludeFrame = false, OverwriteOutput = true, OutputFileName = "machining.dxf" };
        await Exporter.RunAsync(new(rows, Path.GetFullPath(template), output, 0, 0, false, true,
            DateStamp: "1128", ExportCsv: true, Drawing: drawing), progress, CancellationToken.None);
        Check(Directory.GetFiles(output, "*.step").Length == 2 && Directory.GetFiles(output, "*.solidcraft").Length == 2,
            "both native and STEP exports");
        var exported = netDxf.DxfDocument.Load(Path.Combine(output, "machining.dxf"));
        Check(exported != null && exported.Entities.Texts.Any(x => x.Value.Contains("四角 R3")), "DXF round-trip");
        var final = CsvFiles.Read(Directory.GetFiles(output, "*.csv").Single());
        Check(ModelRules.Validate(final)[0].Machining?.Write() == settings.Write(), "generated CSV retains machining");
        Console.WriteLine("PASS: actual three-view previews, custom/standard isolation, SolidCraft, STEP, DXF and CSV exports.");
    }
}
