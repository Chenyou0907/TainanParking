using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Parking;

internal record Node(string Kind,string Region,Place Point,string Source,DateTime? Time=null,
    int? Rent=null,int? Return=null,bool Active=true)
{
    public string Availability(DateTime now)
    {
        if(Time==null)return Source;
        if(!Active)return "站點暫停服務";
        if(Time<now.AddMinutes(-15)||Time>now.AddMinutes(5)||Rent is null or <0||Return is null or <0)
            return "借還資料待確認";
        return $"可借 {Rent}　可還 {Return}　{Time:HH:mm}";
    }
}
internal static class Mobility
{
    static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(9)};
    internal static readonly Lazy<Node[]> Index=new(()=>Read("B","公車").Concat(Read("Y","YouBike")).Concat(Read("E","充換電")).ToArray());
    static IEnumerable<Node> Read(string file,string kind)
    {
        foreach(var (city,items) in Taiwan.Resource<Dictionary<string,JsonElement>>("Transit"+file))
        foreach(var p in items.EnumerateArray())
        {
            string title=p[3].ToString();
            yield return new(kind,city,new(title.Length==0?kind+" "+p[0]:title,p[1].GetDouble(),p[2].GetDouble()),"OSM 位置");
        }
    }
    public static Node[] Near(Lot site,double km)=>Index.Value.Where(p=>
        Math.Abs(site.Lat!.Value-p.Point.Lat)<km/109&&Math.Abs(site.Lon!.Value-p.Point.Lon)<km/98&&
        site.Distance(p.Point.Point("car"))<=km).ToArray();
    public static async Task<Node[]> Bikes()
    {
        using var doc=JsonDocument.Parse(await Client.GetStringAsync("https://tcgbusfs.blob.core.windows.net/dotapp/youbike/v2/youbike_immediate.json"));
        return doc.RootElement.EnumerateArray().DistinctBy(x=>x.GetProperty("sno").ToString()).Select(o=>{
            string F(string k)=>o.TryGetProperty(k,out var x)?x.ToString():"";
            int? Count(string key)=>int.TryParse(F(key),out int n)?n:null;
            return new Node("YouBike","臺北市",new(F("sna").Replace("YouBike2.0_",""),
                o.GetProperty("latitude").GetDouble(),o.GetProperty("longitude").GetDouble()),"臺北市 137993",
                DateTime.TryParseExact(F("infoTime"),"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out var d)?d:null,
                Count("available_rent_bikes"),Count("available_return_bikes"),F("act")=="1");
        }).Where(p=>p.Point.Point("car").Located).ToArray();
    }
}

