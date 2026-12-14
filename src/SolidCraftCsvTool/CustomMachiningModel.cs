using System.Globalization;

namespace SolidCraftCsvTool;

internal static class CustomMachiningModel
{
    const string Body = "下半件";

    public static async Task SetRollerDistancesAsync(ControlClient client, MachiningPlan plan, Dictionary<string, string> changes)
    {
        await client.ExecuteAsync("timeline.suppress", new { feature = "下半件整孔阵列", suppressed = true });
        await client.ExecuteAsync("timeline.suppress", new { feature = "下半件整孔种子", suppressed = true });
        changes["基体长度"] = Format(plan.Length);
        if (plan.DefinesRollerLayout)
        {
            changes["孔数"] = Format(plan.CountForTemplate);
            changes["左半孔开关"] = plan.LeftHalf ? "1" : "0";
            changes["右半孔开关"] = plan.RightHalf ? "1" : "0";
        }
    }

    public static async Task ApplyAsync(ControlClient client, MachiningPlan plan, CancellationToken token)
    {
        if (plan.HasCustomRollers)
        {
            for (int i = 0; i < plan.RollerCenters.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                await client.ExecuteAsync("solid.cylinder", new
                {
                    @base = new object[] { Format(plan.RollerCenters[i]), "-密封宽度/2-1", Format(plan.RollerOffsets[i]) },
                    axis = new[] { 0, 1, 0 },
                    radius = Format(plan.RollerDiameters[i] / 2),
                    height = "密封宽度+2",
                    operation = "cut",
                    targets = new[] { Body },
                    name = $"非标辊孔 {i + 1}"
                });
                if (plan.Step is { } step)
                {
                    token.ThrowIfCancellationRequested();
                    await client.ExecuteAsync("solid.cylinder", new
                    {
                        @base = new object[] { Format(plan.RollerCenters[i]), step.FromBack ? "密封宽度/2+1" : "-密封宽度/2-1", Format(plan.RollerOffsets[i]) },
                        axis = new[] { 0, step.FromBack ? -1 : 1, 0 },
                        radius = Format(step.Diameter / 2),
                        height = Format(step.Depth + 1),
                        operation = "cut",
                        targets = new[] { Body },
                        name = $"变径辊孔 {i + 1}"
                    });
                }
            }
            _ = await MaterialVolumeAsync(client);
        }

        int cutNumber = 0;
        foreach (var (cut, points) in plan.Cuts)
        {
            bool opposite = cut.Profile.Depth.HasValue && cut.Profile.FromOpposite;
            await CutAsync(client, Plane(plan, cut.Face, opposite), cut.Profile.Depth, $"异形切 {++cutNumber}",
                () => client.ExecuteAsync("sketch.line", new { points = points.Select(p => Pair(p.X, p.Y)), closed = true, infer = false }), token, opposite);
        }

        int group = 0;
        foreach (var hole in plan.Holes)
        {
            string name = $"孔组 {++group}";
            var plane = Plane(plan, hole.Face);
            var drilling = plan.DrillPoints(hole);
            async Task DrawProfiles(bool pocket)
            {
                foreach (var drill in drilling)
                {
                    token.ThrowIfCancellationRequested();
                    Point2 p = drill.Center;
                    if (pocket && hole.Kind == HoleKind.SquareCounterbore)
                    {
                        double rx = hole.PocketWidth / 2, ry = hole.EffectivePocketHeight / 2;
                        var p0 = new[] { p.X - rx, p.Y - ry };
                        var p1 = new[] { p.X + rx, p.Y + ry };
                        if (hole.Radius > 0)
                            await client.ExecuteAsync("sketch.rectangle.rounded", new { p0, p1, radius = hole.Radius });
                        else
                            await client.ExecuteAsync("sketch.rectangle.two_point", new { p0, p1 });
                    }
                    else
                    {
                        await client.ExecuteAsync("sketch.circle.center", new
                        {
                            center = Pair(p.X, p.Y),
                            diameter = pocket ? hole.PocketSize : drill.Diameter
                        });
                    }
                }
            }
            // Cut the wider pocket first so each sketch contains only disjoint, non-nested profiles.
            if (hole.Kind != HoleKind.Through)
                await CutAsync(client, plane, hole.Depth, name + " 沉孔", () => DrawProfiles(true), token);
            await CutAsync(client, plane, null, name + " 通孔", () => DrawProfiles(false), token);
        }
    }

    sealed record SketchPlane(double[] origin, int[] x_dir, int[] y_dir);

    static SketchPlane Plane(MachiningPlan plan, MachiningFace face, bool opposite = false) => face switch
    {
        MachiningFace.Front => new([0, plan.Width / 2 * (opposite ? 1 : -1), -plan.Height], [1, 0, 0], [0, 0, 1]),
        MachiningFace.Top => new([0, -plan.Width / 2, opposite ? -plan.Height : 0], [1, 0, 0], [0, 1, 0]),
        MachiningFace.Left => new([opposite ? plan.Length : 0, plan.Width / 2, -plan.Height], [0, -1, 0], [0, 0, 1]),
        _ => throw new InvalidDataException("加工视图无效。")
    };

    static async Task CutAsync(ControlClient client, SketchPlane plane, double? depth, string name,
        Func<Task> draw, CancellationToken token, bool opposite = false)
    {
        token.ThrowIfCancellationRequested();
        double before = await MaterialVolumeAsync(client);
        string sketch = name + " 草图";
        await client.ExecuteAsync("sketch.create", new { plane, name = sketch, project_edges = false });
        await draw();
        await client.ExecuteAsync("sketch.finish", new { });
        var parameters = new Dictionary<string, object>
        {
            ["sketch"] = sketch,
            ["profiles"] = "all",
            ["direction"] = opposite ? "positive" : "negative",
            ["operation"] = "cut",
            ["targets"] = new[] { Body },
            ["name"] = name
        };
        if (depth.HasValue) parameters["distance"] = depth.Value;
        else parameters["through_all"] = true;
        await client.ExecuteAsync("solid.extrude", parameters);
        double after = await MaterialVolumeAsync(client);
        if (before - after <= 1e-7)
            throw new InvalidDataException($"{name} 未切到实体，请核对位置、切口及已存在的加工特征。");
    }

    static async Task<double> MaterialVolumeAsync(ControlClient client)
    {
        var info = await client.InspectAsync();
        var bodies = info.GetProperty("bodies");
        if (bodies.GetArrayLength() != 1)
            throw new InvalidDataException("非标加工后基体应保留为一个实体，请检查切口或孔的位置和尺寸。");
        var body = bodies[0];
        if ((body.TryGetProperty("volume_mm3", out var volume) || body.TryGetProperty("volume", out volume))
            && volume.TryGetDouble(out double result) && double.IsFinite(result)) return result;
        throw new InvalidDataException("SolidCraft 未返回实体体积，无法检查切除结果。");
    }

    static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    static string[] Pair(double u, double v) => [Format(u), Format(v)];
}
