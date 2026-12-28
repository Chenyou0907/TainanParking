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


internal record TravelCost(decimal Km,decimal Consumption,decimal Price,decimal Parking,decimal Tolls,decimal Transit,int People)
{
    internal decimal Energy=>Km*Consumption*Price/100m;
    internal decimal Total=>Energy+Parking+Tolls+Transit;
    internal decimal Each=>Total/People;
    internal static TravelCost? Read(string[] form)
    {
        if(form.Length!=7)return null;
        var items=form.Select(s=>decimal.TryParse(s.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v)?v:-1).ToArray();
        if(items.Any(v=>v<0||v>1000000)||items[1]<=0||!int.TryParse(form[6],out var n)||n<1||n>100)return null;
        return new(items[0],items[1],items[2],items[3],items[4],items[5],n);
    }
}
public partial class MainWindow
{
    void Desk4(object sender,RoutedEventArgs e)=>Safely(db=>{
        OpenSheet("全程交通成本");
        var fleet=Ride.Read(db.Setting("garage"));
        var total=Line("輸入全程公里數與金額",true);
        var compare=Line("");
        var rides=new ComboBox{ItemsSource=fleet.Select(r=>r.ToString()).Append("手動輸入").ToArray(),SelectedIndex=0};
        SheetBody.Children.Add(rides);
        var car=fleet.FirstOrDefault();
        var km=Field("全程行駛公里（含回程）","",9);
        var use=Field("每百公里消耗（公升或度）",car?.Usage.ToString(CultureInfo.InvariantCulture)??"",8);
        var price=Field("每公升或每度單價（元）","",9);
        var parking=Field("停車費（元，可手動輸入）","",9);
        var tolls=Field("通行費合計（元）","0",9);
        var transfer=Field("轉乘費合計（全員，元）","0",9);
        var people=Field("分攤人數","1",3);
        var alt=Field("其他交通方案總價（元，可留空）","",9);
        var fields=new[]{km,use,price,parking,tolls,transfer,people};
        void Update()
        {
            var c=TravelCost.Read(fields.Select(x=>x.Text).ToArray());
            total.Text=c==null?"請填完各欄，無費用請輸入 0":$"全程 NT$ {c.Total:N2}　·　每人 {c.Each:N2} 元　·　油電費 {c.Energy:N2} 元";
            var selected=fleet.ElementAtOrDefault(rides.SelectedIndex);
            compare.Text=selected==null?"請確認消耗量與單價單位一致。":selected.Electric?"電車　以度數計算":"燃油車　以公升計算";
            if(c!=null&&alt.Text.Trim()!="")compare.Text+=decimal.TryParse(alt.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v)?
                $"　此方案比另一方案{(v>=c.Total?"省":"多花")} {Math.Abs(c.Total-v):N2} 元":"　請核對其他方案總價";
        }
        foreach(var f in fields.Append(alt))f.TextChanged+=(_,_)=>Update();
        rides.SelectionChanged+=(_,_)=>{use.Text=fleet.ElementAtOrDefault(rides.SelectedIndex)?.Usage.ToString(CultureInfo.InvariantCulture)??"";Update();};
        Update();
        var lot=current;
        var minutes=Field("選取場站停留分鐘（從現在起）","120",4);
        var state=Line(lot?.Name??"請先選擇停車場");
        ActionButton("以場站費率帶入停車費",(_,_)=>{
            var selected=fleet.ElementAtOrDefault(rides.SelectedIndex);
            if(lot==null||selected!=null&&Lot.Types.Keys.ElementAt(selected.Kind)!=lot.Vehicle||
                !int.TryParse(minutes.Text,out int m)||m is <1 or >1440){state.Text="請核對場站車種與停留時間。";return;}
            var at=Lot.Now;
            var fee=fares.GetValueOrDefault(lot.Key,FareTerms.Default).Bill(lot.Fee,lot.Vehicle,at,at.AddMinutes(m));
            parking.Text=fee?.ToString()??"";
            state.Text=lot.Name+"　"+(fee==null?"費率未知，請手填。":$"已帶入 {m} 分鐘試算。");
        });
        Line("油電單價與通行費須自行核對。停留時間或車種變更後請重新帶入停車費。");
    });
}
