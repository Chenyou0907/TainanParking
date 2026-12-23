using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace Parking;


internal static class Network
{
    internal static readonly HttpClient Http=new(){Timeout=TimeSpan.FromSeconds(16)};
    internal static string S(this JsonElement o,string k)=>o.ValueKind==JsonValueKind.Object&&o.TryGetProperty(k,out var v)?v.ToString().Trim():"";
    internal static JsonElement Child(this JsonElement o,string k)=>o.ValueKind==JsonValueKind.Object&&o.TryGetProperty(k,out var v)?v:default;
    internal static int? Number(this JsonElement o,string k)=>int.TryParse(o.S(k),out var n)&&n>=0?n:null;
    internal static double? Real(this JsonElement o,string k)=>double.TryParse(o.S(k),NumberStyles.Float,CultureInfo.InvariantCulture,out var n)&&double.IsFinite(n)?n:null;
    internal static DateTime? TaiwanTime(string raw)=>DateTimeOffset.TryParse(raw,CultureInfo.InvariantCulture,DateTimeStyles.None,out var t)?t.ToOffset(TimeSpan.FromHours(8)).DateTime:null;
    internal static string F(this XElement e,string name)=>e.Descendants().FirstOrDefault(x=>x.Name.LocalName==name)?.Value.Trim()??"";
    internal static XElement[] ElementsOf(this XElement e,string name)=>e.Descendants().Where(x=>x.Name.LocalName==name).ToArray();
    internal static string CityCode(string city)=>new[]{"Taipei","NewTaipei","Taoyuan","Taichung","Tainan","Kaohsiung","Keelung","Hsinchu","HsinchuCounty","MiaoliCounty","ChanghuaCounty","NantouCounty","YunlinCounty","Chiayi","ChiayiCounty","PingtungCounty","YilanCounty","HualienCounty","TaitungCounty","PenghuCounty","KinmenCounty","LienchiangCounty"}[Array.IndexOf(Taiwan.Cities,city)];
    static string id=Environment.GetEnvironmentVariable("TDX_CLIENT_ID")??"",secret=Environment.GetEnvironmentVariable("TDX_CLIENT_SECRET")??"",token="";
    static DateTime expires;
    static readonly SemaphoreSlim auth=new(1);
    public static bool Configured=>id.Length>0&&secret.Length>0;
    public static async Task Set(string client,string key)
    {
        await auth.WaitAsync();
        try{id=client;secret=key;token="";expires=default;}finally{auth.Release();}
    }
    internal static async Task<JsonElement[]> Tdx(string path,string field)
    {
        string bearer;
        await auth.WaitAsync();
        try
        {
            if(!Configured)throw new InvalidOperationException("TDX 未設定");
            if(DateTime.UtcNow>=expires)
            {
                using var form=new FormUrlEncodedContent(new Dictionary<string,string>{{"grant_type","client_credentials"},{"client_id",id},{"client_secret",secret}});
                using var response=await Http.PostAsync("https://tdx.transportdata.tw/auth/realms/TDXConnect/protocol/openid-connect/token",form);
                using var d=JsonDocument.Parse(await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync());
                token=d.RootElement.S("access_token");
                if(token=="")throw new InvalidDataException();
                expires=DateTime.UtcNow.AddSeconds(Math.Max(0,(d.RootElement.Number("expires_in")??60)-30));
            }
            bearer=token;
        }
        finally{auth.Release();}
        using var request=new HttpRequestMessage(HttpMethod.Get,"https://tdx.transportdata.tw/api/basic/"+path+"?$format=JSON");
        request.Headers.Authorization=new("Bearer",bearer);
        using var result=await Http.SendAsync(request);
        using var json=JsonDocument.Parse(await result.EnsureSuccessStatusCode().Content.ReadAsStringAsync());
        var root=json.RootElement;
        var rows=root.ValueKind==JsonValueKind.Array?root:root.Child(field);
        if(rows.ValueKind!=JsonValueKind.Array)throw new InvalidDataException();
        return rows.EnumerateArray().Select(r=>r.Clone()).ToArray();
    }
    internal static List<Lot> Merge(string city,JsonElement[] sites,JsonElement[] values)
    {
        var byId=values.Where(x=>x.S("CarParkID")!="").GroupBy(x=>x.S("CarParkID")).ToDictionary(g=>g.Key,g=>g.OrderByDescending(x=>TaiwanTime(x.S("DataCollectTime"))).First());
        List<Lot> rows=[];
        foreach(var x in sites.DistinctBy(x=>x.S("CarParkID")))
        {
            string key=x.S("CarParkID"),name=x.Child("CarParkName").S("Zh_tw");
            if(key==""||name=="")continue;
            var pos=x.Child("CarParkPosition");
            var v=byId.GetValueOrDefault(key);
            var detail=v.Child("Availabilities");
            var car=detail.ValueKind==JsonValueKind.Array?detail.EnumerateArray().FirstOrDefault(d=>d.Number("VehicleType")==1):default;
            var stamp=TaiwanTime(v.S("DataCollectTime"))??TaiwanTime(v.S("SrcUpdateTime"));
            // Never mix total capacity across different vehicle types.
            var free=car.Number("AvailableSpaces");
            var total=car.Number("TotalSpaces");
            if(total==null&&x.Child("Spaces") is {ValueKind:JsonValueKind.Array} capacities)
            {
                var cars=capacities.EnumerateArray().Where(p=>p.Number("VehicleType")==1).ToArray();
                if(cars.Length==1)total=cars[0].Number("Spaces")??cars[0].Number("TotalSpaces");
            }
            if(v.Number("ServiceStatus") is 0 or 2)free=null;
            rows.Add(new("TDX-"+CityCode(city)+"-"+key,name,x.S("TownName") is ""?city:x.S("TownName"),x.S("Address"),x.S("FareDescription"),free,total,stamp,
                pos.Real("PositionLat"),pos.Real("PositionLon")){Region=city,Source="交通部 TDX · "+city});
        }
        return rows;
    }
    public static async Task<List<Lot>> Parking(string city)
    {
        string code=CityCode(city);
        var sites=await Tdx("v1/Parking/OffStreet/CarPark/City/"+code,"CarParks");
        var avail=await Tdx("v1/Parking/OffStreet/ParkingAvailability/City/"+code,"ParkingAvailabilities");
        return Merge(city,sites,avail);
    }
}
public partial class MainWindow
{
    bool Here(FrameworkElement child)=>ready&&Sheet.IsVisible&&SheetBody.Children.Contains(child);
    void Module0(object sender,RoutedEventArgs e)
    {
        OpenSheet("停車資料與授權");
        var now=Lot.Now;
        Line($"{region}　{feed.Count:N0} 筆　·　小型車有效回報 {feed.Count(x=>x.Fresh(now)):N0} 場",true);
        foreach(var g in feed.Where(l=>l.Source!=Taiwan.Osm).GroupBy(l=>l.Region))
            Line($"{g.First().Source}　　有效 {g.Count(l=>l.Fresh(now)):N0} / {g.Count():N0} 場　　最新 {g.Max(l=>l.Updated)?.ToString("MM/dd HH:mm")??"未標時"}");
        Line("其餘位置索引不計入空位。登記容量不代表剩餘格數。");
        ActionButton("嘉義市公有停車場  ·  位置參考",(_,_)=>{
            OpenSheet("嘉義市公有停車場");
            Line("嘉義市政府 52317　·　內附可辨識座標的清單，不含即時空位。");
            foreach(var p in Taiwan.Resource<JsonElement[]>("Chiayi"))
                ActionButton(p[0]+"　"+p[3],(_,_)=>{CloseSheet(this,e);SetPlace(new(p[0].ToString(),p[1].GetDouble(),p[2].GetDouble()));});
        });
        Line(Network.Configured?"TDX 已設定，請選縣市驗證":"TDX 尚未設定　·　公開來源仍可使用",true);
        Line("憑證只在本次執行使用，僅送往交通部。也可設定 TDX_CLIENT_ID、TDX_CLIENT_SECRET 後重啟。");
        var client=Field("Client ID","",180);
        var key=new PasswordBox{MaxLength=200,Padding=new(6),ToolTip="Client Secret"};
        Line("Client Secret");SheetBody.Children.Add(key);
        var city=new ComboBox{ItemsSource=Taiwan.Cities,SelectedItem=National?"臺中市":region,Margin=new(0,10,0,0)};
        SheetBody.Children.Add(city);
        var status=Line("");
        ActionButton("驗證並載入指定縣市",async (button,_)=>{
            if(Showcase.Enabled){status.Text="展示模式不連線";return;}
            string name=(string)city.SelectedItem;
            if(client.Text!=""&&key.Password.Length>0)await Network.Set(client.Text.Trim(),key.Password.Trim());
            client.Clear();key.Clear();
            if(!Network.Configured){status.Text="請先填寫兩項憑證";return;}
            ((Button)button).IsEnabled=false;status.Text="查詢中…";
            try
            {
                var data=await Network.Parking(name);
                if(!Here(status))return;
                if(!data.Any(x=>x.Fresh(Lot.Now)&&x.Located)){status.Text="沒有可驗證的汽車回報，保留原清單";return;}
                Taiwan.Enabled[name]=true;
                CloseSheet(this,e);
                if(name!=region)await ChangeArea(name);else await RefreshAsync();
            }
            catch{status.Text="未取得有效資料，請核對授權、配額或縣市覆蓋。";}
            finally{((Button)button).IsEnabled=true;}
        });
        ActionButton("清除本次授權並恢復公開來源",async (_,_)=>{Taiwan.Enabled.Clear();await Network.Set("","");key.Clear();client.Clear();status.Text="已清除";await RefreshAsync();});
    }
}
