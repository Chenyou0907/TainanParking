using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;

namespace Parking;

public partial class MainWindow
{
    bool light, heat, pie;
    Weather? weather;
    DateTime weatherCheck;
    bool Wet => RainFirst.IsChecked==true && weather is { Rain: >0 } && weather.Recent(Lot.Now);
    static Visibility Show(bool value)=>value?Visibility.Visible:Visibility.Collapsed;
    string Vehicle => Lot.Types.Keys.ElementAt(Math.Max(0,VehicleBox.SelectedIndex));

    IEnumerable<Lot> Favorites(List<Lot> items) =>
        items.SelectMany(l=>Lot.Types.Keys.Select(l.As)).OfType<Lot>().Where(l=>stars.Contains(l.Key));
    void ProjectType()=>lots=feed.Select(l=>l.As(Vehicle)).OfType<Lot>().Select(Entry).ToList();
    void VehicleChanged(object sender,RoutedEventArgs e)
    {
        if (!ready) return;
        marked.Clear();
        ProjectType();
        SetZones();
        ResetFilters(sender,e);
        Tell("已切換至"+Lot.Types[Vehicle]+"，清除篩選與勾選。特殊車位僅列有回報容量的場站。");
    }
    void ClearFilters()
    {
        changing=true;
        Search.Clear();
        Mode.SelectedIndex=District.SelectedIndex=0;
        changing=false;
    }
    void ResetFilters(object sender,RoutedEventArgs e) { ClearFilters(); Display(); }
    void FocusSite(string code)
    {
        ClearFilters();
        Home.IsChecked=true;
        Display(code);
    }
    void GoMap(object sender,RoutedEventArgs e)=>MapTab.IsChecked=true;
    void GoHome(object sender,RoutedEventArgs e)=>Home.IsChecked=true;
    void GoPlan(object sender,RoutedEventArgs e)=>PlanTab.IsChecked=true;
    void GoTrips(object sender,RoutedEventArgs e)=>TripsTab.IsChecked=true;
    void WeatherSource(object sender,RoutedEventArgs e)=>Open("https://open-meteo.com/");
    void DataSource(object sender,RoutedEventArgs e)=>Open(National?"https://github.com/Chenyou0907/TainanParking/blob/main/DATA.md":feed.FirstOrDefault()?.Source==Taiwan.Osm?"https://www.openstreetmap.org/copyright":Taiwan.Link(region));

