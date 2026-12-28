using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using QRCoder;

namespace Parking;

internal sealed class LinkSession
{
    internal static bool Local(IPAddress ip)
    {
        if(ip.AddressFamily!=AddressFamily.InterNetwork)return false;
        var b=ip.GetAddressBytes();
        return b[0]==10 || b[0]==127 || b[0]==192&&b[1]==168 || b[0]==172&&b[1]>=16&&b[1]<=31;
    }
    internal readonly DateTime Expires=DateTime.UtcNow.AddHours(2);
    readonly string secret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    WebApplication? host;
    public string Address=>host!.Urls.Single();
    public string Url=>Address+"/#"+secret;
    internal async Task Start(IPAddress address,Func<string,byte[],Task<object?>> action)
    {
        if(!Local(address)||Showcase.Enabled)throw new InvalidOperationException();
        var builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions{Args=[]});
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k=>{
            k.Listen(address,0);
            k.Limits.MaxRequestBodySize=2100000;k.Limits.MaxConcurrentConnections=10;
            k.Limits.RequestHeadersTimeout=TimeSpan.FromSeconds(10);
        });
        var app=host=builder.Build();
        using var input=new StreamReader(typeof(LinkSession).Assembly.GetManifestResourceStream("Parking.Pair")!);
        string page=input.ReadToEnd();
        app.Run(async ctx=>{
            var r=ctx.Request;var res=ctx.Response;
            res.Headers.CacheControl="no-store";
            res.Headers["Referrer-Policy"]="no-referrer";
            res.Headers["Content-Security-Policy"]="default-src 'none'; connect-src 'self'; img-src https://tile.openstreetmap.org; script-src 'unsafe-inline'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'";
            if(DateTime.UtcNow>=Expires || r.Host.Value!=$"{address}:{ctx.Connection.LocalPort}" ||
                ctx.Connection.RemoteIpAddress is not IPAddress ip || !Local(ip))
            {res.StatusCode=403;return;}
            if(r.Path=="/" && r.Method=="GET"){res.ContentType="text/html; charset=utf-8";await res.WriteAsync(page);return;}
            if(r.Headers.Authorization.ToString()!="Bearer "+secret){res.StatusCode=401;return;}
            string path=r.Path.Value??"";
            if(!(path=="/state" && r.Method=="GET" || r.Method=="POST" && (path=="/star" || path.StartsWith("/photo/"))))
            {res.StatusCode=404;return;}
            try
            {
                using var stream=new MemoryStream();
                if(r.Method=="POST")await r.Body.CopyToAsync(stream,ctx.RequestAborted);
                var result=await action(path,stream.ToArray());
                if(result==null){res.StatusCode=409;return;}
                await res.WriteAsJsonAsync(result);
            }
            catch{if(!res.HasStarted)res.StatusCode=400;}
        });
        await app.StartAsync();
    }
    internal async Task End()
    {
        if(host!=null){await host.StopAsync();await host.DisposeAsync();}
    }
}

