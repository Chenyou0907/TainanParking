using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace Parking;


internal record Commute(bool Home,bool Remind,string Time,string Label)
{
    internal static Commute Read(string? value)
    {
        try{return JsonSerializer.Deserialize<Commute>(value??"")??Default;}catch{return Default;}
    }
    static Commute Default=>new(false,false,"08:00","");
    internal bool Due(DateTime now,string? done)=>Remind&&now.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
        &&now.ToString("HH:mm")==Time&&done!=now.ToString("yyyyMMdd");
}
public partial class MainWindow
{
    Commute commute=Commute.Read(null);
    string? lastCommute;
    void CheckCommute(DateTime now)
    {
        if(Showcase.Enabled||!commute.Due(now,lastCommute))return;
        lastCommute=now.ToString("yyyyMMdd");
        Safely(db=>db.Put("lastCommute",lastCommute));
        Notify("通勤提醒　"+commute.Label+"　出發前請核對停車空位及路況");
        System.Media.SystemSounds.Asterisk.Play();
    }
    void Module7(object sender,RoutedEventArgs e)=>Safely(db=>{
        OpenSheet("我的通勤儀表板");
        var now=Lot.Now;
        var trips=db.ReadTrips(now).Where(x=>x.Stop!=null).ToArray();
        var paid=trips.Where(x=>x.Paid!=null).ToArray();
        var total=paid.Sum(x=>(long)x.Paid!.Value);
        var cap=db.Value(MonthKey(now));
        Line($"{now:yyyy 年 MM 月}　實付 NT$ {total:N0}　·　已填金額 {paid.Length} / {trips.Length} 筆",true);
        if(cap>0)
        {
            SheetBody.Children.Add(new ProgressBar{Maximum=cap,Value=Math.Min(cap,total),Height=9});
            Line(total>cap?$"超出預算 NT$ {total-cap:N0}":$"尚餘 NT$ {cap-total:N0}");
        }
        var home=new CheckBox{Content="啟動時開啟個人儀表板",IsChecked=commute.Home};
        SheetBody.Children.Add(home);
        var budget=Field("本月預算（0 不限）",cap.ToString(),8);
        var enabled=new CheckBox{Content="週一至週五提醒出發（需保持程式開啟）",IsChecked=commute.Remind};
        SheetBody.Children.Add(enabled);
        var time=Field("提醒時間 HH:mm",commute.Time,5);
        var label=Field("通勤地點或提示文字",commute.Label,36);
        var msg=Line("");
        ActionButton("儲存設定",(_,_)=>Safely(s=>{
            if(!DateTime.TryParseExact(time.Text,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out _)||
                !int.TryParse(budget.Text,out var value)||value<0){msg.Text="請核對時間與預算";return;}
            var nextSettings=new Commute(home.IsChecked==true,enabled.IsChecked==true,time.Text,label.Text.Trim());
            s.Put("commute",JsonSerializer.Serialize(nextSettings));s.Put(MonthKey(now),value.ToString());commute=nextSettings;
            budgetKey=null;Module7(this,e);Notify("設定已儲存在本機");
        }));
        Line("找車與常用地點",true);
        if(active!=null)
        {
            var note=db.Note(active.Id);
            Line(active.Name+"　"+note.Level+"　"+note.Area+"　"+note.Space);
            ActionButton("查看樓層、車格與照片",(_,_)=>{CloseSheet(this,e);EditCar(ActiveNote,e);});
            var parking=Meter.Read(active);
            if(parking.Lat is double y&&parking.Lon is double x)
                ActionButton("步行回停車場",(_,_)=>Open(FormattableString.Invariant($"https://www.google.com/maps/dir/?api=1&destination={y},{x}&travelmode=walking")));
        }
        else Line("目前沒有計時中的車輛。開始計時即可儲存樓層、車格與照片。");
        ActionButton("查看消費分析與計時",(_,_)=>{CloseSheet(this,e);TripsTab.IsChecked=true;});
        if(current is {Located:true} l)ActionButton("將目前場站加入常用地點",(_,_)=>Safely(s=>{
            s.SavePlace(new(l.Name,l.Lat!.Value,l.Lon!.Value));Module7(this,e);
        }));
        foreach(var p in db.Places().Take(10))
            ActionButton(p.Name,(_,_)=>{CloseSheet(this,e);SetPlace(new(p.Name,p.Latitude,p.Longitude));});
    });
}
