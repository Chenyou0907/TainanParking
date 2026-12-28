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


internal record IncidentPlan(string Name,int Drive,int Seek,int Walk,bool Roof,bool Blocked,bool Full);
internal static class Practice
{
    public static (string Name,int Total,int Score)[] Rank(IEnumerable<IncidentPlan> options,int scene,int left)
    {
        return options.Where(x=>!(scene==1&&x.Full||scene==2&&x.Blocked)).Select(x=>{
            int minutes=x.Drive+x.Seek+x.Walk+(scene==0&&!x.Roof?x.Walk:0);
            int score=minutes+(scene==0&&!x.Roof?12:0)+(scene==3&&minutes>left?30:0);
            return (x.Name,Total:minutes,Score:score);
        }).OrderBy(x=>x.Score).ThenBy(x=>x.Total).ToArray();
    }
    public static IncidentPlan[] Options=>[new("甲 · 近站平面場",8,4,5,false,true,true),
        new("乙 · 公園地下場",13,3,4,true,true,false),new("丙 · 河岸轉乘場",9,2,8,false,false,false)];
    public static string Delay(DateTime? latest,DateTime now)=>latest==null?"無時間":latest>now.AddMinutes(5)?"時間異常":
        $"{Math.Max(0,(int)(now-latest.Value).TotalMinutes)} 分前";
}
public partial class MainWindow
{
    readonly Dictionary<string,string> checks=[];
    Dictionary<string,string> issues=[];
    int[] pins=[2,4,5];
    bool compactHome;
    Button[] Services=>[S0,S1,S2,S3,S4,S5,S6,S7,S8,V1,V2,V3,V4,V5,V6,V7,Transfer,TourButton,Pressure,CityButton,Hub,Butler];
    void InitHome()
    {
        if(store!=null)
        {
            for(int i=0;i<pins.Length;i++)pins[i]=Math.Clamp(store.Value("pin6-"+i,pins[i]),0,Services.Length-1);
            compactHome=store.Value("compact6")==1;
        }
        FillShortcuts();
        SizeChanged+=(_,_)=>{if(ready)LayoutHome();};
    }
    void LayoutHome()
    {
        bool show=Home.IsChecked==true&&!wide;
        HomeTools.Visibility=Show(show);
        InfoHeight.Height=new GridLength(show?(compactHome?52:155):103);
        if(show)Metrics.Visibility=Show(!compactHome);
        RegionNote.Visibility=Show(ActualWidth>=1180);
        Countdown.Visibility=Show(ActualWidth>=1220);
    }
    void FillShortcuts()
    {
        FavoritesBar.Children.Clear();
        foreach(int index in pins)
        {
            var service=Services[index];
            var b=new Button{Content=service.Content,Padding=new(6,7,6,7),Margin=new(3,1,3,1),ToolTip=service.Content};
            b.SetResourceReference(BackgroundProperty,"Input");
            b.Click+=(_,_)=>service.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,service));
            FavoritesBar.Children.Add(b);
        }
    }
    void FloatAssistant(object sender,RoutedEventArgs e)
    {
        AssistantMode.Text=LocalModel.Available&&!Showcase.Enabled?LocalModel.Label:"內建規則";
        AssistantFocus.Text=current?.Name??"請先選擇停車場";
        FastRoute.IsEnabled=FastModel.IsEnabled=!Showcase.Enabled;
        HelperBubble.IsOpen=true;
    }
    void LaunchHelp(object sender,RoutedEventArgs e)
    {
        HelperBubble.IsOpen=false;
        if(sender==FastChat)Desk1(this,e);
        else if(sender==FastModel)Desk0(this,e);
        else Concierge(this,e);
    }
    void ConfigureHome(object sender,RoutedEventArgs e)
    {
        OpenSheet("自訂首頁");
        Line("常用工具",true);
        Line("選三個不同的功能，依序放在首頁上方。");
        var options=Services.Select(b=>b.Content.ToString()).ToArray();
        var edits=pins.Select(i=>new ComboBox{ItemsSource=options,SelectedIndex=i,Margin=new(0,6,0,5)}).ToArray();
        foreach(var c in edits)SheetBody.Children.Add(c);
        var compact=new CheckBox{Content="收起數字卡，增加清單和地圖空間",Margin=new(0,10,0,9),IsChecked=compactHome};
        SheetBody.Children.Add(compact);
        var status=Line("");
        ActionButton("儲存首頁",(_,_)=>Safely(db=>{
            var next=edits.Select(x=>x.SelectedIndex).ToArray();
            if(next.Distinct().Count()!=3){status.Text="請選擇三個不同的工具。";return;}
            for(int j=0;j<3;j++)db.Put("pin6-"+j,next[j].ToString());
            db.Put("compact6",compact.IsChecked==true?"1":"0");
            compactHome=compact.IsChecked==true;pins=next;
            FillShortcuts();CloseSheet(this,e);RenderPage();
        }));
        ActionButton("還原預設選項",(_,_)=>{for(int j=0;j<3;j++)edits[j].SelectedIndex=new[]{2,4,5}[j];compact.IsChecked=false;});
    }
    void FullScreenStart(object sender,RoutedEventArgs e)
    {
        if(current?.Located!=true){Notify("請先選取有座標的場站");return;}
        OpenNationalMap(this,e);if(!wide)ToggleFull(this,e);
    }
    void RecordStatus(string area,IEnumerable<string> errors,bool success)
    {
        foreach(var city in area==Nation.All?Taiwan.Cities:new[]{area})
            checks[city]=!Taiwan.Online(city)?"位置索引":success&&!errors.Contains(city)?"讀取成功":"讀取失敗";
    }
    void StatusView(object sender,RoutedEventArgs e)
    {
        OpenSheet("資料來源與回報品質");
        var now=Lot.Now;var group=lots.ToLookup(l=>l.Region);
        Line($"{now:MM/dd HH:mm:ss}　·　{Lot.Types[Vehicle]}　·　有效 {lots.Count(l=>l.Fresh(now)):N0} / {lots.Count:N0} 場",true);
        Line("點選縣市查看問題分類與失敗原因。最新回報時間不代表每一場均已更新。");
        ActionButton("重讀目前區域",async (_,_)=>{
            if(busy||Showcase.Enabled)return;
            await RefreshAsync();
        }).IsEnabled=!busy&&!Showcase.Enabled;
        var header=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new(0,8,0,6)};
        foreach(var pair in new[]{("縣市",80),("連線狀態",98),("資料集",80),("有效場數與比例",170),("最新回報",112)})
        {
            var cell=new TextBlock{Text=pair.Item1,Width=pair.Item2,FontWeight=FontWeights.SemiBold};
            cell.SetResourceReference(TextBlock.ForegroundProperty,"Muted");header.Children.Add(cell);
        }
        SheetBody.Children.Add(header);
        foreach(var city in Taiwan.Cities)
        {
            var sites=group[city].ToArray();int valid=sites.Count(l=>l.Fresh(now));
            var time=sites.Select(l=>l.Updated).DefaultIfEmpty().Max();
            var state=Showcase.Enabled?"離線展示":!National&&region!=city?"未載入":busy&&Taiwan.Online(city)?"更新中":
                checks.GetValueOrDefault(city,Taiwan.Online(city)?"尚未查詢":"位置索引");
            var ratio=sites.Length>0?$"{valid}/{sites.Length}　{(double)valid/sites.Length:P1}":"—";
            var b=new Button{Margin=new(0,3,0,2),Padding=new(6,9,6,9)};
            var row=new StackPanel{Orientation=Orientation.Horizontal};
            void Add(string value,int width,string tint)
            {
                var cell=new TextBlock{Text=value,Width=width,TextTrimming=TextTrimming.CharacterEllipsis};
                cell.SetResourceReference(TextBlock.ForegroundProperty,tint);row.Children.Add(cell);
            }
            Add(city,80,"Ink");Add(state,98,state=="讀取失敗"?"Amber":"Muted");
            Add(Taiwan.Enabled.ContainsKey(city)?"TDX":Taiwan.Sources.TryGetValue(city,out int id)?id.ToString():"OSM",80,"Muted");
            Add(ratio,170,valid>0?"Mint":"Muted");Add(Practice.Delay(time,now),112,"Muted");
            b.Content=row;SheetBody.Children.Add(b);
            var detail=Line((state=="讀取失敗"?issues.GetValueOrDefault(city,"未能更新")+"　":"")+string.Join("　",sites.GroupBy(x=>x.State(now)).Select(g=>$"{g.Key} {g.Count()}"))+
                "\n"+(sites.FirstOrDefault()?.Source??"請至全臺總覽載入各縣市。")+(city=="新北市"?"　場站 122955／空位 122902":""));
            detail.Visibility=Visibility.Collapsed;b.Click+=(_,_)=>detail.Visibility=Show(!detail.IsVisible);
        }
    }
    void Desk9(object sender,RoutedEventArgs e)
    {
        OpenSheet("停車情境模擬");
        Line("模擬資料　·　不改動即時車位、收藏或歷史紀錄",true);
        var controls=new UniformGrid{Columns=5};SheetBody.Children.Add(controls);
        var minutes=Field("距離約定時間還有幾分鐘","18",3);
        var result=Line("",true);
        var explain=Line("");
        var list=new StackPanel();SheetBody.Children.Add(list);
        var scenes=new[]{"大雨","突然滿位","道路封閉","快遲到","網路中斷"};
        int choice=0;
        void Simulate()
        {
            list.Children.Clear();
            if(!int.TryParse(minutes.Text,out var left)||left<0){result.Text="請輸入非負整數分鐘";explain.Text="";return;}
            var ranked=Practice.Rank(Practice.Options,choice,left);
            result.Text=scenes[choice]+"　·　"+(choice==4?"僅列離線位置，空位未知":"建議 "+ranked[0].Name);
            explain.Text=choice switch{
                0=>"露天步行時間假設加倍，另加 12 分的不便成本。地下場優先。",
                1=>"甲場已滿，排除甲場後重新比較行車、找位和步行時間。",
                2=>"假設甲、乙共用的進場道路封閉，改選可抵達的丙場。",
                3=>ranked[0].Total<=left?"依總時間排序，優先列出可準時抵達的選項。":"所有方案都會遲到，請改約時間或換交通方式。",
                _=>"不使用過期空位或推薦分數。保留場站名稱，待恢復連線後重新查詢。"};
            foreach(var b in controls.Children.OfType<Button>())b.Style=(Style)FindResource((int)b.Tag==choice?(object)"Primary":typeof(Button));
            foreach(var r in ranked)
            {
                var box=new StackPanel{Margin=new(10,7,10,7)};
                var p=Practice.Options.Single(x=>x.Name==r.Name);
                box.Children.Add(new TextBlock{Text=choice==4?r.Name+"　·　空位待確認":
                    $"{r.Name}　行車 {p.Drive} + 找位 {p.Seek} + 步行 {r.Total-p.Drive-p.Seek} = {r.Total} 分　·　"+(r.Total>left?$"晚 {r.Total-left} 分":$"剩 {left-r.Total} 分")});
                if(choice!=4)box.Children.Add(new ProgressBar{Height=5,Maximum=Math.Max(30,left),Value=r.Total,Margin=new(0,8,0,0),
                    Foreground=(Brush)FindResource(r.Total>left?"Amber":"Mint")});
                list.Children.Add(new Border{Background=(Brush)FindResource("Input"),CornerRadius=new CornerRadius(8),Child=box,Margin=new(0,4,0,3)});
            }
        }
        for(int i=0;i<scenes.Length;i++)
        {
            var b=new Button{Tag=i,Content=scenes[i],Padding=new(3,9,3,9)};
            b.Click+=(_,_)=>{choice=(int)b.Tag;Simulate();};controls.Children.Add(b);
        }
        minutes.TextChanged+=(_,_)=>Simulate();Simulate();
        Line("甲乙丙及所有分鐘數均為示範假設。橫條顯示預估總時間，橙色表示超時。");
    }
}
