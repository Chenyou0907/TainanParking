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
    internal readonly PairCode Code=new();
    long lastSync;
    int opened;
    internal string Status
    {
        get
        {
            long stamp=Interlocked.Read(ref lastSync);
            if(stamp==0)return Volatile.Read(ref opened)==0?"等待手機開啟網頁":"網頁已開啟，等待配對";
            var latest=new DateTime(stamp,DateTimeKind.Utc);
            return (DateTime.UtcNow-latest<TimeSpan.FromSeconds(30)?"已同步":"同步暫停，請回到手機網頁")+
                $"　{latest.AddHours(8):HH:mm:ss}";
        }
    }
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
            if(r.Path=="/" && r.Method=="GET")
            {
                Volatile.Write(ref opened,1);
                res.ContentType="text/html; charset=utf-8";await res.WriteAsync(page);return;
            }
            if(r.Path=="/pair" && r.Method=="POST")
            {
                // A custom header also prevents cross-origin form submissions.
                var pin=r.Headers["X-Pair-Code"].ToString();
                if(pin.Length!=8 || !pin.All(char.IsAsciiDigit) || !Code.Redeem(pin,DateTime.UtcNow))
                {res.StatusCode=401;return;}
                await res.WriteAsJsonAsync(new{token=secret});
                return;
            }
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
                if(path=="/state")Interlocked.Exchange(ref lastSync,DateTime.UtcNow.Ticks);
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
            if(!ready || !Sheet.IsVisible || SheetTitle.Text!="手機連動"){await session.End();return;}
            pair=session;PairView(this,new RoutedEventArgs());
        }
        catch(Exception ex)
        {
            if(pair==session)pair=null;
            await session.End();
            if(ready && Sheet.IsVisible && SheetTitle.Text=="手機連動")
            {
                PairView(this,new RoutedEventArgs());
                Line($"無法在 {ip} 開啟連動（0x{ex.HResult:X8}）。請確認網路仍連線，再重新偵測。",true);
            }
        }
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
            Line("這是區網同步。離開網路或關閉電腦後會中斷。");
            ActionButton("改用手機外出，掃碼後可關電腦",Desk7);
            Line("手機請連上與電腦同一台路由器的 Wi-Fi",true);
            Line("電腦可接網路線。請避開訪客 Wi-Fi。若 Windows 詢問防火牆權限，只在可信任的私人網路允許。");
            Line("區網 HTTP 未加密。配對者可讀取行程、場站座標與停車資訊，查看或變更收藏、上傳車位照片。連動兩小時後停止。");
            PairNetwork[] networks=[];
            try{networks=PairNetwork.Available();}
            catch(NetworkInformationException){Line("無法取得網卡資訊，請重新偵測。");}
            var lan=networks.Where(n=>!n.Virtual).ToArray();
            if(lan.Length==0)Line("找不到一般區網位址。請確認 Wi-Fi 或乙太網路已連線，再重新偵測。",true);
            foreach(var n in lan)
            {
                bool recommended=n==lan[0] && (n.Preferred || n.Gateway || lan.Length==1);
                var button=ActionButton((recommended?"開啟連動（建議）":"開啟連動")+"　"+n.Address+"　"+n.Name,
                    async (_,_)=>await ConnectPhone(n.Address));
                if(recommended)button.Style=(Style)FindResource("Primary");
            }
            ActionButton("重新偵測網路",(_,_)=>PairView(this,e));
            if(networks.Any(n=>n.Virtual))
                ActionButton("其他網路（VPN／虛擬網卡）",(sender,_)=>{
                    ((Button)sender).Visibility=Visibility.Collapsed;
                    Line("只有手機也加入相同虛擬網路才能使用。一般 Wi-Fi 請選上方區網位址。");
                    foreach(var n in networks.Where(n=>n.Virtual))
                        ActionButton(n.Address+"　"+n.Name,async (_,_)=>await ConnectPhone(n.Address));
                });
            return;
        }
        var session=pair;
        var status=Line(session.Status,true);
        Line("用手機相機掃碼，選 Safari 或 Chrome 開啟。請允許瀏覽器存取區域網路。");
        using var gen=new QRCodeGenerator();
        using var data=gen.CreateQrCode(session.Url,QRCodeGenerator.ECCLevel.M);
        using var code=new PngByteQRCode(data);
        using var stream=new MemoryStream(code.GetGraphic(6));
        var img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;img.StreamSource=stream;img.EndInit();
        var row=new DockPanel{Margin=new(0,8,0,8)};
        var qr=new Image{Source=img,Width=220,Height=220,Margin=new(0,0,20,0)};
        System.Windows.Media.RenderOptions.SetBitmapScalingMode(qr,System.Windows.Media.BitmapScalingMode.NearestNeighbor);
        row.Children.Add(qr);
        var manual=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(manual);SheetBody.Children.Add(row);
        manual.Children.Add(new TextBlock{Text="掃碼失敗時，在手機瀏覽器輸入",TextWrapping=TextWrapping.Wrap});
        manual.Children.Add(new TextBlock{Text=session.Address,FontSize=17,FontWeight=FontWeights.SemiBold,Margin=new(0,6,0,6)});
        var issue=new Button{Content="產生一次性配對碼",HorizontalAlignment=HorizontalAlignment.Left,Margin=new(0,8,0,6)};
        manual.Children.Add(issue);
        var pin=new TextBlock{FontSize=22,FontWeight=FontWeights.Bold};
        pin.SetResourceReference(TextBlock.ForegroundProperty,"Mint");
        manual.Children.Add(pin);
        manual.Children.Add(new TextBlock{Text="配對碼限用一次，最長 5 分鐘，輸錯 5 次失效。",TextWrapping=TextWrapping.Wrap});
        void RefreshStatus()
        {
            status.Text=session.Status;
            pin.Text=session.Code.Current(DateTime.UtcNow)??"";
            issue.Content=pin.Text.Length==0?"產生一次性配對碼":"更換配對碼";
        }
        issue.Click+=(_,_)=>{session.Code.Issue(DateTime.UtcNow,session.Expires);RefreshStatus();};
        RefreshStatus();
        void Update(object? sender,EventArgs args)=>RefreshStatus();
        clock.Tick+=Update;
        status.Unloaded+=(_,_)=>clock.Tick-=Update;
        Line("若仍在等待手機開啟網頁，請確認手機與電腦在同一區網、沒有使用訪客 Wi-Fi，且 Windows 防火牆允許此程式通過私人網路。");
        Line($"請勿轉傳。關閉面板仍會連動，至 {session.Expires.AddHours(8):MM/dd HH:mm} 臺北時間停止。");
        ActionButton("停止連動並重選網路",async (_,_)=>await StopPair());
    }
}
