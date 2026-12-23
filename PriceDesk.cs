using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace Parking;


internal record QuoteRow(Lot Site,double Km,int? Short,int? Planned,int? Long,FareTerms Terms)
{
    internal static QuoteRow[] Compare(IEnumerable<Lot> pool,Lot origin,DateTime start,int minutes,Dictionary<string,FareTerms> fares)
    {
        return pool.Where(l=>l.Located&&l.Vehicle==origin.Vehicle&&!l.Conflicting&&origin.Distance(l)<=3)
            .Select(l=>{
                var t=fares.GetValueOrDefault(l.Key,FareTerms.Default);
                int? Price(int n)=>t.Bill(l.Fee,l.Vehicle,start,start.AddMinutes(n));
                return new QuoteRow(l,l.Distance(origin),Price(60),Price(minutes),Price(480),t);
            }).OrderBy(r=>r.Planned??int.MaxValue).ThenBy(r=>r.Km).ToArray();
    }
}
public partial class MainWindow
{
    void Module3(object sender,RoutedEventArgs e)
    {
        var origin=current;
        if(origin?.Located!=true){Notify("請選擇有座標的停車場");return;}
        OpenSheet("省錢助手　·　附近 3 公里");
        Line(origin.Name+"　·　"+origin.Kind,true);
        var at=Field("入場日期與時間",Lot.Now.ToString("yyyy-MM-dd HH:mm"),16);
        var duration=Field("預計停留分鐘（1 至 1440）","180",4);
        var only=new CheckBox{Content="只比較目前有有效空位的場站",IsChecked=true,Margin=new(0,6,0,6)};
        SheetBody.Children.Add(only);
        var msg=Line("",true);
        var output=new StackPanel();
        void ShowPrices()
        {
            output.Children.Clear();
            if(!DateTime.TryParseExact(at.Text,"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var start)
                ||!int.TryParse(duration.Text,out var minutes)||minutes is <1 or >1440||start.Year>9998)
            {msg.Text="請核對時間及停留分鐘";return;}
            var now=Lot.Now;
            var items=QuoteRow.Compare(lots,origin,start,minutes,fares);
            var selected=items.Where(x=>only.IsChecked!=true||x.Site.Fresh(now)&&x.Site.Free>0).ToList();
            var valid=selected.Where(r=>r.Planned!=null).ToList();
            var source=items.FirstOrDefault(r=>r.Site.Key==origin.Key);
            msg.Text=$"可估 {valid.Count} 場　費率待確認 {selected.Count-valid.Count} 場";
            if(valid.Count>0&&source?.Planned is int n)msg.Text+=n>=valid[0].Planned?$"　比原場省 NT$ {n-valid[0].Planned}":"　原場估價較低，請先確認空位";
            foreach(var row in valid.Take(12))
            {
                var site=row.Site;
                var header=Line($"{site.Name}　{row.Km:0.00} km　{site.State(now)}　預計 {Planner.Money(row.Planned)}",true);
                string rule=row.Terms.Rate>0?$"自訂 {row.Terms.Unit} 分 {row.Terms.Rate} 元　每日上限 "+(row.Terms.Cap>0?row.Terms.Cap+" 元":"未設定"):site.Fee;
                var detail=Line($"1 小時 {Planner.Money(row.Short)}　8 小時 {Planner.Money(row.Long)}　·　{rule}");
                var open=ActionButton("查看場站",(_,_)=>{CloseSheet(this,e);FocusSite(site.Code);});
                foreach(var v in new FrameworkElement[]{header,detail,open}){SheetBody.Children.Remove(v);output.Children.Add(v);}
            }
        }
        ActionButton("重新計算",(_,_)=>ShowPrices());
        Line("按預計總價排列，跨日上限依午夜切分。僅套用可辨識費率與已設定的折抵，不推測複雜公告。");
        SheetBody.Children.Add(output);
        only.Click+=(_,_)=>ShowPrices();ShowPrices();
    }
}
