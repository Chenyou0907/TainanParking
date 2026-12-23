using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Parking;

internal record Trail(Walk Time, Place[] Steps);
internal static partial class Geo
{
    public static async Task<Trail> Path(Lot a,Lot b)
    {
        string points=FormattableString.Invariant($"{a.Lon:F6},{a.Lat:F6};{b.Lon:F6},{b.Lat:F6}");
        return ParseTrail(await Read("https://routing.openstreetmap.de/routed-foot/route/v1/driving/"+points+
            "?overview=full&geometries=geojson"));
    }
    internal static Trail ParseTrail(string raw)
    {
        using var doc=JsonDocument.Parse(raw);
        if(doc.RootElement.GetProperty("waypoints").EnumerateArray().Any(p=>p.GetProperty("distance").GetDouble()>100))
            throw new FormatException();
        var route=doc.RootElement.GetProperty("routes")[0];
        var path=route.GetProperty("geometry").GetProperty("coordinates").EnumerateArray()
            .Select(p=>new Place("",p[1].GetDouble(),p[0].GetDouble())).ToArray();
        if(path.Length<2 || path.Any(p=>!p.Point("car").Located))throw new FormatException();
        return new(new(route.GetProperty("distance").GetDouble(),route.GetProperty("duration").GetDouble()),path);
    }
    public static async Task<Place[]> Nearby(Place p)
    {
        var area=FormattableString.Invariant($"({p.Lat-.0046:F5},{p.Lon-.005:F5},{p.Lat+.0046:F5},{p.Lon+.005:F5})");
        var query="[out:json][timeout:10];(nwr[amenity~\"^(bicycle_rental|toilets)$\"]"+area+
            ";nwr[shop=convenience]"+area+";node[highway=bus_stop]"+area+";);out center 120;";
        return ParseStops(await Read("https://overpass-api.de/api/interpreter?data="+Uri.EscapeDataString(query)))
            .Where(x=>x.Point("car").Distance(p.Point("car"))<=.5).ToArray();
    }
    internal static Place[] ParseStops(string raw)
    {
        using var doc=JsonDocument.Parse(raw);
        if(doc.RootElement.TryGetProperty("remark",out _))throw new FormatException();
        return doc.RootElement.GetProperty("elements").EnumerateArray().Select(item=>{
            var pos=item.TryGetProperty("center",out var center)?center:item;
            var tags=item.GetProperty("tags");
            string Tag(string key)=>tags.TryGetProperty(key,out var value)?value.GetString()??"":"";
            var bike=(Tag("brand")+Tag("operator")+Tag("name")+Tag("network")).Contains("YouBike",StringComparison.OrdinalIgnoreCase);
            string type=Tag("amenity") switch {"toilets"=>"公廁","bicycle_rental"=>bike?"YouBike":"單車",
                _=>Tag("shop")=="convenience"?"超商":"公車"};
            return new Place(type+" "+Tag("name"),pos.GetProperty("lat").GetDouble(),pos.GetProperty("lon").GetDouble());
        }).ToArray();
    }
}

