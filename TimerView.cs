using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Parking;

public partial class MainWindow
{
    readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromSeconds(1)};
    Trip? active;
    bool sounded;
    DateTime month=new(Lot.Now.Year,Lot.Now.Month,1);

    void Tick()
    {
        if (!ready) return;
        CountDown();
        CheckCommute(Lot.Now);CheckAgenda(Lot.Now);
        if(pair!=null && DateTime.UtcNow>=pair.Expires)_=StopPair();
        var now=Lot.Now;
        var delta=active==null?TimeSpan.Zero:now-active.Start;
        if (delta<TimeSpan.Zero) delta=TimeSpan.Zero;
        Running.Visibility=Show(active!=null);
        Elapsed.Text=$"{(long)delta.TotalHours:00}:{delta.Minutes:00}:{delta.Seconds:00}";
        Running.Content=Elapsed.Text;
        Owed.Text=active==null?"尚未開始":"預估 "+Planner.Money(active.Calculate(now));
        WatchMeter(now);
        if (active==null || sounded || !active.Due(now)) return;
        sounded=true;
        System.Media.SystemSounds.Asterisk.Play();
        Notify($"{active.Name} 已達設定的 {active.Alarm} 分鐘，請確認停車時間。");
    }

    void ReadMonth()
    {
        if (store==null) { StartTrip.IsEnabled=EndTrip.IsEnabled=false; TripHint.Text="資料庫無法使用"; return; }
        try
        {
            var previous=active?.Id;
            active=store.Active();
            if (active?.Id!=previous) { sounded=false; Paid.Clear(); }
            TripSite.Text=active==null?current==null?"請先在總覽選擇停車場":current.Name+"　·　"+current.Kind:
                active.Name+"　·　"+active.Vehicle;
            StartTrip.IsEnabled=!Showcase.Enabled && current!=null && active==null;
            Alarm.IsEnabled=active==null;
            EndTrip.IsEnabled=Paid.IsEnabled=active!=null;
            if (active!=null) Alarm.Text=active.Alarm.ToString();
            TripHint.Text=active==null?"開始前設定 1 至 1440 分鐘。關閉程式會保留計時，提醒僅在執行時發出。":
                $"開始於 {active.Start:MM/dd HH:mm}，{active.Start.AddMinutes(active.Alarm):MM/dd HH:mm} 提醒。實付留白時僅記估算。";
            Period.Text=month.ToString("yyyy 年 MM 月");
            NextMonth.IsEnabled=month.AddMonths(1)<=Lot.Now;
            var records=store.ReadTrips(month);
            var selectedId=(Trips.SelectedItem as Trip)?.Id;
            Trips.ItemsSource=records;
            Trips.SelectedItem=records.Find(t=>t.Id==selectedId);
            ActiveNote.IsEnabled=active!=null;
            PastNote.IsEnabled=records.Count>0;
            NoTrips.Visibility=Show(records.Count==0);
            int unknown=records.Count(t=>t.Paid==null && t.Estimate==null);
            var unconfirmed=records.Where(t=>t.Paid==null && t.Estimate!=null).ToList();
            MonthTotals.Text=$"共 {records.Count} 次　實付 NT$ {records.Sum(t=>(long)(t.Paid??0)):N0}"+
                $"　僅估算 {unconfirmed.Count} 次 NT$ {unconfirmed.Sum(t=>(long)t.Estimate!.Value):N0}　待確認 {unknown} 次";
            var paid=records.Where(t=>t.Paid.HasValue).ToList();
            long total=paid.Sum(t=>(long)t.Paid!.Value);
            long before=month.Year==1 && month.Month==1?0:
                store.ReadTrips(month.AddMonths(-1)).Sum(t=>(long)(t.Paid??0));
            string average=paid.Count>0?$"NT$ {(double)total/paid.Count:N1}":"—";
            MonthStats.Text=$"累計 {(int)records.Sum(t=>(t.Stop!.Value-t.Start).TotalMinutes)} 分鐘　"+
                $"每次平均實付 {average}　上月已登記實付 NT$ {before:N0}　差額 {total-before:+#,0;-#,0;0} 元";
            Spending(records,total);
            Tick();
        }
        catch (Exception ex) { Tell("無法讀取停車紀錄　"+ex.Message); }
    }
    void BeginTrip(object sender,RoutedEventArgs e)
    {
        if (current==null || active!=null || store==null) return;
        if (!int.TryParse(Alarm.Text,out var m) || m is <1 or >1440)
        { TripHint.Text="請輸入 1 至 1440 分鐘"; return; }
        try { store.Begin(current,Lot.Now,m); }
        catch (Exception ex) { Tell("無法開始計時　"+ex.Message); }
        ReadMonth();
    }
    void FinishTrip(object sender,RoutedEventArgs e)
    {
        if (active==null || store==null) return;
        int? paid=null;
        if (Paid.Text.Trim().Length>0)
        {
            if (!int.TryParse(Paid.Text,out var n) || n<0) { TripHint.Text="實付請填非負整數或留空"; return; }
            paid=n;
        }
        try
        {
            var now=Lot.Now;
            if (!store.Finish(active,now,paid)) Tell("請確認電腦時間及計時狀態");
            month=new(now.Year,now.Month,1);
        }
        catch (Exception ex) { Tell("無法結束計時　"+ex.Message); }
        ReadMonth();
    }
    void ShiftMonth(object sender,RoutedEventArgs e)
    {
        int direction=int.Parse((string)((Button)sender).Tag);
        if (direction<0 && month.Year==1 && month.Month==1) return;
        month=month.AddMonths(direction);
        ReadMonth();
    }
}
