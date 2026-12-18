using netDxf;
using netDxf.Blocks;
using netDxf.Entities;
using SolidCraftCsvTool;

internal static class TemplateChecks
{
    public static int Run(string directory,StepDrawingPage page)
    {
        int checks=0;void Check(bool condition,string message){if(!condition)throw new Exception(message);checks++;}
        var source=new DxfDocument(netDxf.Header.DxfVersion.AutoCad2010);
        var style=DrawingResources.DefaultStyle();style.TextHeight=.8;source.DimensionStyles.Add(style);
        var border=new Block("SYNTHETIC_FRAME",[new Polyline2D(new[]{new Vector2(0,0),new Vector2(1000,0),new Vector2(1000,700),new Vector2(0,700)},true)]);
        var title=new Block("SYNTHETIC_TITLE",[new Polyline2D(new[]{new Vector2(0,0),new Vector2(260,0),new Vector2(260,90),new Vector2(0,90)},true)]);
        title.AttributeDefinitions.Add(new AttributeDefinition("TITLE"){Value="old title",Position=new(10,25,0),Height=5});
        title.AttributeDefinitions.Add(new AttributeDefinition("MATERIAL"){Value="原材料",Position=new(10,40,0),Height=5});
        title.AttributeDefinitions.Add(new AttributeDefinition("DESIGNER"){Value="原设计",Position=new(10,55,0),Height=5});
        title.AttributeDefinitions.Add(new AttributeDefinition("DATE"){Value="原日期",Position=new(10,70,0),Height=5});
        var nested=new Block("NESTED_TITLE_DATA");
        nested.AttributeDefinitions.Add(new AttributeDefinition("项目"){Value="原项目",Position=new(0,0,0),Height=5});
        nested.AttributeDefinitions.Add(new AttributeDefinition("TITLE"){Value="old nested title",Position=new(0,10,0),Height=5});
        title.Entities.Add(new Insert(nested,new Vector3(80,55,0)));
        source.Entities.Add(new Insert(border,new Vector3(1000,500,0)));
        var titleReference = new Insert(title,new Vector3(1700,520,0));
        source.Entities.Add(titleReference);
        source.Entities.Add(new Text("DO_NOT_IMPORT_PART",new Vector3(1300,1000,0),10));
        string template=Path.Combine(directory,"synthetic-template.dxf");source.Save(template);Dxf2010Compatibility.NormalizeRasterOwner(template);
        var options=new DrawingOptions{TemplatePath=template,DimensionStyleName="_5",HiddenLineScale=2};
        DrawingResources resource=DrawingResources.Load(options);
        Check(resource.Frame?.Components.Count==2,"Import only the frame and its title block");
        Check(Math.Abs(resource.TextHeight-16)<1e-8,"Custom style effective text size must include overall scale");
        var fields=DrawingResources.TitleFields(options);
        Check(fields.Count==5&&fields.Any(f=>f.Key=="项目"&&f.Value=="原项目"),"Settings must discover all title attributes, including nested blocks");
        string output=Path.Combine(directory,"template-sample.dxf");
        MachiningDxf.WriteCombined(output,[page,page with{Name="template-page-2"}],options);
        var saved=DxfDocument.Load(output)??throw new Exception("Cannot reopen template output");
        Check(saved.Entities.Inserts.Count()==4,"Each drawing needs its own frame and title block");
        Check(saved.Entities.Texts.All(t=>t.Value!="DO_NOT_IMPORT_PART"),"A template's existing part drawings must not be copied");
        Check(saved.Entities.Inserts.SelectMany(i=>i.Attributes).Any(a=>Convert.ToString(a.Value)=="辊密封2"),"Title attribute must identify the actual part");
        Check(Math.Abs(saved.DimensionStyles["_5"].TextHeight-.8)<1e-8 && Math.Abs(saved.DimensionStyles["_5"].DimScaleOverall-20)<1e-8,"Imported dimension style must retain its values");
        Check(saved.Entities.Polylines2D.Where(p=>p.Layer.Name=="HIDDEN").All(p=>Math.Abs(p.LinetypeScale-2)<1e-8&&p.LinetypeGeneration),"Hidden line scale and continuity must survive saving");
        var frameInserts=saved.Entities.Inserts.Where(i=>i.Block.Name=="SYNTHETIC_FRAME").ToArray();
        Check(saved.Entities.Inserts.SelectMany(i=>i.Attributes).All(a=>frameInserts.Any(f=>a.Position.X>=f.Position.X&&a.Position.X<=f.Position.X+1000*f.Scale.X&&a.Position.Y>=f.Position.Y&&a.Position.Y<=f.Position.Y+700*f.Scale.Y)),"Title attributes must move and scale with their sheet frame");
        var footers = saved.Entities.Texts.Where(t=>t.Layer.Name=="FOOTER").OrderByDescending(t=>t.Position.Y).ToArray();
        Check(footers.Length==2 && footers.Select((text,i)=> (text,i)).All(pair =>
        {
            var frame = frameInserts.OrderByDescending(f=>f.Position.Y).ElementAt(pair.i);
            double scale = frame.Scale.X;
            return pair.text.Value==$"template-sample  第{pair.i+1}页 共2页" &&
                pair.text.Alignment==TextAlignment.BaselineLeft && pair.text.Style.Name=="SC_TITLE" &&
                Math.Abs((pair.text.Position.X-frame.Position.X)/scale - 3*1000.0/285)<.01 &&
                Math.Abs((pair.text.Position.Y-frame.Position.Y)/scale - 14*1000.0/285)<.01;
        }), "Each A4 footer must stay above the copyright strip and track its own frame");
        var pdfOptions = options with { OutputFileName = "辊密封.修订2.DXF" };
        string staged = Path.Combine(directory, "pdf-page-0002.dxf");
        MachiningDxf.WritePdfPage(staged, page, pdfOptions, pdfOptions.ResolvedFileName, 2, 3);
        var pdfSheet = DxfDocument.Load(staged);
        var pdfText = pdfSheet.Entities.Texts.Single(t=>t.Layer.Name=="FOOTER");
        var preview = MachiningDxf.CreatePreview(page, pdfOptions, 2, 3).Marks.OfType<PreviewFooter>().Single();
        Check(pdfText.Value=="辊密封.修订2  第2页 共3页" && preview.Text==pdfText.Value &&
            Math.Abs(pdfText.Position.X-preview.Position.X)<.01 && Math.Abs(pdfText.Position.Y-preview.Position.Y)<.01 &&
            Math.Abs(pdfText.Height-preview.Height)<.01, "Preview and temporary PDF sheets need the same real filename, page and position");
        Check(pdfSheet.Entities.Inserts.SelectMany(i=>i.Attributes).Any(a=>Convert.ToString(a.Value)=="辊密封2"),
            "Standalone PDF pages must not reset the automatic part sequence to 1");
        var single = MachiningDxf.CreatePreview(page,pdfOptions).Marks.OfType<PreviewFooter>().Single();
        Check(single.Text=="辊密封.修订2", "Single sheets must not add a redundant 1/1");
        string longName = new string('图', 100);
        MachiningDxf.WritePdfPage(staged, page, options, longName+".dxf", 3, 3);
        var longText = DxfDocument.Load(staged).Entities.Texts.Single(t=>t.Layer.Name=="FOOTER");
        Check(longText.Value==longName+"  第3页 共3页" && longText.WidthFactor<1 &&
            longText.Position.X + longText.Value.Length*longText.Height*1.39*longText.WidthFactor < 700*frameInserts[0].Scale.X,
            "A long filename must fit to the left of the title block without truncation");
        // Screenshot-style frame: a non-printing paper outline surrounds the
        // plotted border; the left copyright area is 36 model units high.
        var guide = new Polyline2D(new Vector2[] {new(-22, -22),new(1022, -22),new(1022, 722),new(-22, 722)},true)
            { Layer = new netDxf.Tables.Layer("PAPER_GUIDE") { Plot = false } };
        border.Entities.Add(guide);
        var copyright = new Block("COPYRIGHT_NOTE");
        copyright.Entities.Add(new Line(new Vector3(0,36,0),new Vector3(570,36,0)));
        copyright.Entities.Add(new Text("版权说明示例：第一行",new Vector3(3,24,0),8));
        copyright.Entities.Add(new Text("版权说明示例：第二行",new Vector3(3,7,0),8));
        border.Entities.Add(new Insert(copyright, Vector3.Zero));
        // The approved title template can extend below the visible rectangle
        // but remain inside the legacy frame; it must still be imported.
        titleReference.Position = new Vector3(1700, 490, 0);
        string copyrightTemplate = Path.Combine(directory,"copyright-template.dxf");
        source.Save(copyrightTemplate);
        Dxf2010Compatibility.NormalizeRasterOwner(copyrightTemplate);
        var fixedOptions = System.Text.Json.JsonSerializer.Deserialize<DrawingOptions>(
            """{"SheetFooter":{"Visible":false,"X":9,"Y":5,"TextHeight":12,"MaxWidth":40,"AvoidFrameText":true}}""")!
            with { TemplatePath = copyrightTemplate, OutputFileName = "辊密封_1218_验收" };
        fixedOptions = fixedOptions with { TitleBlockAttributes = new() { ["DESIGNER"] = "设检ok" } };
        var legacyFrame = DrawingResources.Load(fixedOptions).Frame!;
        Check(Math.Abs(legacyFrame.Boundary.Width - 1044) < .01 && Math.Abs(legacyFrame.FooterBoundary.Width - 1000) < .01,
            "Use the legacy frame for components and the plotted rectangle only for footer placement");
        Check(DrawingResources.TitleFields(fixedOptions).Count == 5 &&
            DrawingResources.TitleFields(fixedOptions).Any(f => f.Key == "DESIGNER" && f.Value == "原设计"),
            "Title properties must include a title block below the plotted rectangle but inside the legacy frame");
        var fixedMark = MachiningDxf.CreatePreview(page,fixedOptions,2,3).Marks.OfType<PreviewFooter>().Single();
        var fixedOutput = Path.Combine(directory, "copyright-footer-fixed.dxf");
        MachiningDxf.WritePdfPage(fixedOutput,page,fixedOptions,fixedOptions.ResolvedFileName,2,3);
        var fixedSheet = DxfDocument.Load(fixedOutput);
        double fixedScale = fixedSheet.Entities.Inserts.Single(i=>i.Block.Name=="SYNTHETIC_FRAME").Scale.Y;
        var fixedFooter = fixedSheet.Entities.Texts.Single(t=>t.Layer.Name=="FOOTER");
        var fixedTitle = fixedSheet.Entities.Inserts.Single(i=>i.Block.Name.StartsWith("SYNTHETIC_TITLE", StringComparison.Ordinal));
        Check(Convert.ToString(fixedTitle.Attributes.Single(a=>a.Tag=="DESIGNER").Value) == "设检ok",
            "The restored title block and saved title values must survive export");
        var fixedFrame = fixedSheet.Entities.Inserts.Single(i=>i.Block.Name=="SYNTHETIC_FRAME");
        Check(fixedFooter.Value == "辊密封_1218_验收  第2页 共3页" && fixedMark.Text == fixedFooter.Value &&
            Math.Abs((fixedFooter.Position.X-fixedFrame.Position.X)/fixedScale - 3*1000.0/285) < .01 &&
            Math.Abs((fixedFooter.Position.Y-fixedFrame.Position.Y)/fixedScale - 14*1000.0/285) < .01 &&
            Math.Abs(fixedFooter.Height/fixedScale - 2.4*1000.0/285) < .01 &&
            Math.Abs(fixedFooter.Position.Y-fixedMark.Position.Y) < .01 &&
            fixedFooter.Position.Y-fixedFrame.Position.Y-36*fixedScale > 2*1000.0/285*fixedScale,
            "Ignore saved custom/hidden/auto settings; put the footer in the visible left strip just above the copyright divider");
        titleReference.Layer = guide.Layer;
        string legacyTitleTemplate = Path.Combine(directory,"legacy-nonplot-title.dxf");
        source.Save(legacyTitleTemplate);
        var legacyTitleOptions = fixedOptions with { TemplatePath = legacyTitleTemplate };
        Check(DrawingResources.TitleFields(legacyTitleOptions).Any(f=>f.Key=="DESIGNER"),
            "A title reference layer must not be filtered out of the settings fields");
        MachiningDxf.WritePdfPage(fixedOutput,page,legacyTitleOptions,fixedOptions.ResolvedFileName,2,3);
        Check(DxfDocument.Load(fixedOutput).Entities.Inserts.Any(i=>i.Block.Name.StartsWith("SYNTHETIC_TITLE", StringComparison.Ordinal)),
            "Export must preserve the legacy non-plot title block reference without changing its layer flags");
        MachiningDxf.WritePdfPage(fixedOutput,page,fixedOptions,fixedOptions.ResolvedFileName,2,3);
        var unframed = MachiningDxf.CreatePreview(page,fixedOptions with { IncludeFrame = false }).Marks.OfType<PreviewFooter>().Single();
        Check(Math.Abs(unframed.Position.X/unframed.Position.Y-3.0/14) < .001,
            "Without a frame, the fixed footer starts from the paper corner");
        var configured=options with{TitleBlockAttributes=new(){["material"]="陶瓷纤维",["DESIGNER"]="设计甲",["DATE"]="",["项目"]="辊密封项目"}};
        string json=System.Text.Json.JsonSerializer.Serialize(configured);
        configured=System.Text.Json.JsonSerializer.Deserialize<DrawingOptions>(json)??throw new Exception("Settings round trip failed");
        string custom=Path.Combine(directory,"title-attributes.dxf");MachiningDxf.WriteCombined(custom,[page,page with{Name="辊密封_1028_B02"}],configured);
        var customSaved=DxfDocument.Load(custom)??throw new Exception("Cannot read customized title fields");
        var customTitles=customSaved.Entities.Inserts.Where(i=>i.Block.Name.StartsWith("SYNTHETIC_TITLE",StringComparison.Ordinal)).ToArray();
        Check(customTitles.Length==2&&customTitles.All(i=>Convert.ToString(i.Attributes.Single(a=>a.Tag=="MATERIAL").Value)=="陶瓷纤维"),"Case insensitive title overrides must survive settings serialization and apply to every page");
        Check(customTitles.All(i=>Convert.ToString(i.Attributes.Single(a=>a.Tag=="DESIGNER").Value)=="设计甲"&&Convert.ToString(i.Attributes.Single(a=>a.Tag=="DATE").Value)=="原日期"),"Custom title values must be written and blank fields must retain template values");
        Check(customTitles.Any(i=>Convert.ToString(i.Attributes.Single(a=>a.Tag=="TITLE").Value)=="辊密封B02"),"Custom metadata must preserve automatic per-part names");
        Check(customTitles.SelectMany(i=>i.Block.Entities.OfType<Insert>()).All(i=>Convert.ToString(i.Attributes.Single(a=>a.Tag=="项目").Value)=="辊密封项目"),"Nested title fields must be updated in the saved DXF");
        Check(customTitles.All(i=>i.Block.Entities.OfType<Insert>().All(n=>Convert.ToString(n.Attributes.Single(a=>a.Tag=="TITLE").Value)==Convert.ToString(i.Attributes.Single(a=>a.Tag=="TITLE").Value))),"Nested automatic titles must retain each sheet's own part name");
        Check(DrawingResources.TitleFields(options).Any(f=>f.Key=="MATERIAL"&&f.Value=="原材料"),"Title customization must leave the source template unchanged");
        string crowded=Path.Combine(directory,"crowded-sample.dxf");
        var tightTop=page.Top with{Lines=page.Top.Lines.Append(new Line2(new(32,0),new(32,160),"VISIBLE")).ToArray()};
        // A front arc would deliberately suppress the stray x=32 edge:
        // only a straight-edged fixture exercises the 30 + 2 mm chain.
        var plainFront = new Projection2("front",[],[new([new(0,0),new(300,0),new(300,100),new(0,100)],true,"VISIBLE")],new(0,0,300,100));
        MachiningDxf.Write(crowded,page with{Front=plainFront,Top=tightTop});
        var dense=DxfDocument.Load(crowded)??throw new Exception("Cannot read dense annotation fixture");
        Check(dense.Entities.Dimensions.Any(),"Dense dimension output must reopen; serialized spacing is verified independently with ezdxf");
        bool rejected=false;
        try{MachiningDxf.Write(Path.Combine(directory,"wrong-angle.dxf"),page with{End=page.End with{Name="right"}});}catch(InvalidDataException){rejected=true;}
        Check(rejected,"First-angle drawing must refuse a right-side projection on the right");
        return checks;
    }
}
