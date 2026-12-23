using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Parking;

public sealed partial class Store
{
    internal List<(DateTime Time,int Free)> MonthSamples(string code,DateTime now)
    {
        using var q=Command("SELECT stamp,free FROM observations WHERE code=$k AND stamp BETWEEN $a AND $b ORDER BY stamp");
        q.Parameters.AddWithValue("$k",code);
        q.Parameters.AddWithValue("$a",now.AddDays(-30).Ticks);
        q.Parameters.AddWithValue("$b",now.Ticks);
        using var reader=q.ExecuteReader();
        var rows=new List<(DateTime,int)>();
        while(reader.Read())rows.Add((new DateTime(reader.GetInt64(0)),reader.GetInt32(1)));
        return rows;
    }
}

internal record WindowStat(int Hour,bool Weekend,int Days,double Full,double Mean);
internal static class Arrival
{
    public static bool Weekend(DateTime date)=>date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
    public static WindowStat[] Profile(List<(DateTime Time,int Free)> data)=>data
        .GroupBy(p=>(p.Time.Hour,Day:p.Time.Date)).Where(g=>g.Count()>=2)
        .Select(g=>new {g.Key.Hour,Weekend=Weekend(g.Key.Day),Full=g.Average(p=>p.Free==0?1d:0),Mean=g.Average(p=>p.Free)})
        .GroupBy(g=>(g.Hour,g.Weekend))
        .Select(g=>new WindowStat(g.Key.Hour,g.Key.Weekend,g.Count(),g.Average(x=>x.Full),g.Average(x=>x.Mean)))
        .ToArray();
    public static WindowStat? Best(WindowStat[] stats,DateTime eta)
    {
        var hours=Enumerable.Range(0,4).Select(i=>eta.AddHours(i));
        var choices=hours.Select(dt=>stats.FirstOrDefault(s=>s.Hour==dt.Hour && s.Weekend==Weekend(dt) && s.Days>=3))
            .OfType<WindowStat>().ToArray();
        return choices.Length<2?null:choices.OrderBy(x=>x.Full).ThenByDescending(x=>x.Mean).First();
    }
}

public partial class MainWindow
{
    void ArrivalView(object sender,RoutedEventArgs e)=>Safely(db=>{
        if(current==null){Tell("請先選取停車場");return;}
        var lot=current;
        OpenSheet("抵達預測");
        Line(lot.Name+"　·　"+lot.Kind,true);
        var minutes=Field("預計幾分鐘後抵達（1–60）","20",2);
        var forecast=Line("",true);
        var audit=Line("");
        var depart=Line("");
        var profile=Arrival.Profile(db.MonthSamples(lot.Key,Lot.Now));
        void Update()
        {
            forecast.Text=audit.Text=depart.Text="";
            if(!int.TryParse(minutes.Text,out var n)||n is <1 or >60){forecast.Text="請輸入 1 到 60 的整數";return;}
            var now=Lot.Now;
            var eta=now.AddMinutes(n);
            var data=db.History(lot.Key,now).Where(x=>x.Time<=now).ToList();
            var guess=Planner.Predict(data,lot,now,[n]);
            var err=Analysis.Errors(data,lot,n,now);
            forecast.Text=$"{eta:HH:mm} 抵達　"+(guess==null?"近期有效樣本不足":$"推估剩 {guess[0]} 格　·　風險 {Analysis.Risk(guess,lot.Total,0)}");
            audit.Text=err.Count==0?"近 24 小時無可核對的預測。":
                $"近 24 小時回測 {err.Count} 筆　平均誤差 {err.Average():0.0} 格　±2 格內 {err.Average(x=>x<=2?1d:0):P0}";
            audit.Text+=err.Count<10?"　回測少於 10 筆，可信度待確認。":"　歷史誤差僅供參考。";
            var best=Arrival.Best(profile,eta);
            depart.Text=best==null?"可比較的時段不足，暫不建議出發時間。":
                $"建議 {now.AddHours((best.Hour-eta.Hour+24)%24):MM/dd HH:mm} 出發　·　抵達時段平均剩 {best.Mean:0.0} 格（{best.Days} 天）";
        }
        minutes.TextChanged+=(_,_)=>Safely(_=>Update());
        Update();
        Line("近 30 天各時段滿位比例",true);
        Line("每個時段每日需兩筆以上回報，至少三天才顯示平均。週末指週六日，未區分國定假日。出發建議比較當下到三小時後的整點間隔。");
        if(profile.Length==0){Line("尚無符合要求的時段資料");return;}
        foreach(var hour in profile.Select(s=>s.Hour).Distinct().Order())
        {
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(0,5,0,4)};
            row.Children.Add(new TextBlock{Text=$"{hour:00} 時",Width=63});
            foreach(bool end in new[]{false,true})
            {
                var stat=profile.FirstOrDefault(x=>x.Hour==hour && x.Weekend==end);
                var label=end?"週末":"平日";
                row.Children.Add(new TextBlock{Text=label+(stat?.Days>=3?$" {stat.Full:P0}":" —"),Width=76});
                row.Children.Add(new ProgressBar{Width=160,Height=10,Margin=new(0,0,28,0),BorderThickness=new(0),
                    Background=(Brush)FindResource("Input"),Foreground=(Brush)FindResource(end?"Amber":"Mint"),
                    Maximum=1,Value=stat?.Days>=3?stat.Full:0,
                    ToolTip=stat==null?"無觀測":$"{stat.Days} 天，平均剩 {stat.Mean:0.0} 格"});
            }
            SheetBody.Children.Add(row);
        }
    });
}
