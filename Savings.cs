using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Parking;

public sealed record FareTerms(int Unit,int Rate,int Cap,int Gift,int Credit,int Lead)
{
    public static readonly FareTerms Default=new(60,0,0,0,0,5);
    public int? Bill(string fee,string kind,DateTime start,DateTime end)
    {
        if(end<start)return null;
        var after=start.AddMinutes(Gift);
        if (end<=after && Gift>0)return 0;
        if(Rate>0)
        {
            fee=(Unit==30?"每半小時":"每小時")+Rate+"元"+(Cap==0?"":$"每日上限{Cap}元");
            kind="car";
        }
        var cost=Planner.Price(fee,kind,after,end);
        return cost.HasValue?Math.Max(0,cost.Value-Credit):null;
    }
}
public record Meter(string Fee,FareTerms Terms,string Key,double? Lat,double? Lon)
{
    public const string Prefix="@meter:";
    public static Meter Read(Trip trip)
    {
        if(trip.Fee.StartsWith(Prefix))
            return JsonSerializer.Deserialize<Meter>(trip.Fee[Prefix.Length..])!;
        return new(trip.Fee,FareTerms.Default,"",null,null);
    }
    public string Pack()=>Prefix+JsonSerializer.Serialize(this);
    public DateTime? Next(Trip trip,DateTime now)
    {
        int? Cost(DateTime t)=>Terms.Bill(Fee,trip.Kind,trip.Start,t);
        var amount=Cost(now);
        if(amount==null)return null;
        var start=trip.Start.AddMinutes(Terms.Gift);
        var end=now.AddHours(24);
        var cursor=now;
        for(int i=0;i<53;i++)
        {
            var basis=cursor.Date>start.Date && (Terms.Rate>0?Terms.Cap>0:Fee.Contains("日"))?cursor.Date:start;
            var candidate=cursor<=basis?basis:basis.AddMinutes(30*Math.Ceiling((cursor-basis).TotalMinutes/30));
            if(candidate>cursor.Date.AddDays(1)) candidate=cursor.Date.AddDays(1);
            if(candidate>end)break;
            if(Cost(candidate.AddMilliseconds(1))>amount)return candidate;
            cursor=candidate.AddSeconds(1);
        }
        return null;
    }
}

public sealed partial class Store
{
    public string? Setting(string key)
    {
        using var cmd=Command("SELECT value FROM settings WHERE id=$id");
        cmd.Parameters.AddWithValue("$id",key);
        return cmd.ExecuteScalar() as string;
    }
    public Dictionary<string,FareTerms> Fares()
    {
        using var cmd=Command("SELECT id,value FROM settings WHERE id LIKE 'fare:%'");
        using var r=cmd.ExecuteReader();
        var list=new Dictionary<string,FareTerms>();
        while(r.Read())list[r.GetString(0)[5..]]=JsonSerializer.Deserialize<FareTerms>(r.GetString(1))!;
        return list;
    }
    public void SetFare(string key,FareTerms terms)=>Put("fare:"+key,JsonSerializer.Serialize(terms));
    public void Revise(Trip trip,Meter meter)
    {
        using var cmd=Command("UPDATE trips SET fee=$fee WHERE id=$id AND stop IS NULL");
        cmd.Parameters.AddWithValue("$fee",meter.Pack());
        cmd.Parameters.AddWithValue("$id",trip.Id);
        if(cmd.ExecuteNonQuery()!=1)throw new InvalidOperationException("這筆停車已結束");
    }
}

