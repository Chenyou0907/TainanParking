using System.Diagnostics;
using System.Text;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Parking;


internal record StopOver(Place Point,string Category,double Distance,string Hours);
internal static partial class Geo
{
    internal static readonly string[] LeisureKinds=["景點","餐飲","住宿","公廁","加油站"];
    internal static StopOver[] LeisureRows(string json,Place center,double radius)
    {
        using var doc=JsonDocument.Parse(json);
        List<StopOver> rows=[];
        var origin=center.Point("car");
        foreach(var x in doc.RootElement.GetProperty("elements").EnumerateArray())
        {
            var coords=x.Child("center").ValueKind==JsonValueKind.Object?x.Child("center"):x;
            if(coords.Real("lat") is not double lat||coords.Real("lon") is not double lon)continue;
            var tags=x.Child("tags");
            var cat=tags.S("amenity") switch{"restaurant" or "cafe" or "fast_food"=>1,"toilets"=>3,"fuel"=>4,
                _=>tags.S("tourism") switch{"attraction" or "museum" or "viewpoint"=>0,"hotel" or "hostel" or "guest_house"=>2,_=>-1}};
            if(cat<0||tags.S("access") is "private" or "no")continue;
            var name=tags.S("name:zh");if(name.Length==0)name=tags.S("name");
            var p=new Place(name==""?LeisureKinds[cat]+" "+x.S("id"):name,lat,lon);
            var distance=origin.Distance(p.Point("car"));
            if(p.Point("car").Located&&distance<=radius)rows.Add(new(p,LeisureKinds[cat],distance,tags.S("opening_hours")));
        }
        return rows.OrderBy(x=>x.Distance).ToArray();
    }
    internal static async Task<StopOver[]> Leisure(Place center,int cat,int meters)
    {
        string tag=new[]{"tourism~\"^(attraction|museum|viewpoint)$\"","amenity~\"^(restaurant|cafe|fast_food)$\"",
            "tourism~\"^(hotel|hostel|guest_house)$\"","amenity=toilets","amenity=fuel"}[cat];
        string q=FormattableString.Invariant($"[out:json][timeout:10];nwr[{tag}](around:{meters},{center.Lat:F5},{center.Lon:F5});out center 200;");
        return LeisureRows(await Read("https://overpass-api.de/api/interpreter?data="+Uri.EscapeDataString(q)),center,meters/1000d);
    }
}
public partial class MainWindow
{
    void Desk5(object sender,RoutedEventArgs e)
    {
        OpenSheet("旅遊與周邊服務");
        var point=destination??(current is {Located:true} l?new Place(l.Name,l.Lat!.Value,l.Lon!.Value):null);
        if(point==null){Line("請先在地圖設定目的地或選擇場站。");return;}
        Line("搜尋中心　"+point.Name,true);
        var category=new ComboBox{ItemsSource=Geo.LeisureKinds,SelectedIndex=0};
        var range=new ComboBox{ItemsSource=new[]{"500 公尺","1 公里","3 公里"},SelectedIndex=1,Margin=new(0,5,0,0)};
        SheetBody.Children.Add(category);SheetBody.Children.Add(range);
        var state=Line("依直線距離排序。點選結果設為新目的地，接著可查找附近停車場。");
        var list=new StackPanel();
        var query=ActionButton("搜尋周邊",async (sender,_)=>{
            var go=(Button)sender;
            go.IsEnabled=category.IsEnabled=range.IsEnabled=false;
            state.Text="取得周邊位置中…";list.Children.Clear();
            try
            {
                var rows=await Geo.Leisure(point,category.SelectedIndex,new[]{500,1000,3000}[range.SelectedIndex]);
                if(!Here(state))return;
                state.Text=rows.Length==0?"本次未取得符合條件的地點。":$"取得 {rows.Length} 筆　·　顯示最近 {Math.Min(20,rows.Length)} 筆，點選查附近停車場";
                foreach(var row in rows.Take(20))
                {
                    var b=new Button{Content=new TextBlock{Text=$"{row.Point.Name}　{row.Distance*1000:N0} 公尺",TextWrapping=TextWrapping.Wrap},
                        Margin=new(0,2,0,4),ToolTip=row.Hours==""?"營業時間未知":row.Hours};
                    b.Click+=(_,_)=>{CloseSheet(this,e);SetPlace(row.Point);};list.Children.Add(b);
                }
            }
            catch{state.Text="Overpass 暫時無法回應。請稍後再試或改用地圖搜尋。";}
            finally{go.IsEnabled=category.IsEnabled=range.IsEnabled=true;}
        });
        query.IsEnabled=!Showcase.Enabled;
        void Reset(){list.Children.Clear();state.Text="請重新搜尋以套用條件。";}
        category.SelectionChanged+=(_,_)=>Reset();range.SelectionChanged+=(_,_)=>Reset();
        Line("© OpenStreetMap contributors　查詢座標交給 Overpass，最多取 200 筆。營業狀態請以現場為準。");
        SheetBody.Children.Add(list);
    }
}