    void ApplyTheme(bool value)
    {
        light=value;
        Theme.Content=light?"切換深色":"切換淺色";
        void Set(string key,string dark,string pale) =>
            Resources[key]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(light?pale:dark));
        Set("Base","#0C1624","#F0F4F8");
        Set("Card","#142236","#FFFFFF");
        Set("Line","#283E57","#DCE5ED");
        Set("Ink","#EDF4FD","#142F46");
        Set("Muted","#ADBED4","#50677B");
        Set("Mint","#60E4C1","#006E61");
        Set("Input","#253952","#E4EDF5");
        Set("Select","#174445","#C3F1E4");
        Set("Alternate","#192B41","#F5F8FC");
        Set("Amber","#FFBD74","#A25102");
        ApplyPalette();
    }
    void ToggleTheme(object sender,RoutedEventArgs e)
    {
        ApplyTheme(!light);
        try { if (store!=null) store.Light=light; } catch { Tell("無法儲存主題"); }
        Display();
    }
    async Task UpdateWeather()
    {
        if ((Lot.Now-weatherCheck).TotalMinutes<(weather==null?1:10)) return;
        weatherCheck=Lot.Now;
        var city=region;
        if(National){WeatherText.Text="選縣市看天氣";WeatherText.ToolTip=null;return;}
        var pts=Taiwan.Points(city);
        var center=pts.OrderBy(x=>x.Lat).ElementAt(pts.Count/2);
        WeatherText.ToolTip=city+"參考點氣象，非目的地預報";
        Weather? result;
        try { result=city=="臺南市"?await Weather.Load():await Weather.Load(center.Lat!.Value,center.Lon!.Value); } catch {result=null;}
        if(city!=region)return;
        weather=result;
        if (!ready) return;
        if (weather==null || !weather.Recent(Lot.Now))
        {
            WeatherText.Text="暫無近期資料";
            weather=null;
        }
        else WeatherText.Text=$"{weather.Temp:0.#} °C   {weather.Time:HH:mm}\n降水 {weather.Rain:0.#} mm";
        if (PlanTab.IsChecked==true) Plan();
    }

    string PageHint()=> PageName.Text switch {
        "停車紀錄"=>"計時綁定開始時的場站與車種。請在離場時填寫實付金額。",
        "趨勢分析"=>"推估採用本機近期空位紀錄，無法保證抵達時仍有空位。",
        "推薦試算"=>"選取替代場後按「查看選取場站」，可直接導航或開始計時。",
        "我的收藏"=>"收藏場由已滿轉為有空位時，程式會在更新後提醒。",
        "偏好設定"=>"車位回報時間與查詢時間可能不同。",
        "車位地圖"=>"按住左鍵拖曳，滾輪縮放，雙擊放大。點選標記可切換場站。",
        _=>"勾選左側方格即可匯出，點選場名可查看附近車位。"
    };
    void TabChanged(object sender,RoutedEventArgs e)
    {
        if (!ready) return;
        PageName.Text=(string)((RadioButton)sender).Tag;
        if (StarsTab.IsChecked==true) ClearFilters();
        if (store!=null && Connection.Text.Contains("成功")) Tell(PageHint());
        if (MapTab.IsChecked==true) { heat=true; ResetCamera(13); }
        if (Home.IsChecked==true || StarsTab.IsChecked==true) { heat=false; ResetCamera(15); }
        Display();
        if (MapTab.IsChecked==true && Target!=null) CenterPlace();
        if (Explore.Visibility==Visibility.Visible && Table.SelectedItem!=null)
            Table.ScrollIntoView(Table.SelectedItem);
    }
    void SwitchLayer(object sender,RoutedEventArgs e)
    {
        if (ChartTab.IsChecked==true) pie=!pie; else heat=!heat;
        ShowView();
    }
    void RenderPage()
    {
        bool plan=PlanTab.IsChecked==true, trips=TripsTab.IsChecked==true;
        bool stats=ChartTab.IsChecked==true, map=MapTab.IsChecked==true, settings=SettingsTab.IsChecked==true;
        bool overview=National&&Home.IsChecked==true;
        CountryPanel.Visibility=Show(overview);MapColumn.Visibility=Show(!overview);
        if(Home.IsChecked==true)PageName.Text=National?"全臺停車總覽":region+"停車總覽";
        Explore.Visibility=Show(!(plan || trips || settings));
        Insights.Visibility=Show(stats);
        SiteCard.Visibility=Show(!stats && !wide);
        MapTools.Visibility=Show(map);
        Metrics.Visibility=Show(!map);LayoutHome();
        Settings.Visibility=Show(settings);
        TripPanel.Visibility=Show(trips);
        PlanPanel.Visibility=Show(plan);
        TopHeight.Height=new GridLength(map?2:1.1,GridUnitType.Star);
        LeftWidth.Width=new GridLength(map?.76:1.2,GridUnitType.Star);
        if(!map)StopPlayback();
        if (plan) Plan();
        if (trips) ReadMonth();
        if(overview){PauseMap();RenderNation();}
        else if (Explore.Visibility==Visibility.Visible) ShowView(); else PauseMap();
    }

    void ResetWeights(object sender,RoutedEventArgs e)
    {
        DistanceWeight.Value=45; VacancyWeight.Value=35; PriceWeight.Value=20;
    }
    void Replan(object sender,RoutedEventArgs e) { if (ready) Plan(); }
    void Plan()
    {
        var now=Lot.Now;
        var origin=Target??current;
        Origin.Text=destination!=null?"目的地　"+destination.Name:current==null?"請先在總覽選擇停車場":"目的地　"+current.Label;
        bool valid=int.TryParse(Duration.Text,out var minutes) && minutes is >=1 and <=1440;
        if(origin==null || routedGoal!=GoalKey(origin)) { routes.Clear(); queried.Clear(); }
        bool money=Limit(MaxFee,out var budget);
        bool steps=Limit(MaxWalk,out var limit);
        double sum=DistanceWeight.Value+VacancyWeight.Value+PriceWeight.Value;
        double weight=sum>0?100/sum:0;
        double d=DistanceWeight.Value*weight,v=VacancyWeight.Value*weight,p=PriceWeight.Value*weight;
        var previous=(Choices.SelectedItem as Choice)?.Site.Code;
        candidates=origin==null || !valid || !money || !steps || sum==0? [] : Planner.Rank(lots,origin,now,minutes,Order.SelectedIndex,
            Wet,Radius.SelectedIndex switch {0=>1,1=>3,2=>5,_=>double.MaxValue},d,v,p,fares)
            .Where(c=>budget==int.MaxValue || c.Price<=budget).ToList();
        var list=candidates.Select(c=>c with {Path=routes.GetValueOrDefault(c.Site.Code)})
            .Where(c=>limit==int.MaxValue || c.Path?.Meters<=limit)
            .Where(c=>!comparing || compare.Contains(c.Site.Key)).ToList();
        RouteHint.Text=!steps || !money || sum==0?"請輸入非負整數，至少一項權重需大於零。":
            $"符合 {list.Count} 場　步行已取得 {list.Count(c=>c.Path!=null)} 條 · 按計算查最近 20 場。設定上限時排除未知值，空白不限。";
        if (limit!=int.MaxValue && queried.Count>0)
            RouteHint.Text+=$" 已查 {queried.Count} 場，{queried.Count-routes.Count} 場無路線。";
        Quote.ToolTip=Quote.Text=destination!=null?"以地圖目的地為中心，可在車位地圖清除目的地。":current==null || !valid ? "請輸入 1 至 1440 分鐘" :
            $"本站 {current.State(now)}　費用 {Planner.Money(fares.GetValueOrDefault(current.Key,FareTerms.Default).Bill(current.Fee,Vehicle,now,now.AddMinutes(minutes)))}　｜　"+
            (current.Fee.Length==0?"市府未提供費率":current.Fee);
        Rules.Text=$"同車種有位替代場　距離 {d:0}%、空位 {v:0}%、費用 {p:0}%。未知費率不加分，低價排序僅列可試算場站。"+
            (Wet?" 市區降雨，推定地下場加 15 分。":" 未套用雨天加分。");
        var prices=list.Where(c=>c.Price.HasValue).Select(c=>c.Price!.Value).ToArray();
        Difference.Text=prices.Length>=2?$"可比較 {prices.Length} 場 · 最低 NT$ {prices.Min():N0}，最高 NT$ {prices.Max():N0}，相差 NT$ {prices.Max()-prices.Min():N0}":"可試算場站不足兩場";
        Choices.ItemsSource=list;
        Choices.SelectedItem=list.Find(c=>c.Site.Code==previous)??list.FirstOrDefault();
        Choose.IsEnabled=list.Count>0;
        NoChoice.Visibility=Show(list.Count==0);
        NoChoice.Text=comparing?"選取場站皆不符條件，按「全部結果」返回":limit!=int.MaxValue?"請按計算步行或放寬上限":!valid?"停車時間需在 1 至 1440 分鐘之間":origin is not {Located:true}?
            "請選擇有座標的目的地":"沒有符合條件的替代場，請放大範圍或切換排序";
    }
    void PickChoice(object sender,RoutedEventArgs e)
    {
        if (Choices.SelectedItem is Choice item) FocusSite(item.Site.Code);
    }
    void ShowQr(object sender,RoutedEventArgs e)
    {
        if (current is not { Located:true } site) return;
        QrFor(site);
    }
    void QrFor(Lot site)
    {
        using var stream=new MemoryStream(Planner.Qr(site));
        var bitmap=new BitmapImage();
        bitmap.BeginInit();
        bitmap.StreamSource=stream;
        bitmap.CacheOption=BitmapCacheOption.OnLoad;
        bitmap.EndInit();
        var content=new StackPanel { Margin=new Thickness(20) };
        content.Children.Add(new TextBlock { Text=site.Name, FontSize=17, FontWeight=FontWeights.Bold,
            TextWrapping=TextWrapping.Wrap, MaxWidth=310, HorizontalAlignment=HorizontalAlignment.Center });
        content.Children.Add(new Image { Source=bitmap, Width=bitmap.PixelWidth, Height=bitmap.PixelHeight, Margin=new(0,12,0,12) });
        content.Children.Add(new TextBlock { Text="用手機相機掃描，開啟 Google Maps 行車路線", HorizontalAlignment=HorizontalAlignment.Center });
        new Window { Title="手機導航", Owner=this, WindowStartupLocation=WindowStartupLocation.CenterOwner,
            SizeToContent=SizeToContent.WidthAndHeight, ResizeMode=ResizeMode.NoResize,
            Background=Background,Foreground=Foreground, Content=content }.ShowDialog();
    }
}
