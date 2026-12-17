using System.Globalization;
using System.Text.Json;

namespace SolidCraftCsvTool;

public sealed record ExportOptions(List<PreparedRow> Rows, string Template, string Output, int Port, double Gap, bool Combined, bool Overwrite, string? DateStamp=null, string? CombinedFileName=null, bool ExportCsv=false, IReadOnlyList<string[]>? CsvRows=null, bool ExportStep=true, DrawingOptions? Drawing=null, bool ExportPdf=false, bool ExportDxf=true, bool ExportNative=true, string? CsvFileName=null, bool ReuseTaskCsv=false);
public sealed record ExportProgress(string Message, int Completed = 0, bool Log = true, int? PdfDone = null, int? PdfTotal = null);

public static class Exporter
{
    public static Task RunAsync(ExportOptions options, IProgress<ExportProgress> progress, CancellationToken cancellation)
        => RunCoreAsync(options, progress, cancellation);

    internal static async Task<IReadOnlyList<StepDrawingPage>> PreviewAsync(List<PreparedRow> rows, string template,
        int port, IProgress<ExportProgress> progress, CancellationToken cancellation)
    {
        var pages = new List<StepDrawingPage>();
        await RunCoreAsync(new(rows, template, "", port, 0, false, false, ExportStep: false),
            progress, cancellation, pages);
        return pages;
    }

