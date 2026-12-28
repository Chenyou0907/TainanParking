using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Windows.Devices.Geolocation;

namespace Parking;

public record Place(string Name,double Lat,double Lon)
{
    public Lot Point(string kind)=>new Lot("@",Name,"目的地","","",null,null,null,Lat,Lon){Vehicle=kind};
    public override string ToString()=>Name;
}
public record Walk(double Meters,double Seconds)
{
    public override string ToString()=>$"{Meters:N0} 公尺 · {Math.Ceiling(Seconds/60)} 分";
}

internal static partial class Geo
{
    static readonly HttpClient client=new(){Timeout=TimeSpan.FromSeconds(13)};
    static readonly SemaphoreSlim gate=new(1);
    static readonly Dictionary<string,string> cache=[];
    static async Task<string> Read(string url)
    {
        if(Showcase.Enabled)throw new InvalidOperationException("離線展示");
        await gate.WaitAsync();
        try
        {
            if (cache.TryGetValue(url,out var result)) return result;
            using var req=new HttpRequestMessage(HttpMethod.Get,url);
            req.Headers.UserAgent.ParseAdd("TainanParking/"+Releases.Current+" (+https://github.com/Chenyou0907/TainanParking)");
            using var res=await client.SendAsync(req);
            result=await res.EnsureSuccessStatusCode().Content.ReadAsStringAsync();
            if (cache.Count>=100) cache.Clear();
            return cache[url]=result;
        }
        finally { _=ReleaseLater(); }
    }
    static async Task ReleaseLater(){await Task.Delay(1100);gate.Release();}
    public static async Task<Place[]> Find(string query,string city="臺南市")
    {
        var q=query.Replace("台","臺").Replace("臺南火車站","臺南車站");
        var prefix=Taiwan.Cities.FirstOrDefault(x=>q.StartsWith(x[..2]));
        if(prefix==null){if(city!=Nation.All)q=city+" "+q;}
        else if(q.StartsWith(prefix))q=prefix+" "+q[3..];
        string host=Environment.GetEnvironmentVariable("TAINAN_NOMINATIM")??"https://nominatim.openstreetmap.org";
        var url=host.TrimEnd('/')+"/search?countrycodes=tw&format=jsonv2&accept-language=zh-TW&limit=5&q="+Uri.EscapeDataString(q);
        using var doc=JsonDocument.Parse(await Read(url));
        return doc.RootElement.EnumerateArray().Select(p=>new Place(p.GetProperty("display_name").GetString()!,
            double.Parse(p.GetProperty("lat").GetString()!,CultureInfo.InvariantCulture),
            double.Parse(p.GetProperty("lon").GetString()!,CultureInfo.InvariantCulture)))
            .Where(p=>p.Point("car").Located).ToArray();
    }
    public static async Task<Dictionary<string,Walk>> Walking(Lot[] sites,Lot to)
    {
        var points=string.Join(";",sites.Append(to).Select(l=>FormattableString.Invariant($"{l.Lon:F6},{l.Lat:F6}")));
        var indices=string.Join(";",Enumerable.Range(0,sites.Length));
        string url="https://routing.openstreetmap.de/routed-foot/table/v1/driving/"+points+
            $"?sources={indices}&destinations={sites.Length}&annotations=distance,duration";
        using var doc=JsonDocument.Parse(await Read(url));
        var data=doc.RootElement;
        var result=new Dictionary<string,Walk>();
        for(int i=0;i<sites.Length;i++)
        {
            var d=data.GetProperty("distances")[i][0];
            var t=data.GetProperty("durations")[i][0];
            if (d.ValueKind!=JsonValueKind.Number || t.ValueKind!=JsonValueKind.Number) continue;
            if(data.GetProperty("sources")[i].GetProperty("distance").GetDouble()>100 ||
                data.GetProperty("destinations")[0].GetProperty("distance").GetDouble()>100) continue;
            result[sites[i].Code]=new(d.GetDouble(),t.GetDouble());
        }
        return result;
    }
    public static Place Unproject(Point p,int z)
    {
        double scale=256*(1<<z);
        return new("地圖選點",Math.Atan(Math.Sinh(Math.PI*(1-2*p.Y/scale)))*180/Math.PI,p.X/scale*360-180);
    }
    public static double Pixels(double meters,double lat,int z)=>
        meters*(256*(1<<z))/(40075016.686*Math.Cos(lat*Math.PI/180));
}

