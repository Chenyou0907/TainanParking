using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace Parking;


internal record RoadCam(string Road,string Dir,string Mile,Place Point,string Url);
internal record RoadFlow(string Name,string Direction,int Speed,DateTime Stamp,Place Point);
internal static class Highway
{
    internal static async Task<XElement> Xml(string file)=>XElement.Parse(await Network.Http.GetStringAsync("https://tisvcloud.freeway.gov.tw/history/motc20/"+file+".xml"));
    internal static async Task<RoadCam[]> Cameras()
    {
        var root=await Xml("CCTV");
        return root.ElementsOf("CCTV").Select(x=>new RoadCam(x.F("RoadName"),x.F("RoadDirection"),x.F("LocationMile"),
            new(x.F("CCTVID"),double.TryParse(x.F("PositionLat"),CultureInfo.InvariantCulture,out var y)?y:0,
            double.TryParse(x.F("PositionLon"),CultureInfo.InvariantCulture,out var z)?z:0),x.F("VideoStreamURL")))
            .Where(c=>c.Point.Point("car").Located&&Uri.TryCreate(c.Url,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.Host.EndsWith(".freeway.gov.tw")).ToArray();
    }
    static int Meter(string text)=>int.TryParse(text.Replace("K+",""),out var n)?n:-1;
    internal static async Task<RoadFlow[]> Speeds()
    {
        var cams=Cameras();
        var roots=await Task.WhenAll(Xml("Section"),Xml("LiveTraffic"));
        var live=roots[1].ElementsOf("LiveTraffic").DistinctBy(x=>x.F("SectionID")).ToDictionary(x=>x.F("SectionID"));
        var locations=(await cams).ToLookup(x=>(x.Road,x.Dir));
        List<RoadFlow> rows=[];
        foreach(var r in roots[0].ElementsOf("Section"))
        {
            if(!live.TryGetValue(r.F("SectionID"),out var data)||!int.TryParse(data.F("TravelSpeed"),out var speed)||speed is <0 or >180||
                Network.TaiwanTime(data.F("DataCollectTime")) is not DateTime time||time<Lot.Now.AddMinutes(-15)||time>Lot.Now.AddMinutes(2))continue;
            int start=Meter(r.F("StartKM")),end=Meter(r.F("EndKM"));
            var cam=locations[(r.F("RoadName"),r.F("RoadDirection"))].FirstOrDefault(c=>Meter(c.Mile)>=Math.Min(start,end)&&Meter(c.Mile)<=Math.Max(start,end));
            if(cam!=null&&start>=0&&end>=0)rows.Add(new(r.F("SectionName"),cam.Dir,speed,time,cam.Point));
        }
        return rows.ToArray();
    }
}
internal record DrivePath(double Km,double Minutes,Place[] Steps)
{
    public double Near(Place point)=>Steps.Where((_,i)=>i%Math.Max(1,Steps.Length/180)==0).Min(p=>point.Point("car").Distance(p.Point("car")));
    public static DrivePath[] Parse(string json)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if(root.Child("waypoints").EnumerateArray().Any(x=>x.Real("distance") is null or >350))return [];
        return root.Child("routes").EnumerateArray().Select(r=>new DrivePath(r.Child("distance").GetDouble()/1000,
            r.Child("duration").GetDouble()/60,r.Child("geometry").Child("coordinates").EnumerateArray()
            .Select(c=>new Place("",c[1].GetDouble(),c[0].GetDouble())).ToArray())).Where(x=>x.Steps.Length>1&&x.Km>0).OrderBy(x=>x.Minutes).ToArray();
    }
}
internal static partial class Geo
{
    internal static async Task<DrivePath[]> Drive(Place a,Place b)=>DrivePath.Parse(await Read(FormattableString.Invariant(
        $"https://routing.openstreetmap.de/routed-car/route/v1/driving/{a.Lon:F6},{a.Lat:F6};{b.Lon:F6},{b.Lat:F6}?overview=full&geometries=geojson&alternatives=true")));
}
public partial class MainWindow
{
    static string Coordinates(Place x)=>FormattableString.Invariant($"{x.Lat:F6},{x.Lon:F6}");
    static async Task<Place> Resolve(string q)
    {
        var xy=q.Trim().Split(',');
        if(xy.Length==2&&double.TryParse(xy[0],CultureInfo.InvariantCulture,out var a)&&double.TryParse(xy[1],CultureInfo.InvariantCulture,out var b))
        {
            var p=new Place(q,a,b);if(p.Point("car").Located)return p;
            throw new ArgumentException();
        }
        if(q.Trim().Length==0)throw new ArgumentException();
        return (await Geo.Find(q,Nation.All)).First();
    }
    void Module1(object sender,RoutedEventArgs e)
    {
        OpenSheet("開車路線與國道路速");
        Line("輸入含縣市的地標或緯度,經度。確認後地標交由 Nominatim，座標交由 OSRM。");
        var a=Field("出發地","",90);
        var b=Field("目的地",current is {Located:true} l?Coordinates(new(l.Name,l.Lat!.Value,l.Lon!.Value)):"",90);
        var msg=Line("",true);
        ActionButton("比較開車路線",async (btn,_)=>{
            if(Showcase.Enabled)return;
            ((Button)btn).IsEnabled=false;
            try
            {
                msg.Text="查詢路線與路速…";
                var from=await Resolve(a.Text);var to=await Resolve(b.Text);
                var paths=await Geo.Drive(from,to);
                RoadFlow[] flow=[];
                try{flow=await Highway.Speeds();}catch{ }
                if(!Here(msg))return;
                if(paths.Length==0){msg.Text="未取得可用路線，請調整起訖點";return;}
                OpenSheet("開車路線比較");
                var now=Lot.Now;
                Line($"{from.Name.Split('，')[0]} → {to.Name.Split('，')[0]}　{now:HH:mm} 出發",true);
                Line("OSRM 路網估計，未計即時壅塞。國道路速取沿線 1 公里內攝影機所屬路段，可能包含對向或鄰路。");
                foreach(var route in paths.Take(3))
                {
                    var via=route.Steps[route.Steps.Length/2];
                    Line($"方案 {Array.IndexOf(paths,route)+1}　{route.Km:0.0} 公里　約 {Math.Ceiling(route.Minutes)} 分　{now.AddMinutes(route.Minutes):HH:mm} 抵達",true);
                    var obs=flow.Where(x=>route.Near(x.Point)<=1).OrderBy(x=>x.Speed).Take(3).ToArray();
                    foreach(var s in obs)Line($"{s.Name} {s.Direction}　{s.Speed} km/h　{s.Stamp:HH:mm}");
                    if(obs.Length==0)Line("沿線沒有可核對的近期國道路速");
                    ActionButton("以途經點開啟 Google 地圖",(_,_)=>Open($"https://www.google.com/maps/dir/?api=1&origin={Coordinates(from)}&destination={Coordinates(to)}&waypoints={Coordinates(via)}&travelmode=driving"));
                }
                Line("只顯示服務回傳的路線。Google 地圖可能重新規劃。");
                ActionButton("調整行程",Module1);
            }
            catch{msg.Text="地點或路線無法辨識，請核對後重試。";}
            finally{((Button)btn).IsEnabled=true;}
        });
    }
}
