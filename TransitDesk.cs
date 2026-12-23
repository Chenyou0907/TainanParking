using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace Parking;


internal record StopInfo(string Id,string RouteId,string Line,Place Point);
internal static class Routes
{
    internal static readonly HttpClient Http=new(new HttpClientHandler{AutomaticDecompression=System.Net.DecompressionMethods.All}){Timeout=TimeSpan.FromSeconds(45)};
    public static readonly Lazy<Place[]> Rail=new(()=>Taiwan.Resource<JsonElement[]>("Rail").Select(x=>new Place(x[3]+" "+x[0],x[1].GetDouble(),x[2].GetDouble())).ToArray());
    static readonly Lazy<StopInfo[]> Stops=new(()=>Taiwan.Resource<string[][]>("BusStops").Select(x=>new StopInfo(x[0],x[1],x[2],
        new(x[3],double.TryParse(x[4],CultureInfo.InvariantCulture,out var a)?a:0,double.TryParse(x[5],CultureInfo.InvariantCulture,out var b)?b:0)))
        .Where(s=>s.Point.Point("car").Located).ToArray());
    public static StopInfo[] Nearby(Lot site)=>Stops.Value.Where(s=>s.Point.Point("car").Distance(site)<=2)
        .OrderBy(s=>s.Point.Point("car").Distance(site)).ToArray();
    public static Dictionary<(string,string),int> Times(string csv)
    {
        Dictionary<(string,string),int> result=[];
        foreach(var row in csv.Split('\n').Skip(1))
        {
            var cols=row.Replace("\"","").Trim().Split(',');
            if(cols.Length==4&&int.TryParse(cols[2],out var s)&&s>=0)result[(cols[1],cols[0])]=s;
        }
        return result;
    }
    public static double Carbon(double km,double grams)=>km*grams/1000;
}
public partial class MainWindow
{
    void Module4(object sender,RoutedEventArgs e)
    {
        if(current is not {Located:true} site){Notify("請先在清單選擇停車場");return;}
        OpenSheet("大眾運輸與轉乘");
        Line(site.Name+"　·　依直線距離排序",true);
        ActionButton("公車、YouBike 與步行接駁",TransferSheet);
        ActionButton("比較通勤碳排",CarbonDesk);
        var near=Routes.Nearby(site);
        var status=Line(near.Length>0?"可查詢新北市公車路線（含跨市站牌）":"周邊 2 公里未收錄新北市公車路線");
        var board=new StackPanel();
        if(near.Length>0&&!Showcase.Enabled)ActionButton("更新預估到站",async (b,_)=>{
            ((Button)b).IsEnabled=false;status.Text="讀取中…";
            board.Children.Clear();
            try
            {
                var raw=await Routes.Http.GetStringAsync("https://data.ntpc.gov.tw/api/datasets/07f7ccb3-ed00-43c4-966d-08e9dab24e95/csv/file");
                if(!Here(status))return;
                var eta=Routes.Times(raw);
                var matches=near.Where(s=>eta.ContainsKey((s.Id,s.RouteId))).DistinctBy(s=>s.Line).Take(7).ToArray();
                status.Text=$"{Lot.Now:HH:mm:ss} 取得　{matches.Length} 條路線　原始資料未標回報時間，按秒換算";
                foreach(var s in matches)
                {
                    var value=eta[(s.Id,s.RouteId)];
                    var t=Line($"{s.Line}　{s.Point.Name}　距 {site.Distance(s.Point.Point("car"))*1000:0} m　預估 {Math.Ceiling(value/60d)} 分（{value} 秒）",true);
                    SheetBody.Children.Remove(t);board.Children.Add(t);
                }
            }catch{status.Text="未取得有效到站資料";}finally{((Button)b).IsEnabled=true;}
        });
        SheetBody.Children.Add(board);
        Line("鄰近鐵路車站",true);
        var rail=Routes.Rail.Value.OrderBy(x=>site.Distance(x.Point("car"))).ToArray();
        foreach(var group in rail.GroupBy(x=>x.Name.Split(' ')[0]))
        foreach(var p in group.Take(2))
        {
            double km=site.Distance(p.Point("car"));
            if(km>35)continue;
            ActionButton($"{p.Name}　{km:0.00} km　·　大眾運輸路線",(_,_)=>Open($"https://www.google.com/maps/dir/?api=1&origin={site.Lat!.Value.ToString(CultureInfo.InvariantCulture)},{site.Lon!.Value.ToString(CultureInfo.InvariantCulture)}&destination={Coordinates(p)}&travelmode=transit"));
        }
        Line("鐵路為位置索引，無列車即時班次。© OpenStreetMap contributors · ODbL 1.0");
    }
    void CarbonDesk(object sender,RoutedEventArgs e)
    {
        OpenSheet("通勤碳排比較");
        Line("各方式採相同行程公里數，請輸入有來源的每人公里排放係數，單位為克 CO₂e。空白不列入。");
        var km=Field("單程公里數","");
        var values=new[]{"自用車","公車","軌道運輸","單車"}.ToDictionary(x=>x,x=>Field(x+"　克／人公里",""));
        var summary=Line("",true);
        ActionButton("依輸入係數比較",(_,_)=>{
            if(!double.TryParse(km.Text,out var d)||!(d>0&&d<=5000)){summary.Text="請核對公里數";return;}
            List<(string name,double co2)> result=[];
            foreach(var (name,box) in values)
            {
                if(box.Text=="")continue;
                if(!double.TryParse(box.Text,out var g)||!(g>=0&&g<=100000)){summary.Text="請核對 "+name;return;}
                result.Add((name,Routes.Carbon(d,g)));
            }
            summary.Text=result.Count<2?"至少填兩種方式":string.Join("\n",result.OrderBy(x=>x.co2).Select(x=>$"{x.name}　{x.co2:0.###} kg CO₂e／人"));
        });
        ActionButton("環境部碳足跡係數來源",(_,_)=>Open("https://data.gov.tw/dataset/28176"));
        Line("公里數 × 係數 ÷ 1,000。請使用相同年度、相同排放邊界的係數。");
    }
}