public partial class MainWindow
{
    Dictionary<string,FareTerms> fares=[];
    string? advised;
    DateTime? nextCharge;
    Trip? timed;
    void WatchMeter(DateTime now)
    {
        if(active==null){timed=null;Jump.Text="開始前可設定費率、折抵與跳表提醒";return;}
        var meter=Meter.Read(active);
        if(timed!=active || nextCharge<now)
        {
            timed=active;
            nextCharge=meter.Next(active,now);
        }
        if(nextCharge is not DateTime time)
        {
            Jump.Text=active.Calculate(now)==null?"費率待確認，請輸入自訂費率":"未來 24 小時未算出加價點";
            return;
        }
        var cost=active.Calculate(time.AddSeconds(1));
        Jump.Text=$"建議 {time:HH:mm:ss} 前離場 · 還有 {(time-now):hh\\:mm\\:ss} · 下次 {Planner.Money(cost)}";
        string id=active.Id+"-"+time.Ticks;
        if(meter.Terms.Lead>0 && time>now && time<=now.AddMinutes(meter.Terms.Lead) && advised!=id)
        {
            advised=id;
            System.Media.SystemSounds.Asterisk.Play();
            Notify("即將跳表　"+Jump.Text);
        }
    }
    void OpenSheet(string title)
    {
        SheetTitle.Text=title;
        SheetBody.Children.Clear();
        SheetScroll.ScrollToTop();
        Sheet.Visibility=Visibility.Visible;
        Sidebar.IsEnabled=false;
    }
    void CloseSheet(object sender,RoutedEventArgs e)
    {
        Sheet.Visibility=Visibility.Collapsed;
        Sidebar.IsEnabled=!folded;
    }
    TextBlock Line(string value,bool bold=false)
    {
        var line=new TextBlock {Text=value,TextWrapping=TextWrapping.Wrap,Margin=new(0,6,0,6),
            FontWeight=bold?FontWeights.Bold:FontWeights.Normal,FontSize=bold?16:14};
        line.SetResourceReference(TextBlock.ForegroundProperty,bold?"Mint":"Ink");
        SheetBody.Children.Add(line);
        return line;
    }
    Button ActionButton(string label,RoutedEventHandler handler)
    {
        var button=new Button {Content=label,Margin=new(0,8,0,6),HorizontalAlignment=HorizontalAlignment.Left};
        button.Click+=handler;
        SheetBody.Children.Add(button);
        return button;
    }
    TextBox Field(string label,string value,int length=6)
    {
        var row=new DockPanel{Margin=new(0,5,0,5)};
        var box=new TextBox{Text=value,Width=155,MaxLength=length};
        DockPanel.SetDock(box,Dock.Right);
        row.Children.Add(box);
        row.Children.Add(new TextBlock{Text=label,TextWrapping=TextWrapping.Wrap});
        SheetBody.Children.Add(row);
        return box;
    }
    void FareDialog(object sender,RoutedEventArgs e)
    {
        var running=active;
        var site=current;
        if(site==null && running==null){Tell("請先選場");return;}
        var meter=running!=null?Meter.Read(running):new Meter(site!.Fee,fares.GetValueOrDefault(site.Key,FareTerms.Default),site.Key,site.Lat,site.Lon);
        OpenSheet("停車費率與折抵");
        Line(running?.Name??site!.Name,true);
        Line("市府費率　"+(meter.Fee.Length==0?"未提供":meter.Fee));
        var terms=meter.Terms;
        var boxes=new[]{
            Field("計費單位（30 或 60 分鐘）",terms.Unit.ToString()),
            Field("每單位金額（0 沿用市府費率）",terms.Rate.ToString()),
            Field("自訂每日上限（0 不限）",terms.Cap.ToString()),
            Field("折抵分鐘（先扣除）",terms.Gift.ToString()),
            Field("折抵金額（再扣除）",terms.Credit.ToString()),
            Field("跳表前幾分鐘通知（0 關閉）",terms.Lead.ToString())
        };
        Line("試算以午夜重計日上限，請依現場規則確認。儲存後套用本場及車種，折抵會保留至下次修改。");
        var tip=Line("",true);
        ActionButton("儲存並套用",(_,_)=>Safely(db=>{
            int[] values=boxes.Select(b=>int.TryParse(b.Text,out int i)?i:-1).ToArray();
            if(values.Any(i=>i<0)||values[0] is not (30 or 60)||values[1]>9999||values[2]>99999||
                values[3]>1440||values[5]>60)
            {tip.Text="請核對單位與非負整數。單價最多 9999，上限 99999，折抵最多一天，提醒最多 60 分。";return;}
            var f=new FareTerms(values[0],values[1],values[2],values[3],values[4],values[5]);
            if(running!=null)db.Revise(running,meter with{Terms=f});
            if(meter.Key!=""){db.SetFare(meter.Key,f);fares[meter.Key]=f;}
            CloseSheet(this,e);ReadMonth();Notify("已更新停車試算");
        }));
    }
    void Annual(object sender,RoutedEventArgs e)=>Safely(db=>{
        OpenSheet($"{month.Year} 年停車支出");
        var year=Enumerable.Range(1,12).Select(i=>db.ReadTrips(new DateTime(month.Year,i,1))).ToList();
        var sums=year.Select(rows=>rows.Sum(t=>(long)(t.Paid??0))).ToList();
        Line($"年度實付 NT$ {sums.Sum():N0}　共 {year.Sum(t=>t.Count)} 次",true);
        Line("依離場月份歸類，每月長條以最高月為基準。僅計登記實付，未填金額不計入。");
        for(int i=0;i<12;i++)
        {
            var row=new DockPanel{Margin=new(0,4,8,4)};
            row.Children.Add(new TextBlock {Text=$"{i+1:00} 月",Width=60});
            var total=new TextBlock {Text=$"NT$ {sums[i]:N0}",TextAlignment=TextAlignment.Right,Width=120};
            DockPanel.SetDock(total,Dock.Right);row.Children.Add(total);
            row.Children.Add(new ProgressBar {Height=10,Value=100d*sums[i]/Math.Max(1,sums.Max()),BorderThickness=new Thickness(0),
                Background=(Brush)FindResource("Input"),Foreground=(Brush)FindResource("Mint")});
            SheetBody.Children.Add(row);
        }
        Line("最常停放",true);
        foreach(var g in year.SelectMany(x=>x).GroupBy(t=>t.Name).OrderByDescending(g=>g.Count()).Take(5))
            Line($"{g.Key}　{g.Count()} 次　已付 NT$ {g.Sum(t=>(long)(t.Paid??0)):N0}");
    });
}