public partial class MainWindow
{
    Place? destination;
    bool wide;
    WindowState formerState;
    int lookupId;
    int RangeMeters=>MapRange.SelectedIndex switch {0=>300,1=>500,2=>1000,_=>3000};
    Lot? Target=>destination?.Point(Vehicle);
    bool Within(Lot site)=>MapTab.IsChecked!=true || Target is not Lot dest || site.Distance(dest)*1000<=RangeMeters;
    async void SetPlace(Place? p)
    {
        if(p!=null && !Showcase.Enabled && Atlas.At(p.Lat,p.Lon) is string city && city!=region)
        {
            var pending=lookupId;
            await ChangeArea(city);
            if(!ready||region!=city||lookupId!=pending+1)return;
        }
        if(p!=null && !p.Point(Vehicle).Located){Tell("請選擇臺灣範圍內的位置");return;}
        lookupId++;
        destination=p; track=null;
        PlaceInput.Text=p?.Name.Split(',')[0]??"";
        Tell(p==null?"已清除目的地":"可選取場站後查詢步行路線，範圍圈為直線距離。");
        PlaceName.Text=p?.Name??"右鍵選點，或輸入地標後按搜尋";
        PlaceName.ToolTip=PlaceName.Text;
        WalkInfo.Text="";
        if (p!=null)
        {
            ClearFilters();
        }
        focusKey=null;
        if (MapTab.IsChecked!=true) MapTab.IsChecked=true;
        Display();
        if (p!=null) CenterPlace();
    }
    void CenterPlace()
    {
        if(Target is not Lot dest)return;
        int level=MapRange.SelectedIndex switch{0=>16,1=>15,2=>14,_=>12};
        camera.Set(Project(dest,level),level);
        DrawMap();
    }
    void AreaChanged(object sender,RoutedEventArgs e)
    {
        if (ready && destination!=null){Display();CenterPlace();}
    }
    void RightPoint(object sender,MouseButtonEventArgs e)
    {
        if (focusKey==null)return;
        var p=Geo.Unproject(camera.Center+FromCenter(e.GetPosition(Viewport)),zoom);
        MapMenu(p);
        e.Handled=true;
    }
    void RemovePlace(object sender,RoutedEventArgs e){PlaceInput.Clear();SetPlace(null);}
    void FocusPlace(object sender,RoutedEventArgs e)=>CenterPlace();
    void PlaceKey(object sender,KeyEventArgs e){if(e.Key==Key.Enter && FindPlace.IsEnabled) SearchPlace(sender,e);}
    async void SearchPlace(object sender,RoutedEventArgs e)
    {
        string text=PlaceInput.Text.Trim();
        if(text.Length==0){Tell("請輸入當地地標或路名");return;}
        int request=++lookupId;
        FindPlace.IsEnabled=false;
        try
        {
            Tell("正在查詢地標…");
            var list=await Geo.Find(text,region);
            if(!ready || request!=lookupId || MapTab.IsChecked!=true)return;
            if(list.Length==0){Tell("找不到地標，請改用路名或地圖右鍵選點");return;}
            SetPlace(list[0]);
            Tell("已定位至第一筆搜尋結果，可用右鍵微調位置。");
            if (list.Length>1 && IsActive)
            {
                var menu=new ContextMenu {PlacementTarget=FindPlace,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
                foreach(var item in list)
                {
                    var entry=new MenuItem{Header=item.Name};
                    entry.Click+=(_,_)=>SetPlace(item);
                    menu.Items.Add(entry);
                }
                menu.IsOpen=true;
            }
        }
        catch {Tell("地標服務無法使用，請改用地圖右鍵選點");}
        finally {FindPlace.IsEnabled=true;}
    }
    async void LocateMe(object sender,RoutedEventArgs e)
    {
        if(Showcase.Enabled)return;
        int request=++lookupId;
        Locate.IsEnabled=false;
        try
        {
            Tell("正在等待 Windows 定位…");
            if(await Geolocator.RequestAccessAsync()!=GeolocationAccessStatus.Allowed)
            {Tell("Windows 未授權定位，請檢查隱私權設定或手動選點");return;}
            var position=await new Geolocator().GetGeopositionAsync(TimeSpan.FromMinutes(2),TimeSpan.FromSeconds(15));
            if (!ready || request!=lookupId || MapTab.IsChecked!=true)return;
            var p=position.Coordinate.Point.Position;
            SetPlace(new($"目前位置（精度約 {position.Coordinate.Accuracy:N0} 公尺）",p.Latitude,p.Longitude));
        }
        catch {Tell("目前無法取得位置，請啟用 Windows 定位或在地圖按右鍵");}
        finally {Locate.IsEnabled=true;}
    }
    async void WalkTo(object sender,RoutedEventArgs e)
    {
        if(Target is not Lot goal || current is not {Located:true} from)return;
        var previous=destination;
        WalkButton.IsEnabled=false;
        track=null; DrawMap(); WalkInfo.Text="查詢中…";
        try
        {
            var line=await Geo.Path(from,goal);
            if(current?.Key==from.Key && previous==destination && ready)
                TraceWalk(line,from,goal,"步行");
        }
        catch {if(current?.Key==from.Key && previous==destination)WalkInfo.Text="無可用步行路線";}
        finally {WalkButton.IsEnabled=!Showcase.Enabled && Target!=null && current?.Located==true;}
    }
    void ToggleFull(object sender,RoutedEventArgs e)
    {
        wide=!wide;
        if(wide){formerState=WindowState; WindowState=WindowState.Normal;}
        WindowStyle=wide?WindowStyle.None:WindowStyle.SingleBorderWindow;
        WindowState=wide?WindowState.Maximized:formerState;
        Sidebar.Visibility=ListCard.Visibility=MainBar.Visibility=Show(!wide);
        NavWidth.Width=wide?new GridLength(0):GridLength.Auto;
        HeaderRow.Height=new GridLength(wide?0:54);
        Grid.SetColumn(MapColumn,wide?0:2);
        Grid.SetColumnSpan(MapColumn,wide?3:1);
        Grid.SetRowSpan(MapCard,wide?3:1);
        SiteCard.Visibility=Show(!wide);
        FullMap.Content=wide?"退出全螢幕  Esc":"全螢幕";
        if(!wide)RenderPage();else LayoutHome();
    }
    void ScreenKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.K&&Keyboard.Modifiers==ModifierKeys.Control&&!Sheet.IsVisible)
        {e.Handled=true;Module8(sender,e);}
        else if(e.Key==Key.Escape&&wide&&!Sheet.IsVisible){e.Handled=true;ToggleFull(sender,e);}
        else if(e.Key==Key.Escape&&Sheet.IsVisible&&SheetBody.Children.OfType<TextBox>().Any(b=>b.Tag as string=="Unified"))
        {e.Handled=true;CloseSheet(sender,e);}
    }
}