public partial class MainWindow
{
    LinkSession? pair;
    bool pairing;
    object? PhoneCommand(string endpoint,byte[] bytes)
    {
        if(!ready || store==null || pair==null || pair.Expires<=DateTime.UtcNow)return null;
        if(endpoint=="/state")
        {
            var note=active==null?null:store.Note(active.Id);
            var meter=active==null?null:Meter.Read(active);
            return new {parked=PhoneSpot.Create(active?.Name,meter?.Lat,meter?.Lon),
                selected=PhoneSpot.Create(current?.Name,current?.Lat,current?.Lon),stamp=Lot.Now.ToString("HH:mm:ss"),kind=Lot.Types[Vehicle],tour=itinerary,
                trip=active?.Id,name=active?.Name??"目前沒有停車計時",
                seconds=active==null?0:(active.Start.AddMinutes(active.Alarm)-Lot.Now).TotalSeconds,
                spot=note==null?"":$"{note.Level} {note.Area} {note.Space}",
                sites=lots.Select(x=>new{code=x.Key,name=x.Name,star=stars.Contains(x.Key)}).ToArray()};
        }
        if(endpoint=="/star")
        {
            using var json=JsonDocument.Parse(bytes);
            var code=json.RootElement.GetProperty("code").GetString()!;
            if(!lots.Any(x=>x.Key==code))return null;
            bool add=json.RootElement.GetProperty("add").GetBoolean();
            store.Star(code,add);if(add)stars.Add(code);else stars.Remove(code);
            Display();return new{ok=true};
        }
        if(active==null || endpoint!="/photo/"+active.Id || NoteDialog.IsVisible)return null;
        var old=store.Note(active.Id);
        if(old.Photo!=null)return null;
        using var codec=SkiaSharp.SKCodec.Create(new MemoryStream(bytes));
        if(codec==null || codec.EncodedFormat!=SkiaSharp.SKEncodedImageFormat.Jpeg ||
            codec.Info.Width>1600 || codec.Info.Height>1600 || codec.Info.Width<1 || codec.Info.Height<1)return null;
        using var bitmap=SkiaSharp.SKBitmap.Decode(codec);
        if(bitmap==null)return null;
        using var photo=bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg,85);
        store.Note(active.Id,old with{Photo=photo.ToArray()});Notify("已收到手機車位照片");
        return new{ok=true};
    }
    async Task ConnectPhone(IPAddress ip)
    {
        if(pairing || pair!=null)return;
        pairing=true;
        var session=new LinkSession();
        try
        {
            await session.Start(ip,(path,data)=>Dispatcher.InvokeAsync(()=>pair==session?PhoneCommand(path,data):null).Task);
            if(!ready){await session.End();return;}
            pair=session;PairView(this,new RoutedEventArgs());
        }
        catch{await session.End();Tell("無法開啟連動，請檢查所選網路與權限");}
        finally{pairing=false;}
    }
    async Task StopPair()
    {
        var session=pair;pair=null;
        if(session!=null)
        {
            await session.End();
            if(ready){Tell("手機連動已停止");if(Sheet.IsVisible && SheetTitle.Text=="手機連動")PairView(this,new RoutedEventArgs());}
        }
    }
    void PairView(object sender,RoutedEventArgs e)
    {
        if(Showcase.Enabled || store==null){Tell("展示模式或無資料庫時不開放手機連動");return;}
        OpenSheet("手機連動");
        if(pair==null)
        {
            Line("手機與電腦請使用同一個可信任的私人網路。",true);
            Line("使用區網 HTTP，沒有傳輸加密。請勿在公共網路使用。配對者可讀取本次行程、場站座標、停車資訊與收藏，變更收藏及加入一張車位照片。");
            Line("選擇電腦使用的私人 IPv4 位址後才會啟動。兩小時後自動停止，也可隨時關閉。");
            var ips=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up)
                .SelectMany(n=>n.GetIPProperties().UnicastAddresses.Select(u=>u.Address))
                .Where(a=>LinkSession.Local(a) && !IPAddress.IsLoopback(a)).Distinct().ToArray();
            if(ips.Length==0)Line("沒有可用的私人區域網路。請先連線到可信任的 Wi-Fi。");
            foreach(var ip in ips)ActionButton("開啟連動　"+ip,async (_,_)=>await ConnectPhone(ip));
            return;
        }
        Line($"用手機相機掃碼　·　有效至 {pair.Expires.AddHours(8):MM/dd HH:mm} 臺北時間",true);
        using var gen=new QRCodeGenerator();
        using var data=gen.CreateQrCode(pair.Url,QRCodeGenerator.ECCLevel.M);
        using var code=new PngByteQRCode(data);
        using var stream=new MemoryStream(code.GetGraphic(6));
        var img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;img.StreamSource=stream;img.EndInit();
        SheetBody.Children.Add(new Image{Source=img,Height=218});
        Line("請勿轉傳。手機請保持網頁開啟，點選開啟提示音。關閉此面板仍保持連線。");
        ActionButton("停止連動",async (_,_)=>await StopPair());
    }
}
