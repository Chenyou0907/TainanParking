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


internal record Departure(DateTime Due,int Drive,int Seek,int Walk,int Margin)
{
    public int Minutes=>Drive+Seek+Walk+Margin;
    public DateTime Leave=>Due.AddMinutes(-Minutes);
    public static Departure? Parse(string time,params string[] input)
    {
        if(input.Length!=4||!DateTime.TryParseExact(time.Trim(),"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var due)||due.Year<2000)return null;
        var n=input.Select(x=>int.TryParse(x,out int i)?i:-1).ToArray();
        return n.Any(x=>x is <0 or >1440)?null:new(due,n[0],n[1],n[2],n[3]);
    }
}
public partial class MainWindow
{
    Departure? lastJourney;
    void Desk2(object sender,RoutedEventArgs e)
    {
        OpenSheet("最晚出發時間");
        var lot=current;var target=destination;
        var result=Line("",true);
        var detail=Line("");
        var due=Field("抵達期限（臺灣時間）",(lastJourney?.Due??Lot.Now.Date.AddDays(1).AddHours(9)).ToString("yyyy-MM-dd HH:mm"),16);
        var drive=Field("行車分鐘",(lastJourney?.Drive??30).ToString());
        var seek=Field("找車位分鐘",(lastJourney?.Seek??10).ToString());
        var walk=Field("下車後步行分鐘",(lastJourney?.Walk??8).ToString());
        var margin=Field("額外緩衝分鐘",(lastJourney?.Margin??5).ToString());
        var hint=Line("初始數字供試算，可直接修改。");
        void Calc()
        {
            lastJourney=Departure.Parse(due.Text,drive.Text,seek.Text,walk.Text,margin.Text);
            if(lastJourney is not Departure p){result.Text="請輸入 yyyy-MM-dd HH:mm 和 0 至 1440 的整數分鐘";detail.Text="";return;}
            result.Text=$"最晚 {p.Leave:MM/dd HH:mm} 出發　·　預留 {p.Minutes} 分鐘";
            detail.Text=$"{p.Leave.AddMinutes(p.Drive):HH:mm} 到停車場　→　{p.Leave.AddMinutes(p.Drive+p.Seek):HH:mm} 下車　→　{p.Due.AddMinutes(-p.Margin):HH:mm} 到目的地"+
                (p.Leave<Lot.Now?"　已超過出發時間":"");
        }
        foreach(var f in new[]{due,drive,seek,walk,margin})f.TextChanged+=(_,_)=>Calc();
        Calc();
        Line("選取場站　"+(lot?.Name??"尚未選擇")+"　·　導航終點　"+(target?.Name??"未設，保留手填步行時間"));
        var start=Field("出發地標或緯度,經度","",85);
        var button=ActionButton("查詢路網並帶入分鐘",async (sender,_)=>{
            if(lot is not {Located:true}||start.Text.Trim()==""){hint.Text="請選取有座標的場站並輸入出發地。";return;}
            var b=(Button)sender;b.IsEnabled=false;
            string text=start.Text;
            hint.Text="查詢路網中…";
            try
            {
                var a=await Resolve(text);
                var routes=await Geo.Drive(a,new(lot.Name,lot.Lat!.Value,lot.Lon!.Value));
                var best=routes.MinBy(x=>x.Minutes)??throw new InvalidDataException();
                if(!Here(result)||start.Text!=text)return;
                drive.Text=Math.Ceiling(best.Minutes).ToString("0");
                hint.Text=$"{a.Name}　約 {best.Km:0.0} 公里，未含即時壅塞。";
                if(target!=null)
                {
                    var steps=await Geo.Walking([lot],target.Point(lot.Vehicle));
                    if(steps.TryGetValue(lot.Code,out var w))walk.Text=Math.Ceiling(w.Seconds/60).ToString("0");
                    else hint.Text+="　無步行路徑，請手填。";
                }
            }
            catch{hint.Text="部分路網無法查詢，請核對行車及步行分鐘。";}
            finally{b.IsEnabled=true;}
        });
        button.IsEnabled=!Showcase.Enabled;
        Line("查詢會將地名交給 Nominatim，座標交給 OSRM。路網時間僅供參考。");
    }
}
