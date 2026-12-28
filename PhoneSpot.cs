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

internal record PhoneSpot(string Name,double Lat,double Lon)
{
    public static PhoneSpot? Create(string? name,double? lat,double? lon)=>
        !string.IsNullOrWhiteSpace(name)&&lat is >=21.5 and <=26.5&&lon is >=117.9 and <=122.2?new(name,lat.Value,lon.Value):null;
}
public partial class MainWindow
{
    void Desk7(object sender,RoutedEventArgs e)
    {
        OpenSheet("手機地圖與尋車");
        Line(current?.Name??"請先選擇停車場",true);
        Line("手機預設顯示計時中的場站，可切換到電腦選取的位置。每 10 秒同步一次。");
        Line("開啟底圖才會向 OpenStreetMap 請求圖磚。按步行導航會將停車場座標交給 Google 地圖。");
        Line(active==null?"尚未開始計時，手機可查看電腦選取的場站。":"尋車目標　"+active.Name,true);
        Line("限同一個可信任的私人網路。區網 HTTP 未加密，配對有效兩小時，請勿轉傳配對碼。");
        ActionButton("手機配對與連線管理",(_,_)=>{CloseSheet(this,e);PairView(this,e);}).IsEnabled=!Showcase.Enabled;
    }
}
