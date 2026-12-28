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


internal record AgendaEvent(string Id,string Title,DateTime When,bool Payment,bool Done=false)
{
    public static List<AgendaEvent> Read(string? json)=>JsonSerializer.Deserialize<List<AgendaEvent>>(json??"[]")??throw new InvalidDataException();
    public string Label=>(Payment?"繳費":"出發")+"　"+Title;
    public bool Due(DateTime now)=>!Done&&When<=now;
    public static string Calendar(IEnumerable<AgendaEvent> items,DateTime utc)
    {
        var rows=new List<string>{"BEGIN:VCALENDAR","VERSION:2.0","PRODID:-//TainanParking//Travel//ZH-TW"};
        string Stamp(DateTime time)=>time.ToString("yyyyMMdd'T'HHmmss'Z'",CultureInfo.InvariantCulture);
        foreach(var evt in items)
        {
            string title=evt.Label.Replace("\\","\\\\").Replace("\r","").Replace("\n","\\n").Replace(",","\\,").Replace(";","\\;");
            var folded=new List<string>();string summary="SUMMARY:";
            foreach(var ch in title.EnumerateRunes())
            {
                if(Encoding.UTF8.GetByteCount(summary)+ch.Utf8SequenceLength>75){folded.Add(summary);summary=" ";}
                summary+=ch.ToString();
            }
            rows.AddRange(["BEGIN:VEVENT","UID:"+Guid.ParseExact(evt.Id,"N").ToString("N")+"@TainanParking",
                "DTSTAMP:"+Stamp(utc),"DTSTART:"+Stamp(evt.When.AddHours(-8)),"DTEND:"+Stamp(evt.When.AddHours(-8).AddMinutes(10))]);
            rows.AddRange(folded);rows.Add(summary);
            rows.AddRange(["BEGIN:VALARM","TRIGGER:PT0M","ACTION:DISPLAY","DESCRIPTION:Travel reminder","END:VALARM","END:VEVENT"]);
        }
        rows.Add("END:VCALENDAR");
        return string.Join("\r\n",rows)+"\r\n";
    }
}
public partial class MainWindow
{
    List<AgendaEvent> agenda=[];
    bool agendaReady,wetAlerts;
    DateTime lastWet;
    void LoadAgenda(Store s)
    {
        try{agenda=AgendaEvent.Read(s.Setting("agenda"));if(agenda.Any(x=>x==null||string.IsNullOrWhiteSpace(x.Title)||!Guid.TryParseExact(x.Id,"N",out _)||x.When.Year<2000))return;wetAlerts=s.Value("rainAlert")==1;agendaReady=true;}
        catch{agendaReady=false;}
    }
    void CheckAgenda(DateTime now)
    {
        if(!agendaReady||Showcase.Enabled)return;
        var due=agenda.Where(x=>x.Due(now)).ToArray();
        if(due.Length>0)
        {
            agenda=agenda.Select(x=>x.Due(now)?x with{Done=true}:x).ToList();
            Safely(db=>db.Put("agenda",JsonSerializer.Serialize(agenda)));
            foreach(var item in due)Notify($"{item.When:MM/dd HH:mm}　{item.Label}");
            System.Media.SystemSounds.Asterisk.Play();
        }
        if(wetAlerts&&weather is {Rain:>0} w&&w.Recent(now)&&now-lastWet>=TimeSpan.FromHours(1))
        {
            lastWet=now;Notify($"區域參考點 {w.Time:HH:mm} 有降水，請注意路況。");
        }
    }
    void Desk8(object sender,RoutedEventArgs e)
    {
        OpenSheet("出行提醒與行事曆");
        if(!agendaReady||Showcase.Enabled){Line("目前無法儲存提醒。");return;}
        var title=Line("待提醒 "+agenda.Count(x=>!x.Done)+" 筆　·　程式開啟時提醒，逾時於下次啟動補發。",true);
        var type=new ComboBox{ItemsSource=new[]{"出發提醒","停車費繳款提醒"},SelectedIndex=0};
        SheetBody.Children.Add(type);
        var name=Field("行程名稱","",40);
        var when=Field("臺灣時間 yyyy-MM-dd HH:mm",(lastJourney?.Leave??Lot.Now.AddHours(1)).ToString("yyyy-MM-dd HH:mm"),16);
        if(lastJourney!=null)Line("已帶入最近一筆試算的出發時間。");
        var rain=new CheckBox{Content="區域參考點有新近降水時提醒（每次執行每小時最多一次）",Margin=new(0,6,0,6),IsChecked=wetAlerts};
        rain.Click+=(_,_)=>Safely(db=>{db.Put("rainAlert",rain.IsChecked==true?"1":"0");wetAlerts=rain.IsChecked==true;});
        SheetBody.Children.Add(rain);
        void Save(List<AgendaEvent> next)=>Safely(s=>{s.Put("agenda",JsonSerializer.Serialize(next));agenda=next;Desk8(this,e);});
        ActionButton("新增提醒",(_,_)=>{
            if(name.Text.Trim()==""||!DateTime.TryParseExact(when.Text,"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var time)||time<=Lot.Now)
            {title.Text="請填寫名稱與未來日期時間。";return;}
            Save(agenda.Append(new AgendaEvent(Guid.NewGuid().ToString("N"),name.Text.Trim(),time,type.SelectedIndex==1)).OrderBy(x=>x.When).ToList());
        });
        ActionButton("匯出待提醒行程（.ics）",(_,_)=>{
            var events=agenda.Where(x=>!x.Done).ToArray();
            var dlg=new Microsoft.Win32.SaveFileDialog{FileName="出行提醒.ics",Filter="行事曆檔案|*.ics",DefaultExt=".ics"};
            if(events.Length==0||dlg.ShowDialog(this)!=true)return;
            try{File.WriteAllText(dlg.FileName,AgendaEvent.Calendar(events,DateTime.UtcNow),new UTF8Encoding(false));title.Text=$"已輸出 {events.Length} 筆，請匯入個人行事曆。";}
            catch{title.Text="未完成匯出，請檢查檔案位置。";}
        }).IsEnabled=agenda.Any(x=>!x.Done);
        Line("降水資訊採區域代表點，並非災害警報。繳費日期需自行輸入，不代繳。點下列提醒可移除。");
        foreach(var item in agenda)
            ActionButton($"{(item.Done?"已提醒":"待提醒")}　{item.When:yyyy/MM/dd HH:mm}　{item.Label}　×",(_,_)=>Save(agenda.Where(x=>x!=item).ToList()));
    }
}
