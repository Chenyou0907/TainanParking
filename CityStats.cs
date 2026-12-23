using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Parking;

internal record AreaScore(string Name,int Count,int Capacity,int Free)
{
    public double? Pressure=>Capacity>0?100d*(Capacity-Free)/Capacity:null;
    public string Label=>Pressure==null?"無有效回報":$"{Pressure:0.0}%";
    internal static AreaScore Sum(string name,IEnumerable<Lot> lots,DateTime now)
    {
        var data=lots.Where(x=>x.Fresh(now)).ToArray();
        return new(name,data.Length,data.Sum(x=>x.Total!.Value),data.Sum(x=>x.Free!.Value));
    }
    internal static DateTime Monday(DateTime today)=>today.Date.AddDays(-((int)today.DayOfWeek+6)%7);
}

public sealed partial class Store
{
    internal string[] Weekly(DateTime from,DateTime until)
    {
        var lines=new List<string>{$"{from:yyyy/MM/dd} 至 {until.AddTicks(-1):yyyy/MM/dd}　一般小型車",
            "統計本機保存的市府有效回報。每一場同一時間只算一次，未執行期間可能缺資料。"};
        int total=0,full=0;
        for(var day=from;day<until;day=day.AddDays(1))
        {
            using var q=Command("SELECT COUNT(*),COUNT(DISTINCT code),SUM(free=0),AVG(free) FROM observations WHERE instr(code,':')=0 AND stamp>=$a AND stamp<$b");
            q.Parameters.AddWithValue("$a",day.Ticks);
            q.Parameters.AddWithValue("$b",Math.Min(until.Ticks,day.AddDays(1).Ticks));
            using var r=q.ExecuteReader();r.Read();
            int n=r.GetInt32(0);
            if(n==0){lines.Add($"{day:MM/dd}　無觀測");continue;}
            total+=n;full+=r.GetInt32(2);
            lines.Add($"{day:MM/dd}　{r.GetInt32(1)} 場　{n:N0} 筆　平均每筆 {r.GetDouble(3):0.0} 格　滿位 {(double)r.GetInt32(2)/n:P1}");
        }
        lines.Add(total>0?$"合計 {total:N0} 筆，滿位 {full:N0} 筆，佔 {(double)full/total:P1}。":"整段沒有觀測，無法計算滿位比例。");
        lines.Add("回報頻率會影響比例，不能據此推斷實際進出車流或停車次數。");
        return lines.ToArray();
    }
}

