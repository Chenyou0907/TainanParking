using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Parking;

internal record PhoneSpot(string Name,double Lat,double Lon)
{
    public static PhoneSpot? Create(string? name,double? lat,double? lon)=>
        !string.IsNullOrWhiteSpace(name)&&lat is >=21.5 and <=26.5&&lon is >=117.9 and <=122.2?new(name,lat.Value,lon.Value):null;

    // A public destination only. Never pass pairing tokens, notes or estimates to the web app.
    internal const string Home="https://chenyou0907.github.io/TainanParking/";
    static readonly HttpClient client=new(new HttpClientHandler{AllowAutoRedirect=false}){
        Timeout=TimeSpan.FromSeconds(5),MaxResponseContentBufferSize=100000
    };
    internal static async Task<bool> Available()
    {
        try
        {
            var html=await client.GetStringAsync(Home);
            return html.Contains("content=\"TainanParking-6.1\"") && (await client.GetStringAsync(Home+"trip.js")).Contains("TainanParking.trip.v1");
        }
        catch(Exception e) when(e is HttpRequestException or OperationCanceledException){return false;}
    }

    internal static string Portable(Lot? site)
    {
        static string Load(string id)
        {
            using var reader=new StreamReader(typeof(PhoneSpot).Assembly.GetManifestResourceStream("Parking."+id)!);
            return reader.ReadToEnd().ReplaceLineEndings("\n");
        }
        var script=Load("TripScript");
        string digest=Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script)));
        var fragment=WebUtility.HtmlEncode(new Uri(Link(site)).Fragment.TrimStart('#'));
        var html=string.Join("\n",Load("Outing").Split('\n').Where(s=>!s.StartsWith("<link ")));
        return html.Replace("script-src 'self'","script-src 'sha256-"+digest+"'")
            .Replace("</head>","<meta name=\"destination\" content=\""+fragment+"\">\n</head>")
            .Replace("<script src=\"./trip.js\"></script>","<script>"+script+"</script>");
    }
    internal static string Link(Lot? site)
    {
        if(site==null)return Home;
        if(!site.Located || string.IsNullOrWhiteSpace(site.Name))throw new ArgumentException("缺少場名或座標");
        var name=string.Concat(site.Name.Trim().EnumerateRunes().Take(40));
        return Home+FormattableString.Invariant($"#v=1&lat={site.Lat:0.######}&lon={site.Lon:0.######}&n={Uri.EscapeDataString(name)}");
    }
}

public partial class MainWindow
{
    void Desk7(object sender,RoutedEventArgs e)=>QrFor(current is {Located:true}?current:null);

    void QrFor(Lot? site)
    {
        string link=PhoneSpot.Link(site);
        var panel=new StackPanel{Margin=new Thickness(24),Width=394};
        var dialog=new Window{Title="手機外出",Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            SizeToContent=SizeToContent.WidthAndHeight,ResizeMode=ResizeMode.NoResize,
            Background=Background,Foreground=Foreground,FontFamily=FontFamily,FontSize=15,Content=panel};
        foreach(string key in new[]{"Ink","Input","Brand"})dialog.Resources[key]=FindResource(key);
        TextBlock Label(int size,string msg,string color="Ink")
        {
            var line=new TextBlock{Text=msg,FontSize=size,TextWrapping=TextWrapping.Wrap,
                TextAlignment=TextAlignment.Center,Foreground=(Brush)FindResource(color),
                FontWeight=size>=18?FontWeights.Bold:FontWeights.Normal,Margin=new Thickness(0,4,0,4)};
            panel.Children.Add(line);return line;
        }
        var title=Label(22,"手機外出","Mint");
        Label(17,site?.Name??"開啟手機版，自行記錄停車位置");
        var qr=new Image{Width=260,Height=260,Margin=new Thickness(0,12,0,12)};
        RenderOptions.SetBitmapScalingMode(qr,BitmapScalingMode.NearestNeighbor);
        panel.Children.Add(qr);
        var info=Label(15,"");
        var tip=Label(14,"","Muted");
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,14,0,0)};
        panel.Children.Add(row);
        var toggle=new Button{Style=(Style)FindResource(typeof(Button))};
        row.Children.Add(toggle);
        var copy=new Button{Content="複製連結",Style=(Style)FindResource("Primary")};
        row.Children.Add(copy);
        var file=new Button{Content="另存手機檔",Style=(Style)FindResource(typeof(Button))};
        row.Children.Add(file);
        bool maps=true;
        void Update()
        {
            string? url=maps?site?.Route:link;
            toggle.Content=maps?"手機計時 QR":"只要 Google 地圖";
            toggle.Visibility=!maps && site==null?Visibility.Collapsed:Visibility.Visible;
            copy.Content="複製連結";
            qr.Visibility=copy.Visibility=url==null?Visibility.Collapsed:Visibility.Visible;
            if(url==null){
                info.Text="未選到有座標的場站，可先開啟手機版。";
                tip.Text="停好車即可記下手機定位及車格。";
                return;
            }
            using var buffer=new MemoryStream(Planner.QrImage(url));
            var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;
            bitmap.StreamSource=buffer;bitmap.EndInit();bitmap.Freeze();qr.Source=bitmap;
            title.Text=maps?"Google 地圖導航":"手機外出";
            info.Text=maps?"掃碼直接查看開車路線，不需同一個 Wi-Fi。":"手機連網掃碼後，電腦可關機。\n抵達後在手機計時、記車格、步行尋車。";
            tip.Text=maps?"要計時及尋車，可切換到手機計時 QR 或另存手機檔。":"停車紀錄留在手機瀏覽器，不與電腦同步。";
        }
        toggle.Click+=async (_,_)=>{
            if(!maps){maps=true;Update();return;}
            toggle.IsEnabled=false;
            tip.Text="正在確認手機網頁能否開啟…";
            bool ok=!Showcase.Enabled && await PhoneSpot.Available();
            toggle.IsEnabled=true;
            if(!ok){
                tip.Text=Showcase.Enabled?"離線展示不連網，可用「另存手機檔」。":"手機網頁暫時無法使用。請另存手機檔，傳到手機開啟。";
                return;
            }
            maps=false;Update();
        };
        file.Click+=(_,_)=>{
            var save=new Microsoft.Win32.SaveFileDialog{FileName="停車隨行.html",DefaultExt=".html",Filter="手機網頁|*.html"};
            if(save.ShowDialog(dialog)!=true)return;
            try{
                File.WriteAllText(save.FileName,PhoneSpot.Portable(site),new UTF8Encoding(false));
                tip.Text="將檔案傳到手機，以支援本機網頁的瀏覽器開啟。";
            }catch(Exception err) when(err is IOException or UnauthorizedAccessException){tip.Text="無法寫入，請換一個資料夾。";}
        };
        copy.Click+=(_,_)=>{
            try{Clipboard.SetText(maps?site!.Route:link);copy.Content="已複製";}
            catch(System.Runtime.InteropServices.ExternalException){copy.Content="請再試一次";}
        };
        Update();
        dialog.ShowDialog();
    }
}
