using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace Parking;


internal record Charger(string Name,string Location,string Count,string Specs,Place? Point)
{
    internal static Charger[] Stations()=>Taiwan.Resource<string[][]>("Chargers").Select(x=>new Charger(x[0],x[1],x[2],x[3],
        double.TryParse(x[4],CultureInfo.InvariantCulture,out var y)&&double.TryParse(x[5],CultureInfo.InvariantCulture,out var z)?
        new Place(x[0],y,z):null)).ToArray();
    internal static string Status(JsonElement x,DateTime now)
    {
        var stamp=Network.TaiwanTime(x.S("DataCollectTime"))??Network.TaiwanTime(x.S("SrcUpdateTime"));
        return stamp==null||stamp<now.AddMinutes(-15)||stamp>now.AddMinutes(3)||x.S("ConnectorStatus")==""?
            "可用性未確認":$"狀態代碼 {x.S("ConnectorStatus")}　{stamp:HH:mm}";
    }
    internal static async Task<List<string>> Query(string city)
    {
        string code=Network.CityCode(city);
        var a=await Network.Tdx("v1/EV/Station/City/"+code,"Stations");
        var b=await Network.Tdx("v1/EV/Connector/City/"+code,"Connectors");
        var c=await Network.Tdx("v1/EV/ConnectorLiveStatus/City/"+code,"ConnectorLiveStatuses");
        var d=await Network.Tdx("v1/EV/ChargingRate/City/"+code,"ChargingRates");
        string Key(JsonElement j)=>j.S("StationID")+"/"+j.S("ChargingPointID")+"/"+j.S("ConnectorID");
        var names=a.DistinctBy(x=>x.S("StationID")).ToDictionary(x=>x.S("StationID"),x=>x.Child("StationName").S("Zh_tw"));
        var live=c.ToLookup(Key);var fees=d.ToLookup(Key);
        List<string> rows=[];
        foreach(var conn in b)
        {
            var key=Key(conn);var id=conn.S("StationID");
            if(id==""||conn.S("ConnectorID")=="")continue;
            var states=live[key];var pricing=fees[key];
            var rate=pricing.Count()==1?pricing.First().S("RateDescription"):"";
            string detail=states.Count()==1?Status(states.First(),Lot.Now):"可用性未確認";
            rows.Add($"{names.GetValueOrDefault(id,id)}　{key}　規格代碼 {conn.S("ConnectorType")}\n{detail}　"+(rate!=""?rate:"費率待確認"));
        }
        return rows;
    }
}
public partial class MainWindow
{
    void Module5(object sender,RoutedEventArgs e)
    {
        OpenSheet("電動車補能");
        var site=current;
        Line("國道服務區　·　依小型車停車區參考點估算直線距離",true);
        Line("設備登記數不等於空閒數。導航至服務區停車區，請核對行車方向與充電位置。");
        var kind=new ComboBox{ItemsSource=new[]{"全部規格","CCS1","CCS2","TPC","CHAdeMO"},SelectedIndex=0};
        SheetBody.Children.Add(kind);
        ActionButton("查詢縣市充電槍與費率（需 TDX）",(_,_)=>ChargingLive());
        var list=new StackPanel();SheetBody.Children.Add(list);
        void Draw()
        {
            list.Children.Clear();
            var points=Charger.Stations().Where(x=>kind.SelectedIndex==0||x.Specs.Contains((string)kind.SelectedItem,StringComparison.OrdinalIgnoreCase));
            double Km(Charger x)=>site!=null&&x.Point!=null?site.Distance(x.Point.Point("car")):double.PositiveInfinity;
            foreach(var x in points.OrderBy(Km))
            {
                var h=Line(x.Name+"　"+x.Location+"　"+x.Count+" 格",true);
                var l=Line(x.Specs+"　"+(double.IsFinite(Km(x))?$"{Km(x):0.0} km":"距離未知"));
                foreach(var t in new[]{h,l}){SheetBody.Children.Remove(t);list.Children.Add(t);}
                if(x.Point is Place point)
                {
                    var nav=ActionButton("前往服務區",(_,_)=>Open(point.Point("car").Route));
                    SheetBody.Children.Remove(nav);list.Children.Add(nav);
                }
            }
            if(list.Children.Count==0)list.Children.Add(new TextBlock{Text="清單未收錄這種規格"});
        }
        kind.SelectionChanged+=(_,_)=>Draw();Draw();
    }
    void ChargingLive()
    {
        OpenSheet("縣市充電資訊");
        Line("僅列 API 能明確配對的槍號。未確認的狀態碼不能推論設備可用，請在營運商確認。");
        var cities=new ComboBox{ItemsSource=Taiwan.Cities,SelectedItem=current?.Region??"臺北市"};SheetBody.Children.Add(cities);
        var status=Line(Network.Configured?"已設定憑證":"請至「資料與授權」設定 TDX。",true);
        ActionButton("查詢設備與費率",async (b,_)=>{
            if(!Network.Configured||Showcase.Enabled)return;
            ((Button)b).IsEnabled=false;
            try
            {
                var rows=await Charger.Query((string)cities.SelectedItem);
                if(!Here(status))return;
                status.Text=$"取得 {rows.Count} 筆，最多顯示 100 筆";
                foreach(var row in rows.Take(100))Line(row);
            }
            catch{status.Text="未取得充電槍資料，請核對權限、格式或區域";((Button)b).IsEnabled=true;}
        });
        ActionButton("資料與授權",Module0);
    }
}
