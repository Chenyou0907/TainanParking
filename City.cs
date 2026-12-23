using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Parking;

internal record Structure(Point[] Shape,bool Building);
internal static partial class Geo
{
    internal static Point Offset(Lot center,double lat,double lon)=>new((lon-center.Lon!.Value)*111320*Math.Cos(center.Lat!.Value*Math.PI/180),
        (center.Lat.Value-lat)*111320);
    internal static async Task<Structure[]> Buildings(Lot site)
    {
        var box=FormattableString.Invariant($"{site.Lon-.003:F5},{site.Lat-.003:F5},{site.Lon+.003:F5},{site.Lat+.003:F5}");
        var raw=await Read("https://api.openstreetmap.org/api/0.6/map.json?bbox="+box);
        return await Task.Run(()=>Structures(raw,site));
    }
    internal static Structure[] Structures(string raw,Lot site)
    {
        using var doc=JsonDocument.Parse(raw);
        var items=doc.RootElement.GetProperty("elements").EnumerateArray().ToArray();
        var nodes=items.Where(x=>x.GetProperty("type").GetString()=="node").ToDictionary(x=>x.GetProperty("id").GetInt64(),
            x=>Offset(site,x.GetProperty("lat").GetDouble(),x.GetProperty("lon").GetDouble()));
        List<Structure> shapes=[];
        foreach(var item in items.Where(x=>x.GetProperty("type").GetString()=="way"))
        {
            if(!item.TryGetProperty("tags",out var tags))continue;
            bool house=tags.TryGetProperty("building",out var type) && type.GetString()!="no";
            if(!house && !tags.TryGetProperty("highway",out _))continue;
            var p=item.GetProperty("nodes").EnumerateArray().Select(i=>nodes[i.GetInt64()]).ToArray();
            bool inside(Point a)=>Math.Abs(a.X)<340 && Math.Abs(a.Y)<340;
            if(house && p.Length>=4 && p[0]==p[^1] && p.All(inside))shapes.Add(new(p,true));
            if(!house)for(int i=1;i<p.Length;i++)if(inside(p[i-1])&&inside(p[i]))shapes.Add(new([p[i-1],p[i]],false));
        }
        return shapes.ToArray();
    }
}