    static async Task RunCoreAsync(ExportOptions options, IProgress<ExportProgress> progress,
        CancellationToken cancellation, List<StepDrawingPage>? preview = null)
    {
        string stamp=options.DateStamp??OutputNames.Stamp;
        string combinedName=OutputNames.FileName(options.CombinedFileName,".step",stamp);
        string csvName=string.IsNullOrWhiteSpace(options.CsvFileName)?OutputNames.DefaultBase(stamp)+".csv":OutputNames.FileName(options.CsvFileName,".csv",stamp);
        if(options.Combined&&!options.ExportStep)throw new InvalidDataException("生成组合 STEP 时必须启用单件 STEP 导出。");
        if(options.Drawing!=null)StepDrawingExporter.ValidateOutputTargets(options.Output,options.Drawing,options.ExportPdf,options.ExportDxf);
        else if(options.ExportPdf)throw new InvalidDataException("导出 PDF 时必须提供加工图设置。");
        if(options.Combined&&options.Rows.Any(row=>(OutputNames.Part(row.Name,stamp)+".step").Equals(combinedName,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("组合 STEP 名不能与单件 STEP 名相同。");
        string work = preview != null
            ? Path.Combine(Path.GetTempPath(), "roller-seal-preview-" + Guid.NewGuid().ToString("N"))
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SolidCraft", "csv-tool", "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        bool success = false;
        try
        {
            string[] targets = (options.ExportNative ? options.Rows.Select(row => Path.Combine(options.Output, OutputNames.Part(row.Name,stamp) + ".solidcraft")) : Array.Empty<string>())
                .Concat(options.ExportStep ? options.Rows.Select(row => Path.Combine(options.Output, OutputNames.Part(row.Name,stamp) + ".step")) : Array.Empty<string>())
                .Concat(options.Combined ? [Path.Combine(options.Output, combinedName)] : Array.Empty<string>())
                .Concat(options.ExportCsv && !options.ReuseTaskCsv ? [Path.Combine(options.Output,csvName)] : Array.Empty<string>())
                .Concat(options.Drawing!=null && options.ExportDxf ? [Path.Combine(options.Output,options.Drawing.ResolvedFileName)] : Array.Empty<string>())
                .Concat(options.Drawing!=null&&options.ExportPdf ? [Path.Combine(options.Output,Path.ChangeExtension(options.Drawing.ResolvedFileName,".pdf"))] : Array.Empty<string>()).ToArray();
            if (preview == null && !options.Overwrite && targets.Any(File.Exists)) throw new IOException("已有同名输出，请更换输出目录，或勾选“覆盖文件”。");
            if (preview == null) Directory.CreateDirectory(options.Output);
            string template = Path.Combine(work, "template.solidcraft");
            File.Copy(options.Template, template);
            cancellation.ThrowIfCancellationRequested();
            using var client = await ControlClient.ConnectAsync(options.Port);
            var running = await client.RequestAsync("control.running", new { });
            if (!running.TryGetProperty("running", out var jobs) || jobs.ValueKind != JsonValueKind.Array || jobs.GetArrayLength() > 0)
                throw new IOException("SolidCraft 当前正在执行其他命令，请完成后再导出。");
            await client.ExecuteAsync("doc.open", new { path = template });
            var parameterResult = await client.ExecuteAsync("parameters.list", new { filter = "user" });
            if (!parameterResult.TryGetProperty("parameters", out var parameterList) || parameterList.ValueKind != JsonValueKind.Array)
                throw new IOException("无法读取模板参数。");
            var names = parameterList.EnumerateArray().Select(p => p.GetProperty("name").GetString()).ToHashSet();
            var missing = ModelRules.RequiredParameterNames.Append("半孔校验").Where(p => !names.Contains(p)).ToArray();
            if (missing.Length > 0) throw new IOException("请使用 V13 模板，缺少参数：" + string.Join("、", missing));
            // Capture expressions once from the user's selected template. Restore
            // them for every row before applying optional explicit dimensions.
            var defaults=new Dictionary<string,string>();
            foreach(var parameter in parameterList.EnumerateArray())
            {
                string name=parameter.GetProperty("name").GetString()!;
                if(!ModelRules.OptionalParameterNames.Contains(name))continue;
                if(parameter.TryGetProperty("expression",out var expression))
                    defaults[name]=expression.ValueKind==JsonValueKind.String?expression.GetString()!:expression.GetRawText();
                else if(parameter.TryGetProperty("value",out var value)&&TryNumber(value,out double numeric))
                    defaults[name]=numeric.ToString("R",CultureInfo.InvariantCulture);
                else throw new IOException("无法读取模板默认尺寸："+name);
            }
            foreach(var row in options.Rows)_=ModelRules.ChangesWithDefaults(row,defaults);
            progress.Report(new("已连接 SolidCraft，模板副本与默认子母槽尺寸已读取。"));
            List<(PreparedRow Row, string Path, Bounds Box)> pieces = [];
            List<StepDrawingPage> drawingPages = [];
            int completed = 0;
            List<string[]> snapshotRows=[];
            bool previousWasCustom = false;
            foreach (var row in options.Rows)
            {
                cancellation.ThrowIfCancellationRequested();
                progress.Report(new($"正在生成 {completed + 1}/{options.Rows.Count}：{row.Name}", completed));
                if (previousWasCustom) await client.ExecuteAsync("doc.open", new { path = template });
                var changes = ModelRules.ChangesWithDefaults(row, defaults);
                MachiningPlan? machining = row.Machining is { IsEmpty: false } ? new(row) : null;
                if (machining is { HasCustomRollers: true })
                    await CustomMachiningModel.SetRollerDistancesAsync(client, machining, changes);
                await client.ExecuteAsync("parameters.change", new { changes });
                if (machining != null) await CustomMachiningModel.ApplyAsync(client, machining, cancellation);
                previousWasCustom = machining != null;
                var check = await client.ExecuteAsync("parameters.list", new { filter = "user" });
                var checks = check.GetProperty("parameters").EnumerateArray().Where(p => p.GetProperty("name").GetString() == "半孔校验").ToArray();
                if (checks.Length != 1 || !checks[0].TryGetProperty("value", out var value) || !TryNumber(value, out double half) || Math.Abs(half) > 1e-9)
                    throw new IOException($"型号 {row.Name} 的半孔校验未通过。");
                // Both ordinary and custom rows have reliable, evaluated joint dimensions.
                var sizes = new Dictionary<string, double>();
                foreach (var parameter in check.GetProperty("parameters").EnumerateArray())
                    if (parameter.TryGetProperty("value", out var raw) && TryNumber(raw, out double size))
                        sizes[parameter.GetProperty("name").GetString()!] = size;
                (double, double)? Joint(string flag, string width, string depth) =>
                    sizes.GetValueOrDefault(flag) == 1 && sizes.GetValueOrDefault(width) > 0 && sizes.GetValueOrDefault(depth) > 0
                        ? (sizes[width], sizes[depth]) : null;
                var joints = new DrawingJointSettings(Joint("母槽开关", "母槽宽", "母槽深"), Joint("子头开关", "子头宽", "子头突出"));
                if (machining != null)
                {
                    machining.Socket = joints.Socket;
                    machining.Tongue = joints.Tongue;
                }
                var info = await client.InspectAsync();
                if (!info.TryGetProperty("bodies", out var bodies) || bodies.ValueKind != JsonValueKind.Array || bodies.GetArrayLength() == 0)
                    throw new IOException($"型号 {row.Name} 没有有效实体。");
                if (info.TryGetProperty("timeline", out var timeline))
                    foreach (var feature in timeline.EnumerateArray())
                        if (feature.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null && !string.IsNullOrWhiteSpace(error.ToString()))
                            throw new IOException($"型号 {row.Name} 重算失败：{error}");
                if (preview != null)
                {
                    preview.Add(await StepDrawingExporter.CaptureCurrentAsync(client, work, completed, row.Name,
                        progress, cancellation, row.Machining, machining, joints));
                    completed++;
                    continue;
                }
                if(options.ExportCsv)
                {
                    string[] snapshot=options.CsvRows!=null?ModelRules.ExpandRow(options.CsvRows[completed]).ToArray():
                        new[]{row.Name}.Concat(ModelRules.ParameterNames.Select(p=>row.Parameters.GetValueOrDefault(p,""))).Append(row.Machining?.Write() ?? "").ToArray();
                    var actual=check.GetProperty("parameters").EnumerateArray().ToDictionary(p=>p.GetProperty("name").GetString()!);
                    for(int column=ModelRules.RequiredColumnCount;column<=ModelRules.ParameterNames.Length;column++)
                    {
                        string name=ModelRules.ParameterNames[column-1];
                        if(actual.TryGetValue(name,out var parameter)&&parameter.TryGetProperty("value",out var actualValue)&&TryNumber(actualValue,out double numeric))
                            snapshot[column]=numeric.ToString("0.########",CultureInfo.InvariantCulture);
                    }
                    snapshotRows.Add(snapshot);
                }
                Bounds? bounds = options.Combined ? ModelRules.ReadBounds(info) : null;
                cancellation.ThrowIfCancellationRequested();
                string native = Path.Combine(work, OutputNames.Part(row.Name,stamp) + ".solidcraft"), step = Path.Combine(work, OutputNames.Part(row.Name,stamp) + ".step");
                if(options.ExportNative)await client.ExecuteAsync("file.save_as", new { path = native, format = "container", cache = true, preview = true });
                if(options.Drawing!=null)drawingPages.Add(await StepDrawingExporter.CaptureCurrentAsync(client,work,completed,row.Name,progress,cancellation,row.Machining,machining,joints));
                if(options.ExportStep)await client.ExecuteAsync("file.export", new { path = step, format = "step" });
                if(options.ExportNative)PublishFile(native, Path.Combine(options.Output, Path.GetFileName(native)), options.Overwrite);
                if(options.ExportStep)PublishFile(step, Path.Combine(options.Output, Path.GetFileName(step)), options.Overwrite);
                completed++;
                progress.Report(new(options.ExportStep ? $"已导出 {row.Name}：STEP" : $"已完成 {row.Name} 的加工图数据", completed));
                if (bounds != null) pieces.Add((row, step, bounds));
            }
            if (options.Combined)
            {
                cancellation.ThrowIfCancellationRequested();
                await client.ExecuteAsync("file.new", new { name = "辊密封组合" });
                double cursor = 0;
                foreach (var piece in pieces)
                {
                    cancellation.ThrowIfCancellationRequested();
                    double offset = ModelRules.TranslationX(piece.Box, cursor);
                    var inserted = await client.ExecuteAsync("file.insert_step", new { path = piece.Path, name = piece.Row.Name, up = "z" });
                    var occurrence = ModelRules.ReadOccurrenceReference(inserted);
                    await client.ExecuteAsync("occurrence.ground",new{occurrence,grounded=false});
                    await client.ExecuteAsync("occurrence.move", new { occurrence, space = "world", translate = new double[] { offset, 0, 0 } });
                    cursor += piece.Box.Max[0] - piece.Box.Min[0] + options.Gap;
                    progress.Report(new($"已将 {piece.Row.Name} 沿 X 方向移至组合位置，目标间距 {options.Gap:0.###} mm。", completed));
                }
                var assemblyInfo = await client.InspectAsync();
                var assemblyBounds = ModelRules.ReadBounds(assemblyInfo);
                int expected = pieces.Sum(p => p.Box.Bodies);
                if (assemblyBounds.Bodies != expected) throw new IOException("组合中的实体数量与单件不一致，已停止组合导出。");
                progress.Report(new("正在检查组合实体相交…", completed));
                cancellation.ThrowIfCancellationRequested();
                var interference = await client.ExecuteAsync("inspect.interference", new { budget_s = 240 });
                ModelRules.RequireClearInterference(interference, expected);
                cancellation.ThrowIfCancellationRequested();
                string combined = Path.Combine(work, combinedName);
                await client.ExecuteAsync("file.export", new { path = combined, format = "step" });
                PublishFile(combined, Path.Combine(options.Output, Path.GetFileName(combined)), options.Overwrite);
                progress.Report(new("组合 STEP 已导出，实体数量一致且相交检查通过。", completed));
            }
            if(options.Drawing!=null)
                await StepDrawingExporter.WritePagesAsync(drawingPages,options.Output,work,progress,cancellation,options.Drawing,options.ExportPdf,options.ExportDxf);
            if(options.ExportCsv)
            {
                var csvRows=snapshotRows;
                string stagedCsv=Path.Combine(work,csvName);CsvFiles.Write(stagedCsv,csvRows);
                string csvTarget=PublishTaskCsv(stagedCsv,Path.Combine(options.Output,csvName),options.Overwrite,options.ReuseTaskCsv);
                progress.Report(new("当前任务 CSV 已保存："+Path.GetFileName(csvTarget),completed));
            }
            success = true;
        }
        catch (Exception ex) when (preview == null && ex is not OperationCanceledException)
        {
            throw new IOException(ex.Message + "\n本次临时文件保留在：" + work, ex);
        }
        finally
        {
            if (success || preview != null) { try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            else progress.Report(new("临时文件已保留：" + work));
        }
    }

    static bool TryNumber(JsonElement value, out double number)
    {
        if (value.ValueKind == JsonValueKind.Number) return value.TryGetDouble(out number) && double.IsFinite(number);
        return double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
    }

    internal static string PublishTaskCsv(string source, string destination, bool overwrite, bool reuse)
    {
        if (!reuse || overwrite)
        {
            PublishFile(source,destination,overwrite);
            return destination;
        }
        // Repeated DXF/PDF exports share identical task data; changed data never overwrites an existing CSV.
        byte[] contents=File.ReadAllBytes(source);
        string candidate=destination;
        for(int suffix=2;;suffix++)
        {
            if(File.Exists(candidate))
            {
                if(File.ReadAllBytes(candidate).SequenceEqual(contents))return candidate;
            }
            else
            {
                try { PublishFile(source,candidate,false); return candidate; }
                catch(IOException) when(File.Exists(candidate))
                {
                    if(File.ReadAllBytes(candidate).SequenceEqual(contents))return candidate;
                }
            }
            candidate=Path.Combine(Path.GetDirectoryName(destination)!,Path.GetFileNameWithoutExtension(destination)+"_"+suffix+".csv");
        }
    }

    static void PublishFile(string source, string destination, bool overwrite)
    {
        if (!File.Exists(source) || new FileInfo(source).Length == 0) throw new IOException("SolidCraft 没有写出有效文件：" + source);
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, "." + Path.GetFileName(destination) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try { File.Copy(source, temporary); File.Move(temporary, destination, overwrite); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
