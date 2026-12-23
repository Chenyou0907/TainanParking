using System.Windows;
using System.Windows.Controls;

namespace Parking;

public sealed partial class Store
{
    public Dictionary<string,(DateTime Time,int Free)> At(DateTime when)
    {
        using var q=Command("""
            SELECT code,MAX(stamp),free FROM observations
            WHERE stamp BETWEEN $from AND $to GROUP BY code
            """);
        q.Parameters.AddWithValue("$from",when.AddMinutes(-30).Ticks);
        q.Parameters.AddWithValue("$to",when.Ticks);
        using var r=q.ExecuteReader();
        var result=new Dictionary<string,(DateTime,int)>();
        while(r.Read())result[r.GetString(0)]=(new DateTime(r.GetInt64(1)),r.GetInt32(2));
        return result;
    }
    public string Best(string key,DateTime now)
    {
        using var cmd=Command("""
            SELECT stamp / 36000000000, AVG(free) FROM observations
            WHERE code=$key AND stamp BETWEEN $since AND $now
            GROUP BY stamp / 36000000000 HAVING COUNT(*)>=2
            """);
        cmd.Parameters.AddWithValue("$key",key);
        cmd.Parameters.AddWithValue("$since",now.AddDays(-30).Ticks);
        cmd.Parameters.AddWithValue("$now",now.Ticks);
        using var r=cmd.ExecuteReader();
        var rows=new List<(int Hour,double Mean)>();
        while(r.Read()) rows.Add(((int)(r.GetInt64(0)%24),r.GetDouble(1)));
        var ranked=rows.GroupBy(x=>x.Hour).Where(g=>g.Count()>=3)
            .OrderByDescending(g=>g.Average(i=>i.Mean)).ToArray();
        if(ranked.Length<2)return "時段比較需至少兩個時段各有 3 天紀錄";
        var best=ranked[0];
        return $"近 30 天平均空位最多　{best.Key:00} 時 · {best.Average(i=>i.Mean):0.0} 格（{best.Count()} 天）";
    }
}
internal static class Analysis
{
    public static string Risk(int[]? values,int? total,int index)
    {
        if(values==null || total is not >0)return "樣本不足";
        int free=values[index];
        return free==0?"高 · 預估已滿":free<=5 || free<=total*.1?"中 · 空位偏少":"低 · 空位充足";
    }

    // Rolling validation, using only the data available up to each historical cutoff.
    public static List<int> Errors(List<(DateTime Time,int Free)> samples,Lot lot,int minutes,DateTime now)
    {
        var errors=new List<int>();
        for(int i=3;i<samples.Count;i++)
        {
            var start=samples[i];
            var due=start.Time.AddMinutes(minutes);
            if (due>now)break;
            var actual=samples.Skip(i+1).FirstOrDefault(s=>s.Time>=due);
            if (actual.Time<due || actual.Time>due.AddMinutes(5) || actual.Time>now) continue;
            var past=lot with{Free=start.Free,Updated=start.Time};
            var prediction=Planner.Predict(samples.Take(i+1).ToList(),past,start.Time);
            if(prediction!=null)errors.Add(Math.Abs(actual.Free-prediction[minutes==15?0:minutes==30?1:2]));
        }
        return errors;
    }
}

public partial class MainWindow
{
    Dictionary<string,Walk> routes=[];
    string? routedGoal;
    HashSet<string> queried=[];
    HashSet<string> compare=[];
    bool comparing;
    string GoalKey(Lot origin)=>$"{origin.Lat}|{origin.Lon}|{Vehicle}";
    void ShowAnalysis(List<(DateTime Time,int Free)> samples,int[]? future,DateTime now)
    {
        RiskText.Text=TimeAdvice.Text=ErrorText.Text="";
        if (current==null || store==null)return;
        int i=Math.Max(0,Horizon.SelectedIndex);
        RiskText.Text="滿位風險　"+Analysis.Risk(future,current.Total,i);
        var errors=Analysis.Errors(samples,current,new[]{15,30,60}[i],now);
        ErrorText.Text=errors.Count==0?"尚無可核對的預測與後續回報":
            $"24 小時回測 {errors.Count} 筆 · 平均誤差 {errors.Average():0.0} 格 · ±2 格內 {(double)errors.Count(x=>x<=2)/errors.Count:P0}";
        try { TimeAdvice.Text=store.Best(current.Key,now); } catch {TimeAdvice.Text="暫無時段資料";}
    }
    void UpdateHorizon(object sender,RoutedEventArgs e){if(ready && ChartTab.IsChecked==true) ShowView();}
    DateTime? replay;
    readonly System.Windows.Threading.DispatcherTimer scrub=new(){Interval=TimeSpan.FromMilliseconds(135)};
    List<Lot> pastLots=[];
    void Scrubbed(object sender,RoutedEventArgs e)
    {
        if(!ready || MapTab.IsChecked!=true)return;
        scrub.Stop();
        scrub.Start();
    }
    void LiveMap(object sender,RoutedEventArgs e){StopPlayback();Timeline.Value=0;}
    void ReadReplay()
    {
        scrub.Stop();
        replay=Timeline.Value==0 || MapTab.IsChecked!=true ? null : Lot.Now.AddMinutes(-Timeline.Value);
        ReplayLabel.Text=replay==null?(Showcase.Enabled?"歷史快照":"即時地圖"):$"回看 {replay:MM/dd HH:mm}";
        pastLots.Clear();
        if (replay is not DateTime when)return;
        try
        {
            var byKey=store?.At(when);
            if(byKey!=null)
            foreach(var lot in visible)
            {
                if(!byKey.TryGetValue(lot.Key,out var item))continue;
                var sample=lot with {Updated=item.Time,Free=item.Free};
                if(sample.Fresh(when))pastLots.Add(sample);
            }
        }
        catch {pastLots.Clear();}
        ReplayLabel.Text+=$" · {pastLots.Count} 場";
    }
    void CompareNow(object sender,RoutedEventArgs e)
    {
        if(!comparing)
        {
            var picked=Choices.SelectedItems.Cast<Choice>().Select(c=>c.Site.Key).ToHashSet();
            if(picked.Count is <2 or >5){Tell("按住 Ctrl 點選 2 至 5 場後再比較");return;}
            compare=picked;
        }
        comparing=!comparing;
        Compare.Content=comparing?"全部結果":"比較選取";
        Plan();
    }

    async void MeasureWalks(object sender,RoutedEventArgs e)
    {
        if ((Target??current) is not {Located:true} origin) return;
        var targets=candidates.OrderBy(c=>c.Distance).Take(20).Select(c=>c.Site).ToArray();
        if(targets.Length==0){Tell("目前沒有可查詢的場站");return;}
        RouteBatch.IsEnabled=false;
        RouteHint.Text="正在計算步行路網…";
        var id=GoalKey(origin);
        try
        {
            var paths=await Geo.Walking(targets,origin);
            if (!ready || (Target??current) is not Lot dest || GoalKey(dest)!=id)return;
            routes=paths;
            queried=targets.Select(x=>x.Code).ToHashSet();
            routedGoal=id;
            Plan();
        }
        catch {RouteHint.Text="步行服務暫時無法使用，請稍後再試。";}
        finally {RouteBatch.IsEnabled=true;}
    }
    List<Choice> candidates=[];
    static bool Limit(TextBox box,out int value)
    {
        value=int.MaxValue;
        return string.IsNullOrWhiteSpace(box.Text) || int.TryParse(box.Text,out value) && value>=0;
    }
}