public partial class MainWindow
{
    readonly string reportsFolder;
    TextBlock? hubStatus;
    bool writingWeekly;
    async void WeeklyIfDue()
    {
        if(Showcase.Enabled || store==null || writingWeekly)return;
        try
        {
            if(store.Value("weekly")!=1)return;
            var until=AreaScore.Monday(Lot.Now);
            string path=Path.Combine(reportsFolder,$"Tainan-{until.AddDays(-7):yyyyMMdd}.pdf");
            if(File.Exists(path))return;
            writingWeekly=true;
            var lines=store.Weekly(until.AddDays(-7),until);
            await Task.Run(()=>{
                Directory.CreateDirectory(reportsFolder);
                var staging=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{Brief.Save(staging,"本機停車觀測週報",lines);File.Move(staging,path);}
                finally{if(File.Exists(staging))File.Delete(staging);}
            });
            if(ready)Notify("上週報告已儲存，請按「週報資料夾」查看");
        }
        catch(Exception err){if(ready)Tell("週報產生失敗　"+err.Message);}
        finally {writingWeekly=false;}
    }
    void OpenHub(object sender,RoutedEventArgs e)=>Safely(db=>{
        OpenSheet("城市數據中心");
        var now=Lot.Now;
        var all=AreaScore.Sum("全市",lots,now);
        var valid=lots.Where(x=>x.Fresh(now)).ToList();
        var bad=lots.Where(x=>!x.Fresh(now)||x.Conflicting).ToArray();
        hubStatus=Line($"{Lot.Types[Vehicle]}　停車壓力 {all.Label}"+(all.Count>0?$"　·　剩 {all.Free:N0} 格":""),true);
        Line($"{now:MM/dd HH:mm}　依有效回報 {all.Count} 場的已用格數除以容量計算。無有效回報或場名疑義 {bad.Length} 場。");
        var bar=new WrapPanel();
        void Add(string name,RoutedEventHandler handler)
        {
            var b=ActionButton(name,handler);SheetBody.Children.Remove(b);b.Margin=new(0,7,8,5);bar.Children.Add(b);
        }
        Add("歷史縮時",(_,_)=>{
            CloseSheet(this,e);SetPlace(null);ClearFilters();Display();
            StopPlayback();Timeline.Value=Showcase.Enabled?4:1440;movieStep=30;PlayTimeline(this,e);
        });
        Add("異常清單",(_,_)=>{
            OpenSheet("需要核對的回報");
            ActionButton("返回數據中心",OpenHub);
            foreach(var l in bad)Line($"{l.Name}　{l.TimeText}　{l.State(now)}"+(l.Conflicting?"　場名與車種疑似不符":""));
            if(bad.Length==0)Line("目前未發現異常");
        });
        Add("最近七天 PDF",(_,_)=>Safely(d=>{
            var dialog=new Microsoft.Win32.SaveFileDialog{Filter="PDF|*.pdf",FileName="本機停車觀測週報.pdf"};
            if(dialog.ShowDialog(this)==true)Brief.Save(dialog.FileName,"本機停車觀測週報",d.Weekly(now.Date.AddDays(-6),now.AddTicks(1)));
        }));
        if(!Showcase.Enabled)Add("週報資料夾",(_,_)=>Safely(_=>{Directory.CreateDirectory(reportsFolder);Open(reportsFolder);}));
        SheetBody.Children.Add(bar);
        var option=new CheckBox{Content="車位更新成功時自動補上週一至週日的汽車週報",IsChecked=db.Value("weekly")==1,
            IsEnabled=!Showcase.Enabled,Margin=new(0,10,0,6)};
        option.Click+=(_,_)=>Safely(d=>{d.Put("weekly",option.IsChecked==true?"1":"0");WeeklyIfDue();});
        SheetBody.Children.Add(option);
        Line(National?"縣市使用率":"行政區使用率",true);
        void Row(AreaScore item)
        {
            var row=new DockPanel{Margin=new(0,4,10,4)};
            row.Children.Add(new TextBlock{Text=item.Name,Width=225,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=item.Name});
            var value=new TextBlock{Text=item.Count>0?$"{item.Label}　剩 {item.Free:N0} 格":item.Label,Width=164,TextAlignment=TextAlignment.Right};
            DockPanel.SetDock(value,Dock.Right);row.Children.Add(value);
            row.Children.Add(new ProgressBar{Value=item.Pressure??0,Height=9,BorderThickness=new(0),
                Foreground=(Brush)FindResource(item.Pressure>=90?"Amber":"Mint"),Background=(Brush)FindResource("Input")});
            SheetBody.Children.Add(row);
        }
        var zones=valid.GroupBy(l=>National?l.Region:l.Zone).Select(g=>AreaScore.Sum(g.Key,g,now)).OrderByDescending(a=>a.Pressure).ToList();
        foreach(var z in zones.Take(5))Row(z);
        Line("使用率最高場站",true);
        foreach(var s in valid.Select(x=>AreaScore.Sum(x.Name,[x],now)).OrderByDescending(a=>a.Pressure).ThenByDescending(a=>a.Capacity).Take(5))Row(s);
        if(zones.Count>5)
        {
            Line("其餘區域",true);
            foreach(var z in zones.Skip(5))Row(z);
        }
        Line("使用率反映當下車位占用情形，無法代表來客人次。");
    });
}