public partial class MainWindow
{
    Node[] bikes=[];
    DateTime bikeTime;
    async void TransferSheet(object sender,RoutedEventArgs e)
    {
        if(current is not {Located:true} site){Notify("請先選擇有座標的停車場");return;}
        OpenSheet("周邊轉乘　·　"+site.Region);
        var state=Line(site.Name+"　讀取附近站點…",true);
        var local=await Task.Run(()=>Mobility.Near(site,3));
        var bikeList=Array.Empty<Node>();
        if(!Showcase.Enabled&&site.Region=="臺北市")
        {
            try
            {
                if((Lot.Now-bikeTime).TotalSeconds>60){bikes=await Mobility.Bikes();bikeTime=Lot.Now;}
                bikeList=bikes;
            }
            catch{ }
        }
        if(!ready||!Sheet.IsVisible||!SheetBody.Children.Contains(state))return;
        IEnumerable<Node> points=local;
        if(bikeList.Length>0)
            points=points.Where(p=>p.Kind!="YouBike"||p.Region!="臺北市").Concat(bikeList);
        var charge=feed.Where(l=>l.Charging>0&&l.Located&&l.Region==site.Region)
            .Select(l=>new Node("充換電",l.Region,new(l.Name,l.Lat!.Value,l.Lon!.Value),$"登記 {l.Charging} · 市府"));
        var nearby=points.Concat(charge).Select(p=>(Stop:p,Km:site.Distance(p.Point.Point("car"))))
            .Where(x=>x.Km<=3).OrderBy(x=>x.Km).ToArray();
        state.Text=site.Name+"　·　直線距離";
        var bar=new WrapPanel{Margin=new(0,5,0,8)};
        SheetBody.Children.Add(bar);
        var kind=new ComboBox{ItemsSource=new[]{"全部類別","公車","YouBike","充換電"},SelectedIndex=0,Width=145};
        var radius=new ComboBox{ItemsSource=new[]{"500 公尺","1 公里","3 公里"},SelectedIndex=1,Width=125,Margin=new(8,0,8,0)};
        bar.Children.Add(kind);bar.Children.Add(radius);
        var show=new Button{Content="顯示在地圖",Padding=new(12,6,12,6)};
        bar.Children.Add(show);
        var label=Line("");
        var results=new StackPanel();
        SheetBody.Children.Add(results);
        var note=Line((bikeList.Length>0?"臺北 YouBike 137993 · 超過 15 分鐘不顯示數量。":"單車僅列位置。")+
            "公車不含班次。充換電含機車，規格與可用狀態需確認。不同來源可能重複。\n"+Taiwan.Osm+"　點選站點會向 OSRM 查步行路線。");
        note.FontSize=12;
        var markedPoints=Array.Empty<Place>();
        void Render()
        {
            results.Children.Clear();
            double limit=radius.SelectedIndex switch{0=>.5,1=>1,_=>3};
            var found=nearby.Where(x=>x.Km<=limit).ToArray();
            string[] names=["公車","YouBike","充換電"];
            label.Text=string.Join("　　 ",names.Select(n=>n+"　"+found.Count(x=>x.Stop.Kind==n)+" 筆"));
            var chosen=kind.SelectedIndex==0?names.SelectMany(n=>found.Where(x=>x.Stop.Kind==n).Take(2)):
                found.Where(x=>x.Stop.Kind==(string)kind.SelectedItem).Take(12);
            var list=chosen.ToArray();
            show.IsEnabled=list.Length>0;
            markedPoints=list.Select(x=>x.Stop.Point with{Name=x.Stop.Kind+" "+x.Stop.Point.Name}).ToArray();
            if(list.Length==0)results.Children.Add(new TextBlock{Text="這個範圍未收錄站點，可擴大距離。",Margin=new(0,14,0,14)});
            foreach(var (p,km) in list)
            {
                var row=new DockPanel();
                void Column(string value,int width,bool accent=false)
                {
                    var t=new TextBlock{Text=value,Width=width,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
                    if(accent)t.SetResourceReference(TextBlock.ForegroundProperty,"Mint");
                    row.Children.Add(t);
                }
                Column(p.Kind,83,true);Column($"{km*1000:N0} m",75);Column(p.Point.Name,240);Column(p.Availability(Lot.Now),184);
                var button=new Button{Content=row,Padding=new(9,8,9,8),Margin=new(0,3,0,3),
                    ToolTip=p.Point.Name+"　"+p.Source+"　查看步行路線",HorizontalContentAlignment=HorizontalAlignment.Left};
                button.Click+=(_,_)=>{
                    CloseSheet(this,e);ShowTransit(site,[p.Point with{Name=p.Kind+" "+p.Point.Name}],3);
                    if(!Showcase.Enabled)TransferWalk(site,p.Point);
                };
                results.Children.Add(button);
            }
        }
        kind.SelectionChanged+=(_,_)=>Render();radius.SelectionChanged+=(_,_)=>Render();
        show.Click+=(_,_)=>{CloseSheet(this,e);ShowTransit(site,markedPoints,radius.SelectedIndex);};
        Render();
    }
    void ShowTransit(Lot site,Place[] points,int range)
    {
        if((!National&&region!=site.Region)||!lots.Any(l=>l.Key==site.Key)){Notify("場站清單已更新，請重新選擇");return;}
        stopRequest++;stops=points;LiveMap(this,new RoutedEventArgs());
        SetPlace(null);ClearFilters();Display(site.Code);
        camera.Set(Project(site,range==0?16:range==1?15:13),range==0?16:range==1?15:13);
        DrawMap();
        Tell("紫色標籤為周邊站點。地圖右鍵可隱藏設施。");
    }
    async void TransferWalk(Lot site,Place point)
    {
        var request=stopRequest;
        var target=point.Point("car");
        WalkInfo.Text="查詢步行至 "+point.Name;
        try
        {
            var path=await Geo.Path(site,target);
            if(ready&&current?.Key==site.Key&&request==stopRequest&&MapTab.IsChecked==true)
                TraceWalk(path,site,target,"步行至 "+point.Name+" ");
        }
        catch{if(request==stopRequest&&ready)WalkInfo.Text="未取得步行路網，僅標示位置";}
    }
}
