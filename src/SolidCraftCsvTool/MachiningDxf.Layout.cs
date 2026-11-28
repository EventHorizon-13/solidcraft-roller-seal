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
    static double TextWidth(string value,double height) => Math.Max(height*.7,value.Sum(c=>c>127 ? 1.1 : .72)*height);
    static Box2 TextBounds(string value,Point2 at,double height,double rotation)
    {
        double width=TextWidth(value,height);
        return Math.Abs(rotation%180)>45 ? new(at.X-height*.6,at.Y-width/2,at.X+height*.6,at.Y+width/2) :
            new(at.X-width/2,at.Y-height*.6,at.X+width/2,at.Y+height*.6);
    }
    static Map Normalize(Projection2 p) => new(p,-p.Bounds.MinX,-p.Bounds.MinY);
    static Scene PlanPage(Writer writer,StepDrawingPage page,int? sequence)
    {
        if (!page.End.Name.Equals("left",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("第一角投影要求左视图位于主视图右侧，不能使用右视图。");
        Map front=Normalize(page.Front),top=Normalize(page.Top),end=Normalize(page.End);
        IReadOnlyList<ArcPath> frontArcs=[];
        var frontScene=writer.Record(()=> {frontArcs=DrawView(writer,front);DrawFrontAnnotations(writer,front,frontArcs);});
        var planScene=writer.Record(()=> {DrawView(writer,top);DrawPlanAnnotations(writer,top,frontArcs.Where(a=>Math.Abs(a.Center.Y-front.Max.Y)<.08||Math.Abs(a.Center.Y-front.Min.Y)<.08).ToArray());});
        var endScene=writer.Record(()=> {DrawView(writer,end);DrawEndAnnotations(writer,end);});
        double sideX=frontScene.Bounds.MaxX+writer.Options.ViewGap-endScene.Bounds.MinX;
        double planY=frontScene.Bounds.MinY-writer.Options.ViewGap-planScene.Bounds.MaxY;
        var result=new Scene();result.Include(frontScene);result.Include(planScene,0,planY);result.Include(endScene,sideX,0);
        if (page.Machining is { } machining)
        {
            double y = result.Bounds.MinY - writer.DimensionRow;
            var notes = writer.Record(() =>
            {
                foreach (string note in machining.DrawingNotes())
                {
                    double textHeight = writer.DimensionTextHeight;
                    writer.Text(note, new(TextWidth(note, textHeight)/2, y), textHeight);
                    y -= textHeight * 1.55;
                }
            });
            result.Include(notes);
        }
        return result;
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

    static void RenderSheets(Writer writer,IReadOnlyList<StepDrawingPage> pages)
    {
        var scenes=pages.Select((p,i)=>PlanPage(writer,p,i+1)).ToArray();
        double margin=writer.Options.FrameMargin;
        var frame=writer.Resources.Frame;
        double baseWidth=frame?.Boundary.Width ?? 1190,baseHeight=frame?.Boundary.Height ?? 849;
        double bottom=(frame==null ? 155 : frame.TitleTop-frame.Boundary.MinY)+margin;
        double availableWidth=baseWidth-2*margin,availableHeight=baseHeight-bottom-margin;
        if(availableWidth<=0 || availableHeight<=0)throw new InvalidDataException("图框内容区不足，请减小图框边距。");
        double factor=Math.Max(1,scenes.Max(s=>Math.Max(s.Bounds.Width/availableWidth,s.Bounds.Height/availableHeight)));
        double sheetWidth=baseWidth*factor,sheetHeight=baseHeight*factor;
        for(int i=0;i<scenes.Length;i++)
        {
            double sheetY=-i*(sheetHeight+writer.Options.SheetGap);
            if(writer.Options.IncludeFrame)writer.DrawFrame(sheetY,factor,sheetWidth,sheetHeight,DrawingName(pages[i].Name,i+1),i+1);
            Scene scene=scenes[i];Box2 b=scene.Bounds;
            double x=margin*factor+(availableWidth*factor-b.Width)/2-b.MinX;
            double y=sheetY+bottom*factor+(availableHeight*factor-b.Height)/2-b.MinY;
            scene.Render(x,y);
        }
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
