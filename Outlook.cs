using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace Parking;


internal static class Outlook
{
    internal static (double Chance,int Days)? Chance(IEnumerable<(DateTime Time,int Free)> rows,DateTime eta)
    {
        var daily=rows.Where(x=>x.Time.Date<eta.Date&&Arrival.Weekend(x.Time)==Arrival.Weekend(eta)
            &&Math.Abs((x.Time.TimeOfDay-eta.TimeOfDay).TotalMinutes)<=30)
            .GroupBy(x=>x.Time.Date).Where(g=>g.Count()>=2)
            .Select(g=>g.Average(x=>x.Free>0?1d:0)).ToArray();
        return daily.Length>=3?(daily.Average(),daily.Length):null;
    }
    internal static Lot[] Alternatives(IEnumerable<Lot> available,Lot origin,DateTime now)=>
        Lot.Nearby(available.Where(x=>x.Vehicle==origin.Vehicle&&!x.Conflicting&&x.Distance(origin)<=3),origin,now).ToArray();
}
public partial class MainWindow
{
    string? watched;
    bool alertedFull;
    void CheckBackup(DateTime now)
    {
        if(watched==null)return;
        var item=feed.SelectMany(l=>Lot.Types.Keys.Select(l.As)).FirstOrDefault(l=>l?.Key==watched);
        if(item==null||!item.Fresh(now))return;
        if(item.Free>0){alertedFull=false;return;}
        if(alertedFull)return;
        alertedFull=true;
        var alt=Outlook.Alternatives(feed.Select(l=>l.As(item.Vehicle)).OfType<Lot>(),item,now).FirstOrDefault();
        Notify(item.Name+" 已滿　"+(alt==null?"三公里內沒有已確認的替代場":$"備案 {alt.Name}　剩 {alt.Free} 格"));
    }
    void Module6(object sender,RoutedEventArgs e)=>Safely(db=>{
        if(current is not Lot site){Notify("請先選一個停車場");return;}
        OpenSheet("抵達機率與備案");
        var now=Lot.Now;
        Line(site.Name+"　·　"+site.Kind+"　"+site.State(now),true);
        var data=db.MonthSamples(site.Key,now);
        var recent=data.Where(x=>x.Time>=now.AddHours(-1)).ToList();
        var duration=Field("預估車程（1 至 60 分鐘）","20",2);
        var decision=Line("",true);
        var risk=Line("");
        void Compute()
        {
            risk.Text="";
            if(!int.TryParse(duration.Text,out var n)||n is <1 or >60){decision.Text="請核對車程";return;}
            var eta=now.AddMinutes(n);
            var history=Outlook.Chance(data,eta);
            var predict=Planner.Predict(recent,site,now,[n]);
            decision.Text=$"{eta:HH:mm} 抵達　"+(predict==null?"近期樣本不足":$"預估剩 {predict[0]} 格")+"　"+
                (history is {} h?$"歷史有位率 {h.Chance:P0}（{h.Days} 天）":"歷史有位率樣本不足");
            var stats=Arrival.Profile(data);
            var peak=stats.Where(x=>x.Days>=3&&x.Weekend==Arrival.Weekend(eta)).OrderByDescending(x=>x.Full).ThenBy(x=>x.Mean).FirstOrDefault();
            var best=Arrival.Best(stats,eta);
            risk.Text=(peak==null?"熱門時段待累積":$"觀測最擁擠 {peak.Hour:00} 時　滿位率 {peak.Full:P0}")+"　"+
                (best==null?"無足夠時段比較":$"建議 {now.AddHours((best.Hour-eta.Hour+24)%24):MM/dd HH:mm} 出發");
        }
        duration.TextChanged+=(_,_)=>Compute();Compute();
        Line("近 30 天同為平日或週末、抵達時刻前後 30 分鐘，每天至少 2 筆、至少 3 天，先算每天比例再平均。不是預約成功率。");
        var watch=ActionButton(watched==site.Key?"停止本次監看":"監看此場滿位並提示備案",(b,_)=>{
            watched=watched==site.Key?null:site.Key;alertedFull=false;
            ((Button)b).Content=watched==null?"監看此場滿位並提示備案":"停止本次監看";
            CheckBackup(Lot.Now);
        });
        watch.IsEnabled=!Showcase.Enabled&&site.Located&&!site.StaticOnly;
        Line("只監看一場，需保持程式開啟、清單涵蓋該場且持續取得回報。");
        Line("三公里內的有效備案",true);
        var options=Outlook.Alternatives(lots,site,now);
        foreach(var alt in options)
            ActionButton($"{alt.Name}　{alt.Distance(site):0.00} km　剩 {alt.Free} 格",(_,_)=>{CloseSheet(this,e);FocusSite(alt.Code);});
        if(options.Length==0)Line("沒有可確認的替代場站。");
        ActionButton("查看歷史回測",ArrivalView);
    });
}
