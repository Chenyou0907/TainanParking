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


internal record Ride(string Name,int Kind,int Height,int Width,bool Electric,decimal Usage,string Plug)
{
    public override string ToString()=>Name+"　·　"+Lot.Types.Values.ElementAt(Kind);
    public static List<Ride> Read(string? json)
    {
        var list=JsonSerializer.Deserialize<List<Ride>>(json??"[]")??throw new InvalidDataException();
        if(list.Any(r=>r==null||!r.Valid))throw new InvalidDataException();
        return list;
    }
    public bool Valid=>!string.IsNullOrWhiteSpace(Name)&&Kind>=0&&Kind<Lot.Types.Count&&Height is >0 and <=800&&Width is >0 and <=500&&Usage is >0 and <=500;
    public string Fits(int ceiling,int bay)=>ceiling<=0||bay<=0?"尚缺場站尺寸":Height>=ceiling||Width>=bay?"高度或寬度達到限制，勿進入":"尺寸低於填入上限，請再確認後視鏡及現場淨空";
}
public partial class MainWindow
{
    void Desk3(object sender,RoutedEventArgs e)=>Safely(db=>{
        var cars=Ride.Read(db.Setting("garage"));
        OpenSheet("個人車庫");
        var title=Line("本機共 "+cars.Count+" 輛　·　儲存後設為常用車",true);
        var saved=new ComboBox{ItemsSource=cars.Select(x=>x.ToString()).Append("＋ 新增車輛").ToArray(),SelectedIndex=0};
        SheetBody.Children.Add(saved);
        var name=Field("暱稱（勿填車牌）","",30);
        var kind=new ComboBox{ItemsSource=Lot.Types.Values,SelectedIndex=VehicleBox.SelectedIndex};SheetBody.Children.Add(kind);
        var height=Field("實際車高（公分，含車頂行李架）","",3);
        var width=Field("實際車寬（公分，含後視鏡）","",3);
        var electric=new CheckBox{Content="電動車",Margin=new(0,6,0,4)};SheetBody.Children.Add(electric);
        var usage=Field("每百公里消耗（燃油公升或用電度數）","",8);
        var plug=Field("充電接頭規格","",25);
        Ride? Form()
        {
            if(!int.TryParse(height.Text,out int h)||!int.TryParse(width.Text,out int w)||
                !decimal.TryParse(usage.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var u))return null;
            var r=new Ride(name.Text.Trim(),kind.SelectedIndex,h,w,electric.IsChecked==true,u,electric.IsChecked==true?plug.Text.Trim():"");
            return r.Valid?r:null;
        }
        void Load()
        {
            var c=cars.ElementAtOrDefault(saved.SelectedIndex);
            name.Text=c?.Name??"";kind.SelectedIndex=c?.Kind??0;height.Text=c?.Height.ToString()??"";width.Text=c?.Width.ToString()??"";
            electric.IsChecked=c?.Electric??false;usage.Text=c?.Usage.ToString(CultureInfo.InvariantCulture)??"";plug.Text=c?.Plug??"";plug.IsEnabled=c?.Electric??false;
        }
        saved.SelectionChanged+=(_,_)=>Load();electric.Click+=(_,_)=>plug.IsEnabled=electric.IsChecked==true;Load();
        ActionButton("儲存並套用車種",(_,_)=>Safely(s=>{
            var car=Form();if(car==null||cars.Where((x,i)=>i!=saved.SelectedIndex).Any(x=>x.Name==car.Name))
            {title.Text="請用不重複的暱稱，填入正數尺寸與每百公里消耗。";return;}
            var updated=cars.Where((x,i)=>i!=saved.SelectedIndex).Prepend(car).ToList();
            s.Put("garage",JsonSerializer.Serialize(updated));VehicleBox.SelectedIndex=car.Kind;Desk3(this,e);
        }));
        Line("手動核對場站限制（依入口公告填寫）",true);
        var limit=Field("限高 cm","",3);var span=Field("限寬 cm","",3);
        var match=Line("");
        void Check()
        {
            match.Text=Form() is Ride r&&int.TryParse(limit.Text,out int a)&&int.TryParse(span.Text,out int b)?r.Fits(a,b):"填入完整尺寸後比對。";
        }
        foreach(var field in new[]{limit,span,height,width,usage,name})field.TextChanged+=(_,_)=>Check();
        Check();
        ActionButton("移除選取車輛",(_,_)=>Safely(s=>{
            if(saved.SelectedIndex<0||saved.SelectedIndex>=cars.Count)return;
            s.Put("garage",JsonSerializer.Serialize(cars.Where((r,i)=>i!=saved.SelectedIndex)));Desk3(this,e);
        }));
    });
}
