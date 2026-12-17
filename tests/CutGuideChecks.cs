using SolidCraftCsvTool;

internal static class CutGuideChecks
{
    public static void Run(MachiningPlan plan)
    {
        static void Check(bool passed, string reason)
        {
            if (!passed) throw new InvalidOperationException("切口预览：" + reason);
        }

        foreach (var face in Enum.GetValues<MachiningFace>())
        foreach (var kind in Enum.GetValues<CutKind>())
        foreach (var rotation in new[] { 0, 90, 180, 270 })
        foreach (var mirror in new[] { false, true })
        {
            var size = plan.Size(face);
            if (kind is CutKind.Notch or CutKind.SlopedStep)
            {
                var (w, h) = rotation is 90 or 270 ? (size.V, size.U) : (size.U, size.V);
                string Number(double x) => x.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var tooLarge = kind == CutKind.Notch
                    ? CutGuide.Create(size, kind, rotation, mirror, "30", "18", Number(h - 30), "0", "")
                    : CutGuide.Create(size, kind, rotation, mirror, "30", Number(w - 30), "18", "", "");
                string condition = kind == CutKind.Notch ? $"a+c = {Number(h)}" : $"a+b = {Number(w)}";
                Check(tooLarge.IsExample && !tooLarge.CanFill && tooLarge.Error?.Contains(condition) == true,
                    $"超限提示错误：{face} {kind} {rotation}°");
                _ = MachiningPlan.CutPolygon(size.U, size.V, tooLarge.Profile);
                Check(MachiningPlan.CutDimensions(size.U, size.V, tooLarge.Profile).Length == CutGuide.Required(kind).Length,
                    "超限时示意尺寸丢失");
            }
            var guide = CutGuide.Create(size, kind, rotation, mirror, "", "", "", "", "");
            Check(guide.CanFill && guide.IsExample, "空白参数没有建议值");
            var profile = guide.Profile;
            _ = MachiningPlan.CutPolygon(size.U, size.V, profile);
            var labels = MachiningPlan.CutDimensions(size.U, size.V, profile);
            Check(string.Concat(labels.Select(x => x.Label)) == guide.Missing, "建议值与真实切口尺寸不一致");
            Check(labels.Select(x => guide.DimensionSide(x.Label[0])).Distinct().Count() == labels.Length, "尺寸线重叠");
            foreach (var (name, a, b) in labels)
            {
                bool horizontal = Math.Abs(a.Y - b.Y) < 1e-8;
                Check(horizontal == (guide.DimensionSide(name[0]) % 2 == 1), "旋转后尺寸线方向错误");
                if (name != "d") continue;
                string positive = horizontal ? (b.X < a.X ? "左" : "右") : (b.Y < a.Y ? "下" : "上");
                Check(guide.Description.Contains($"正向{positive}"), "凹槽偏移方向与模型不符");
            }
        }

        CutGuide Guide(CutKind kind, string a = "30", string b = "18", string c = "", string d = "", string depth = "") =>
            CutGuide.Create((200, 90, 575), kind, 0, false, a, b, c, d, depth);
        var groove = Guide(CutKind.Notch);
        Check(groove is { CanFill: true, Missing: "cd", Profile: { A: 30, B: 18, C: 18, D: 9 } }, "凹槽 c/d 补全");
        Check(Guide(CutKind.SlopedStep) is { CanFill: true, Missing: "c", Profile: { A: 30, B: 18, C: 18 } }, "斜切台阶 c 补全");
        Check(Guide(CutKind.Notch, d: "-7").Profile.D == -7, "不得覆盖负值");
        Check(Guide(CutKind.Notch, d: "-182").Error?.Contains("-182 < d ≤ 18") == true, "d 超限具体范围");
        Check(Guide(CutKind.SlopedStep, c: "100").Error?.Contains("c = 100，须小于 90") == true, "c 超限具体范围");
        Check(Guide(CutKind.Notch, c: "12", d: "0") is { IsExample: false, Profile.D: 0 }, "d=0 必须保留");
        Check(Guide(CutKind.Notch, c: "12", d: "18").Error == null, "d=b 矩形槽有效");
        Check(Guide(CutKind.Notch, b: "", d: "-190") is { CanFill: true, Profile.B: > 0 and < 10 }, "缺 b 时必须考虑 d 的限制");
        Check(Guide(CutKind.SlopedStep, a: "199.99", b: "") is { CanFill: true, Profile.B: > 0 and < .01 }, "小余量不能舍入到上限");
        Check(Guide(CutKind.Bevel, a: "200").Error == null, "单边到顶斜切角合法");
        Check(!Guide(CutKind.Step, c: "x", d: "x").IsExample, "无关字段不参与校验");
        foreach (var invalid in new[] { Guide(CutKind.SlopedStep, a: "182"), Guide(CutKind.Notch, a: "90"),
            Guide(CutKind.Notch, d: "-182"), Guide(CutKind.Notch, b: "0"), Guide(CutKind.Notch, b: "NaN"),
            Guide(CutKind.Notch, depth: "575"), Guide(CutKind.Bevel, a: "200", b: "90") })
        {
            Check(!invalid.CanFill && invalid.Error != null, "无效尺寸不能自动填入");
            _ = MachiningPlan.CutPolygon(200, 90, invalid.Profile);
        }
        Console.WriteLine("PASS: cut guides, all faces, rotations, mirrors, blank-only suggestions and invalid input.");
    }
}