public partial class MainWindow
{
    Dictionary<string,Place> entries=[];
    Trail? track;
    bool satellite;
    Place[] stops=[];
    int stopRequest;
    void ReadEntries(Store db)=>entries=JsonSerializer.Deserialize<Dictionary<string,Place>>(db.Setting("entries")??"{}")??[];
    Lot Entry(Lot site)=>entries.TryGetValue(site.Code,out var p)?site with {Lat=p.Lat,Lon=p.Lon}:site;
    void SaveEntry(Lot site,Place? point)=>Safely(db=>{
        var original=feed.First(x=>x.Code==site.Code);
        if(point!=null && (!point.Point("car").Located || !original.Located || original.Distance(point.Point("car"))>.5))
        {Tell("請在原場站 500 公尺內標記入口");return;}
        var next=new Dictionary<string,Place>(entries);
        if(point==null)next.Remove(site.Code);else next[site.Code]=point;
        db.Put("entries",JsonSerializer.Serialize(next));
        entries=next; track=null; WalkInfo.Text=""; routes.Clear();queried.Clear();
        ProjectType();focusKey=null;Display(site.Code);
        Tell(point==null?"已恢復市府座標":"入口已儲存。地圖、試算、導航與匯出座標會使用入口位置。");
    });
    void ExploreHere(object sender,RoutedEventArgs e)
    {
        if(focusKey!=null)MapMenu(Geo.Unproject(camera.Center,zoom),true);
    }
    void MapMenu(Place point,bool center=false)
    {
        var menu=new ContextMenu{PlacementTarget=center?ExploreButton:Viewport,
            Placement=center?System.Windows.Controls.Primitives.PlacementMode.Bottom:System.Windows.Controls.Primitives.PlacementMode.MousePoint};
        void Add(string title,Action action)
        {
            var item=new MenuItem{Header=title};
            item.Click+=(_,_)=>action();
            menu.Items.Add(item);
        }
        Add("設為目的地",()=>SetPlace(point));
        if(current is {Located:true} site)
        {
            Add("設為入口 · "+site.Name,()=>SaveEntry(site,point));
            if(entries.ContainsKey(site.Code))Add("恢復原場站座標",()=>SaveEntry(site,null));
        }
        if(Showcase.Enabled){menu.IsOpen=true;return;}
        Add(satellite?"切換街道圖":"衛星與航照 · Esri",ToggleImagery);
        Add("查附近 500 公尺設施 · Overpass",()=>FindStops(point));
        if(stops.Length>0)Add("隱藏設施",()=>{stopRequest++;stops=[];DrawMap();});
        if(active!=null)Add("從這裡步行回停車處 · OSRM",()=>ReturnCar(point));
        if(track!=null)Add("清除路線",()=>{track=null;WalkInfo.Text="";DrawMap();});
        foreach(var word in new[]{"公車站","YouBike","便利商店","公廁"})
            Add("Google 地圖搜尋附近"+word,()=>Open(FormattableString.Invariant(
                $"https://www.google.com/maps/search/{Uri.EscapeDataString(word)}/@{point.Lat:F6},{point.Lon:F6},17z")));
        menu.IsOpen=true;
    }
    void ToggleImagery()
    {
        satellite=!satellite;
        ImageryCredit.Visibility=Show(satellite);
        cells.Clear();TileLayer.Children.Clear(); DrawMap();
    }
    async void FindStops(Place point)
    {
        int id=++stopRequest;
        stops=[]; DrawMap();Tell("正在查詢公車、單車、超商與公廁…");
        try
        {
            var result=await Geo.Nearby(point);
            if(!ready || id!=stopRequest)return;
            stops=result; DrawMap();
            Tell($"附近設施 {stops.Length} 筆 · 依 OSM 標記，可能不完整。將游標移至標記查看名稱。");
        }
        catch {if(id==stopRequest)Tell("設施查詢失敗，可從右鍵選單改用 Google 地圖搜尋");}
    }
    async void ReturnCar(Place start)
    {
        if(active is not Trip trip)return;
        var m=Meter.Read(trip);
        if(m.Lat==null || m.Lon==null){Tell("此筆計時缺少座標");return;}
        var car=new Place(trip.Name,m.Lat.Value,m.Lon.Value);
        var from=start.Point(Vehicle);var to=car.Point(Vehicle);
        if(!from.Located || !to.Located){Tell("請在臺灣範圍內選點");return;}
        SetPlace(car);var id=lookupId;
        WalkInfo.Text="返程查詢中…";
        try
        {
            var trail=await Geo.Path(from,to);
            if(ready && id==lookupId && active?.Id==trip.Id)TraceWalk(trail,from,to,"找車");
        }
        catch {if(id==lookupId)WalkInfo.Text="無可用返程路線";}
    }
    void TraceWalk(Trail line,Lot a,Lot b,string caption)
    {
        track=line; WalkInfo.Text=caption+"約 "+line.Time;
        for(int z=17;z>=MapCamera.MinZoom;z--)
        {
            var pts=line.Steps.Select(x=>Project(x.Point(Vehicle),z)).Append(Project(a,z)).Append(Project(b,z)).ToArray();
            double left=pts.Min(p=>p.X),right=pts.Max(p=>p.X),top=pts.Min(p=>p.Y),bottom=pts.Max(p=>p.Y);
            if((right-left>Viewport.ActualWidth-95 || bottom-top>Viewport.ActualHeight-120) && z>MapCamera.MinZoom)continue;
            camera.Set(new((left+right)/2,(top+bottom)/2),z);break;
        }
        DrawMap();
    }
    void Overlays(double left,double top,Action<UIElement,double,double> put)
    {
        Point Position(Place p)=>Project(p.Point(Vehicle),zoom)-new Vector(left,top);
        void Badge(Place p,string label,Brush brush)
        {
            var pos=Position(p);
            put(new Border{Background=brush,CornerRadius=new(5),Padding=new(4,2,4,2),ToolTip=p.Name,
                Child=new TextBlock{Text=label,FontSize=11,Foreground=Brushes.White}},pos.X-15,pos.Y-34);
        }
        if(track!=null && replay==null && MapTab.IsChecked==true)
        {
            var pts=new PointCollection(track.Steps.Select(Position));
            foreach(var width in new[]{8,4})
                put(new System.Windows.Shapes.Polyline{Points=pts,Stroke=width==8?Brushes.White:Brushes.BlueViolet,
                    StrokeThickness=width,StrokeLineJoin=PenLineJoin.Round,IsHitTestVisible=false},0,0);
            Badge(track.Steps[0],"起點",Brushes.Indigo);
        }
        if(current!=null && entries.TryGetValue(current.Code,out var entrance))Badge(entrance,"入口",Brushes.DarkCyan);
        foreach(var p in stops)Badge(p,p.Name.Split(' ')[0],Brushes.DarkSlateBlue);
    }
}