public partial class MainWindow
{
    Lot? pivot;
    int sceneId;
    bool night;
    double yaw,tilt,scale;
    Point lastPointer;
    Structure[] structures=[];
    readonly DispatcherTimer pulse=new(){Interval=TimeSpan.FromMilliseconds(32)};
    Dictionary<string,double> startHeights=[],targetHeights=[];
    DateTime started;
    async void OpenCity(object sender,RoutedEventArgs e)
    {
        if(current is not {Located:true} selected){Tell("先選擇有座標的停車場");return;}
        pivot=selected;int request=++sceneId;
        City.Visibility=Visibility.Visible;Sidebar.IsEnabled=false;
        CityTitle.Text=selected.Name+"　·　"+selected.Kind;
        structures=[];targetHeights.Clear();
        night=Lot.Now.Hour is <6 or >=18;
        ResetScene(sender,e);AnimateCity();
        CityInfo.Text="載入地圖輪廓中…";
        if(Showcase.Enabled){CityInfo.Text="離線展示只顯示車位柱";return;}
        try
        {
            var shapes=await Geo.Buildings(selected);
            if(!ready || request!=sceneId)return;
            structures=shapes;
            CityInfo.Text=$"© OpenStreetMap contributors · {shapes.Count(s=>s.Building)} 個建築輪廓，樓高為示意。柱高採平方根比例，數字為剩餘格數。";
            RenderCity();
        }
        catch {if(request==sceneId)CityInfo.Text="無法載入建築輪廓，僅顯示車位座標。";}
    }
    void LeaveCity(object sender,RoutedEventArgs e)
    {
        sceneId++;pulse.Stop();City.Visibility=Visibility.Collapsed;Sidebar.IsEnabled=!folded;
    }
    void SunClick(object sender,RoutedEventArgs e){night=!night;RenderCity();}
    void ResetScene(object sender,RoutedEventArgs e){yaw=-.52;tilt=.82;scale=1;RenderCity();}
    void OrbitStart(object sender,MouseButtonEventArgs e){lastPointer=e.GetPosition(Town);Town.CaptureMouse();}
    void OrbitEnd(object sender,MouseButtonEventArgs e)=>Town.ReleaseMouseCapture();
    void Orbit(object sender,MouseEventArgs e)
    {
        if(!Town.IsMouseCaptured)return;
        var p=e.GetPosition(Town);var d=p-lastPointer;lastPointer=p;
        yaw+=d.X*.008;tilt=Math.Clamp(tilt+d.Y*.005,.25,1.48);RenderCity();
    }
    void Dolly(object sender,MouseWheelEventArgs e){scale=Math.Clamp(scale*Math.Pow(1.12,e.Delta/120d),.45,4);RenderCity();}
    void ResizeTown(object sender,SizeChangedEventArgs e){if(pivot!=null)RenderCity();}
    IEnumerable<Lot> Around()=>lots.Where(x=>x.Located && pivot!=null && x.Distance(pivot)<=.39);
    void AnimateCity()
    {
        startHeights=targetHeights;
        targetHeights=Around().ToDictionary(x=>x.Code,x=>x.Fresh(Lot.Now)?6+Math.Sqrt(x.Free!.Value)*8:6);
        started=DateTime.UtcNow;
        pulse.Tick-=CityFrame;pulse.Tick+=CityFrame;pulse.Start();
    }
    void CityFrame(object? sender,EventArgs e)
    {
        RenderCity();
        if((DateTime.UtcNow-started).TotalSeconds>=.8)pulse.Stop();
    }
    void RenderCity()
    {
        double w=Town.ActualWidth,h=Town.ActualHeight;
        if(pivot==null || w<5 || h<5)return;
        double progress=1-Math.Pow(1-Math.Clamp((DateTime.UtcNow-started).TotalSeconds/.8,0,1),3);
        double k=scale*Math.Min(w/935,h/650),cos=Math.Cos(yaw),sin=Math.Sin(yaw);
        double Depth(Point p)=>sin*p.X+cos*p.Y;
        Point Project3(Point p,double z=0)=>new(w/2+k*(cos*p.X-sin*p.Y),
            h*.54+k*(Depth(p)*Math.Sin(tilt)-z*Math.Cos(tilt)));
        Brush Paint(string dark,string day)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(night?dark:day));
        var sky=Paint("#091628","#DCEBF1");var baseColor=Paint("#1D344D","#BDCFDB");
        var roof=Paint("#58799A","#F8FDFF");var wall=Paint("#355579","#95B1C3");var side=Paint("#294461","#7899B0");
        var road=new Pen(Paint("#758AA0","#F8FAEF"),3*k){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        var draw=new DrawingGroup();
        using(var g=draw.Open())
        {
            g.DrawRectangle(sky,null,new Rect(0,0,w,h));
            void Fill(IEnumerable<Point> polygon,Brush brush)
            {
                var pts=polygon.ToArray();
                var geo=new StreamGeometry();
                using(var ctx=geo.Open()){ctx.BeginFigure(pts[0],true,true);for(int i=1;i<pts.Length;i++)ctx.LineTo(pts[i],false,false);}
                geo.Freeze();g.DrawGeometry(brush,null,geo);
            }
            void Block(Point[] ring,double height,Brush a,Brush b,Brush top)
            {
                foreach(var i in Enumerable.Range(1,ring.Length-1).OrderBy(i=>Depth(ring[i])+Depth(ring[i-1])))
                {
                    var p=ring[i-1];var q=ring[i];
                    Fill([Project3(p),Project3(q),Project3(q,height),Project3(p,height)],Depth(q)>Depth(p)?a:b);
                }
                Fill(ring.Select(p=>Project3(p,height)),top);
            }
            Fill([Project3(new(-355,-355)),Project3(new(355,-355)),Project3(new(355,355)),Project3(new(-355,355))],baseColor);
            foreach(var path in structures.Where(x=>!x.Building))g.DrawLine(road,Project3(path.Shape[0]),Project3(path.Shape[1]));
            foreach(var building in structures.Where(x=>x.Building).OrderBy(s=>s.Shape.Average(Depth)))
                Block(building.Shape,12,wall,side,roof);
            var occupied=new List<Rect>();
            foreach(var site in Around().OrderByDescending(x=>x.Code==pivot.Code))
            {
                var p=Geo.Offset(pivot,site.Lat!.Value,site.Lon!.Value);
                double high=progress*targetHeights.GetValueOrDefault(site.Code)+(1-progress)*startHeights.GetValueOrDefault(site.Code);
                var color=site.State(Lot.Now) switch{"充足"=>"#00AE90","偏少"=>"#EE9623","已滿"=>"#DB4859",_=>"#818F9A"};
                var brush=Paint(color,color);
                var ring=new Point[]{new(p.X-8,p.Y-8),new(p.X+8,p.Y-8),new(p.X+8,p.Y+8),new(p.X-8,p.Y+8),new(p.X-8,p.Y-8)};
                var tint=((SolidColorBrush)brush).Color;
                var edge=new SolidColorBrush(Color.FromRgb((byte)(tint.R*.75),(byte)(tint.G*.75),(byte)(tint.B*.75)));
                Block(ring,high,edge,brush,new SolidColorBrush(Color.Add(tint,Color.FromArgb(0,26,26,26))));
                var top=Project3(p,high);
                var label=site.Fresh(Lot.Now)?site.Free.ToString()!:"—";
                var text=new FormattedText(label,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    new Typeface("Segoe UI Semibold"),14,Brushes.White,1);
                var rect=new Rect(top.X-text.Width/2-9,top.Y-34,text.Width+18,26);
                while(occupied.Any(r=>r.IntersectsWith(rect)))rect.Y-=31;
                if(rect.Bottom<top.Y-12)g.DrawLine(new Pen(brush,1),top,new Point(top.X,rect.Bottom));
                occupied.Add(rect);
                g.DrawRoundedRectangle(Paint("#102439","#102439"),new Pen(site.Key==pivot.Key?Brushes.Gold:brush,2),
                    rect,7,7);
                g.DrawText(text,new Point(top.X-text.Width/2,rect.Y+3));
            }
        }
        draw.Freeze();Town.Background=new DrawingBrush(draw){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,w,h)};
    }
}
