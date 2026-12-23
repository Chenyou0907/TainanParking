using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace Parking;


internal record Bulletin(string Kind,string Name,Place Point,DateTime Stamp,string Detail)
{
    static readonly HttpClient Client=new(new HttpClientHandler{AutomaticDecompression=System.Net.DecompressionMethods.All}){Timeout=TimeSpan.FromSeconds(45)};
    internal static string Group(string type,string body)
    {
        if(new[]{"封閉","封路","坍方","積水","豪雨","淹水","落石"}.Any(body.Contains)||type=="災變")return "災害與封路";
        return type;
    }
    internal static async Task<Bulletin[]> Reports()
    {
        using var d=JsonDocument.Parse(await Client.GetStringAsync("https://rtr.pbs.gov.tw/NMP103_PbsWS/resources/roadData/opendata"));
        List<Bulletin> list=[];
        foreach(var x in d.RootElement.Child("result").EnumerateArray())
        {
            var t=Network.TaiwanTime(x.S("modDttm"));
            if(t==null||t<Lot.Now.AddDays(-1)||t>Lot.Now.AddMinutes(5))continue;
            var p=new Place(x.S("areaNm"),x.Real("y1")??0,x.Real("x1")??0);
            if(!p.Point("car").Located)continue;
            string desc=System.Text.RegularExpressions.Regex.Replace(x.S("comment"),@"(?:0\d[\d -]{7,}\d|[A-Z0-9]{2,4}-[A-Z0-9]{3,4})","…"),type=x.S("roadtype");
            list.Add(new(Group(type,desc),p.Name,p,t.Value,type+"　"+desc));
        }
        return list.ToArray();
    }
    internal static async Task<Bulletin[]> Events()
    {
        using var zip=new System.IO.Compression.ZipArchive(new MemoryStream(await Client.GetByteArrayAsync(
            "https://media.taiwan.net.tw/XMLReleaseAll_public/v2.0/Zh_tw/Event-xml.zip")));
        using var data=zip.GetEntry("EventList.xml")!.Open();
        var items=XElement.Load(data).ElementsOf("Event");
        List<Bulletin> list=[];
        foreach(var x in items)
        {
            var start=Network.TaiwanTime(x.F("StartDateTime"));var end=Network.TaiwanTime(x.F("EndDateTime"));
            if(start==null||end==null||start>Lot.Now.AddDays(7)||end<Lot.Now||x.F("EventStatus").Contains("Cancel"))continue;
            if(!double.TryParse(x.F("PositionLat"),CultureInfo.InvariantCulture,out var lat)||
                !double.TryParse(x.F("PositionLon"),CultureInfo.InvariantCulture,out var lon))continue;
            var p=new Place(x.F("EventName"),lat,lon);
            if(p.Point("car").Located)list.Add(new("近期活動",p.Name,p,start.Value,$"至 {end:MM/dd HH:mm}　"+x.F("StreetAddress")));
        }
        return list.ToArray();
    }
}

public partial class MainWindow
{
    async void Module2(object sender,RoutedEventArgs e)
    {
        var site=Target??current;
        if(site?.Located!=true||Showcase.Enabled){Notify("請在連線模式選擇場站或目的地");return;}
        OpenSheet("周邊路況與活動");
        var state=Line("查詢中　"+site.Name,true);
        async Task<T[]> Safe<T>(Task<T[]> work){try{return await work;}catch{return [];}}
        var a=Safe(Highway.Cameras());var b=Safe(Bulletin.Reports());var c=Safe(Bulletin.Events());
        var rain=Weather.Load(site.Lat!.Value,site.Lon!.Value);
        await Task.WhenAll(a,b,c);
        Weather? w=null;
        try{w=await rain;}catch{}
        if(!Here(state))return;
        var items=(await b).Concat(await c).Select(x=>(Item:x,Km:site.Distance(x.Point.Point("car")))).OrderBy(x=>x.Km).ToArray();
        var cams=(await a).OrderBy(x=>site.Distance(x.Point.Point("car"))).ToArray();
        state.Text=site.Name+"　·　"+Lot.Now.ToString("HH:mm")+" 查詢";
        var bar=new WrapPanel();
        var category=new ComboBox{ItemsSource=new[]{"全部事件","事故","道路施工","災害與封路","近期活動","交通管制","國道攝影機"},Width=155,SelectedIndex=0};
        var radius=new ComboBox{ItemsSource=new[]{"5 公里","20 公里","全臺"},Width=130,SelectedIndex=1,Margin=new(12,0,0,0)};
        bar.Children.Add(category);bar.Children.Add(radius);SheetBody.Children.Add(bar);
        var warning=Line("",true);
        var board=new StackPanel();SheetBody.Children.Add(board);
        void Render()
        {
            board.Children.Clear();
            double km=radius.SelectedIndex switch{0=>5,1=>20,_=>double.MaxValue};
            var near=items.Where(x=>x.Km<=km).ToArray();
            var cameras=cams.Where(x=>site.Distance(x.Point.Point("car"))<=km).ToArray();
            warning.Text=$"災害與封路關鍵字 {near.Count(x=>x.Item.Kind=="災害與封路")}　活動 {near.Count(x=>x.Item.Kind=="近期活動")}　國道影像 {cameras.Length}";
            void Text(string value,bool bold=false){var t=Line(value,bold);SheetBody.Children.Remove(t);board.Children.Add(t);}
            Text(w!=null&&w.Recent(Lot.Now)?$"Open-Meteo {w.Time:HH:mm} 降水 {w.Rain:0.#} mm　"+(w.Rain>0?"注意雨勢與路面":""):"降水資料未取得");
            Text("警廣近 24 小時更新，可能已解除。活動含未來 7 天，僅提示人潮風險。豪雨與積水請核對官方警報。");
            if(a.Result.Length==0||b.Result.Length==0||c.Result.Length==0)Text("來源空白或未取得　"+(a.Result.Length==0?"國道影像 ":"")+(b.Result.Length==0?"警廣 ":"")+(c.Result.Length==0?"觀光活動":""));
            if(category.SelectedIndex is 0 or 6)
            foreach(var cam in cameras.Take(category.SelectedIndex==6?16:1))
            {
                var v=ActionButton($"開啟高公局即時影像　{cam.Road} {cam.Dir} {cam.Mile}　直線 {site.Distance(cam.Point.Point("car")):0.0} km",(_,_)=>Open(cam.Url));
                SheetBody.Children.Remove(v);board.Children.Add(v);
            }
            var filtered=near.Where(x=>category.SelectedIndex==0||x.Item.Kind==(string)category.SelectedItem).Take(30).ToArray();
            foreach(var (m,distance) in filtered)
            {
                Text($"{m.Kind}　{m.Name}　{distance:0.0} km　{m.Stamp:MM/dd HH:mm}",true);
                Text(m.Detail);
            }
            if(filtered.Length==0&&category.SelectedIndex!=6)Text("未取得符合條件的通報，不能推定道路安全。");
        }
        category.SelectionChanged+=(_,_)=>Render();radius.SelectionChanged+=(_,_)=>Render();Render();
        ActionButton("中央氣象署警特報",(_,_)=>Open("https://www.cwa.gov.tw/V8/C/P/Warning.html"));
        ActionButton("再次查詢",Module2);
    }
}
