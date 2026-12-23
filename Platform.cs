using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace Parking;


internal record Destination(string Type,string Area,Place Point,string Info,string Search,bool Fresh=false)
{
    static string Normalize(string text)=>text.Replace('台','臺').Trim();
    static readonly Lazy<Destination[]> NetworkIndex=new(()=>Mobility.Index.Value
        .Select(n=>new Destination(n.Kind,n.Region,n.Point,n.Source,n.Kind=="YouBike"?"單車 自行車":""))
        .Concat(Routes.Rail.Value.Select(p=>new Destination("軌道",Atlas.At(p.Lat,p.Lon)??"",p,"OSM 位置","車站")))
        .Concat(Charger.Stations().Where(c=>c.Point!=null).Select(c=>new Destination("國道充電",
            Atlas.At(c.Point!.Lat,c.Point.Lon)??"",c.Point,"停車區參考點",c.Location+" "+c.Specs))).ToArray());
    internal static Destination[] SearchFor(string text,IEnumerable<Lot> list,DateTime now,bool demo=false)
    {
        string[] terms=Normalize(text).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if(terms.Length==0)return [];
        bool Match(string s)=>terms.All(t=>s.Contains(t,StringComparison.OrdinalIgnoreCase));
        var parking=list.Where(l=>l.Located&&Match(Normalize($"{l.Region} {l.Name} {l.Address} {l.Code} 停車場")))
            .Select(l=>new Destination("停車場",l.Region,new(l.Name,l.Lat!.Value,l.Lon!.Value),
                l.Fresh(now)?$"{l.Kind} 餘 {l.Free:N0} 格 · {l.Updated:HH:mm}":l.State(now),l.Address,l.Fresh(now)));
        if(!demo)
        {
            var local=Atlas.Index.Where(l=>l.Located&&Match(Normalize($"{l.Region} {l.Name} {l.Address} {l.Code} 停車場")))
                .Select(l=>new Destination("停車場",l.Region,new(l.Name,l.Lat!.Value,l.Lon!.Value),"僅位置",l.Address));
            parking=parking.Concat(local).Concat(NetworkIndex.Value.Where(n=>
                Match(Normalize($"{n.Area} {n.Type} {n.Point.Name} {n.Search}"))));
        }
        return parking.DistinctBy(n=>(n.Type,n.Point)).OrderByDescending(n=>n.Fresh)
            .ThenBy(n=>n.Point.Name.Length).ThenBy(n=>n.Area).ToArray();
    }
}
public partial class MainWindow
{
    void Module8(object sender,RoutedEventArgs e)
    {
        if(!ready||Sheet.IsVisible)return;
        if(wide)ToggleFull(this,e);
        OpenSheet(Showcase.Enabled?"臺南展示搜尋":"全臺搜尋與交通服務");
        var input=new TextBox{Tag="Unified",FontSize=18,MaxLength=100,Padding=new(12,9,12,9),
            ToolTip="地名、車站、路名或停車場，可用空格組合"};
        SheetBody.Children.Add(input);
        var tools=new System.Windows.Controls.Primitives.UniformGrid{Columns=4,Margin=new(-3,8,-3,4)};
        SheetBody.Children.Add(tools);
        void Shortcut(string text,RoutedEventHandler action,bool enabled=true,bool accent=false)
        {
            var b=new Button{Content=text,Margin=new(3),Padding=new(5,9,5,9),IsEnabled=enabled};
            if(accent)b.Style=(Style)FindResource("Primary");
            b.Click+=(_,args)=>{CloseSheet(this,args);action(this,args);};
            tools.Children.Add(b);
        }
        Shortcut("AI 與語音",(_,args)=>{
            Concierge(this,args);
            if(input.Text.Trim().Length>0&&SheetBody.Children.OfType<TextBox>().FirstOrDefault() is TextBox ask)
            {ask.Text=input.Text.Trim();ask.Focus();ask.CaretIndex=ask.Text.Length;}
        },!Showcase.Enabled,true);
        Shortcut("全螢幕地圖",(_,args)=>{
            if(MapTab.IsChecked!=true)OpenNationalMap(this,args);
            if(MapTab.IsChecked==true&&!wide)ToggleFull(this,args);
        },current?.Located==true||MapTab.IsChecked==true);
        Shortcut("通勤儀表板",Module7);
        Shortcut("資料與授權",Module0,!Showcase.Enabled);
        Shortcut("路線與路速",Module1,!Showcase.Enabled);
        Shortcut("路況與活動",Module2,!Showcase.Enabled);
        Shortcut("大眾運輸",Module4,!Showcase.Enabled);
        Shortcut("電動車補能",Module5,!Showcase.Enabled);
        Shortcut("省錢助手",Module3);
        Shortcut("預測與備案",Module6);
        Shortcut("周邊轉乘",TransferSheet,!Showcase.Enabled);
        Shortcut("停車紀錄",(_,_)=>TripsTab.IsChecked=true);
        var info=Line("",true);
        var choices=new WrapPanel();
        SheetBody.Children.Add(choices);
        var results=new StackPanel();
        SheetBody.Children.Add(results);
        int request=0;
        async void FindMatches()
        {
            var key=++request;
            var query=input.Text.Trim();
            choices.Children.Clear();results.Children.Clear();
            if(query.Length==0)
            {
                info.Text=Showcase.Enabled?"請輸入臺南展示場站名稱":"搜尋地名、路名或車站，點選結果設定地圖目的地";
                if(!Showcase.Enabled)foreach(var word in new[]{"臺北車站","臺中 高鐵","臺南","高雄 捷運","國道充電"})
                {
                    var example=new Button{Content=word,Margin=new(0,4,8,4)};
                    example.Click+=(_,_)=>{input.Text=word;input.CaretIndex=word.Length;input.Focus();};
                    choices.Children.Add(example);
                }
                return;
            }
            info.Text="比對本機索引中…";
            await Task.Delay(180);
            if(!Here(input)||request!=key)return;
            var snapshot=lots.ToArray();var now=Lot.Now;var demo=Showcase.Enabled;
            Destination[] all;
            try{all=await Task.Run(()=>Destination.SearchFor(query,snapshot,now,demo));}
            catch{if(Here(input)&&request==key)info.Text="索引載入失敗，請嘗試其他關鍵字或重新開啟程式。";return;}
            if(!Here(input)||request!=key)return;
            if(all.Length==0){info.Text=demo?"沒有符合的展示位置。":"沒有符合的位置。可縮短關鍵字或交給 AI 管家查詢。";return;}
            void ShowMatches(string type)
            {
                var group=type=="全部"?all:all.Where(d=>d.Type==type).ToArray();
                info.Text=$"{type}　{group.Length:N0} 筆　·　顯示前 {Math.Min(24,group.Length)} 筆，點選設為目的地";
                results.Children.Clear();
                foreach(var item in group.Take(24))
                {
                    var row=new DockPanel{Width=598};
                    TextBlock Cell(string text,double width,string color)
                    {
                        var cell=new TextBlock{Text=text,Width=width,TextTrimming=TextTrimming.CharacterEllipsis};
                        cell.SetResourceReference(TextBlock.ForegroundProperty,color);
                        row.Children.Add(cell);return cell;
                    }
                    Cell(item.Type,78,"Mint");Cell(item.Area,68,"Muted");Cell(item.Point.Name,212,"Ink");
                    Cell(item.Info,240,item.Fresh?"Mint":"Muted").TextAlignment=TextAlignment.Right;
                    var b=new Button{Content=row,Padding=new(4,9,4,9),Margin=new(0,3,0,2),ToolTip=$"{item.Point.Name}　{item.Search}\n{item.Point.Lat:F5}, {item.Point.Lon:F5}　{item.Info}"};
                    b.Click+=(_,args)=>{CloseSheet(this,args);SetPlace(item.Point);};
                    results.Children.Add(b);
                }
            }
            foreach(var type in all.Select(x=>x.Type).Distinct().Order().Prepend("全部"))
            {
                var b=new Button{Content=type,Margin=new(0,3,6,5),Padding=new(10,6,10,6)};
                b.Click+=(_,_)=>ShowMatches(type);choices.Children.Add(b);
            }
            ShowMatches("全部");
        }
        input.TextChanged+=(_,_)=>FindMatches();
        input.KeyDown+=(_,args)=>{
            if(args.Key==System.Windows.Input.Key.Enter&&results.Children.OfType<Button>().FirstOrDefault() is Button first)
            {args.Handled=true;first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,first));}
        };
        Line("使用已載入場站與本機位置索引。空位依查詢時的回報，僅位置不代表有車位。");
        FindMatches();input.Focus();
    }
}
