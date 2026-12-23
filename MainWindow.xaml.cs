using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Parking;

public sealed record Row(Lot Lot, bool Initial, string Title, string Status, string Tint)
{
    public bool Marked { get; set; } = Initial;
}

public partial class MainWindow : Window
{
    private List<Lot> feed = [];
    private List<Lot> lots = [];
    private readonly HashSet<string> marked = [];
    private HashSet<string> stars = [];
    private Store? store;
    private Lot? current;
    private bool changing, busy, ready;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private static readonly string[] Modes = ["全部狀態","有空位","充足","偏少","已滿","過期","異常","僅位置","未回報","未標時"];

    public MainWindow() : this(Showcase.Enabled?Directory.CreateTempSubdirectory("TainanDemo-").FullName:Store.Folder) { }
    public MainWindow(string dataFolder)
    {
        InitializeComponent();
        SetupExperience();
        SetupModern();
        reportsFolder=Path.Combine(dataFolder,"weekly");
        Title += "  " + Releases.Tag;
        VersionText.Text = "臺灣智慧停車與交通決策系統  " + Releases.Tag;
        Width = Math.Min(Width,SystemParameters.WorkArea.Width);
        Height = Math.Min(Height,SystemParameters.WorkArea.Height);
        Loaded += async (_,_) => {
            RegionBox.ItemsSource=Taiwan.Cities;
            RegionBox.SelectedItem=region;
            RegionBox.IsEnabled=!Showcase.Enabled;
            Horizon.ItemsSource=new[]{"15 分鐘後","30 分鐘後","60 分鐘後"};
            Horizon.SelectedIndex=0;
            scrub.Tick+=(_,_)=>{scrub.Stop(); if(ready && MapTab.IsChecked==true)ShowView();};
            MapRange.ItemsSource=new[]{"300 公尺","500 公尺","1 公里","3 公里"};
            MapRange.SelectedIndex=1;
            VehicleBox.ItemsSource=Lot.Types.Values;
            VehicleBox.SelectedIndex=0;
            Order.ItemsSource=new[]{"綜合推薦","距離最近","費用最低","空位最多"};
            Radius.ItemsSource=new[]{"1 公里","3 公里","5 公里","全市"};
            Order.SelectedIndex=0;
            Radius.SelectedIndex=1;
            Mode.ItemsSource = Modes;
            Mode.SelectedIndex = 0;
            try
            {
                store = new Store(dataFolder);
                if(Showcase.Enabled)Showcase.Load(store);
                palette=Math.Clamp(store.Value("palette"),0,2);
                fares=store.Fares();
                stars = store.Stars();
                RestoreArea(store.Last()); ReadEntries(store); ProjectType();
                ApplyTheme(store.Light);
                active=store.Active();
                Threshold.Text=store.Value("low").ToString();
            }
            catch { StoreError(); }
            SetZones();
            ready = true;
            clock.Tick+=(_,_)=>Tick();
            clock.Start();
            Tick();
            Display();
            if(Showcase.Enabled){OfflineView();return;}
            _=AutoInstall();
            timer.Tick += async (_,_) => {
                if (Automatic.IsChecked == true && Taiwan.Sources.ContainsKey(region)) await RefreshAsync();
                else if (!busy) { nextRefresh=DateTime.UtcNow.AddMinutes(1); Connection.Text = Taiwan.Sources.ContainsKey(region)?"暫停自動更新":"離線位置索引"; Display(); }
            };
            timer.Start();
            await RefreshAsync();
        };
        Closed += (_,_) => { ready = false; _=StopPair(); timer.Stop(); toastTimer.Stop(); clock.Stop(); scrub.Stop(); movie.Stop(); pulse.Stop();store?.Dispose();
            if(Showcase.Enabled)Showcase.Clean(dataFolder); };
    }
    string region="臺南市";
    void RestoreArea(List<Lot> items)
    {
        region=items.FirstOrDefault()?.Region??"臺南市";
        feed=items.Where(x=>x.Region==region).ToList();
        RegionBox.SelectedItem=region;
    }
    async void RegionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(ready && RegionBox.SelectedItem is string city && city!=region)await ChangeArea(city);
    }
    async Task ChangeArea(string city)
    {
        if(busy||Showcase.Enabled||!Taiwan.Cities.Contains(city))return;
        region=city;RegionBox.SelectedItem=city;
        StopPlayback();Timeline.Value=0;stopRequest++;stops=[];routes.Clear();queried.Clear();
        feed=[];lots=[];current=null;marked.Clear();focusKey=null;
        weather=null;weatherCheck=default;WeatherText.Text="查詢中…";
        lookupId++;destination=null;track=null;PlaceInput.Clear();PlaceName.Text="右鍵選點，或輸入地標後按搜尋";
        WalkInfo.Text="";VehicleBox.SelectedIndex=0;ClearFilters();SetZones();Display();
        await RefreshAsync();
    }
    void StoreError()
    {
        store?.Dispose();
        store = null;
        Tell("無法存取本機資料庫，本次收藏僅暫存，歷史紀錄暫停");
    }
    void Tell(string message) => Notice.ToolTip = Notice.Text = message;

    void SetZones()
    {
        changing = true;
        var previous = District.SelectedItem as string;
        var zones = lots.Select(x => x.Zone).Distinct().Order().Prepend(region+"全區").ToArray();
        District.ItemsSource = zones;
        District.SelectedIndex = Math.Max(0, Array.IndexOf(zones,previous));
        changing = false;
    }
    async void RefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();
    async Task RefreshAsync()
    {
        if (busy || Showcase.Enabled) return;
        timer.Stop();
        busy = true;
        RegionBox.IsEnabled=false;
        Skeleton.Visibility=Show(feed.Count==0);
        _=UpdateWeather();
        Refresh.IsEnabled = false;
        Connection.Text = "讀取"+region+"…";
        string[] alerts = [];
        try
        {
            List<Lot> fresh;
            bool fallback=false;
            try {fresh=await Task.Run(()=>Taiwan.Load(region));}
            catch(Exception) when(feed.Count==0 && Taiwan.Sources.ContainsKey(region))
            {
                fallback=true;
                fresh=Taiwan.Points(region);
            }
            if (!ready) return;
            var now = Lot.Now;
            alerts = Lot.Alerts(Favorites(feed),Favorites(fresh),stars,now);
            if(store!=null)
            {
                try
                {
                    var low=LowAlerts(Favorites(feed),Favorites(fresh),now,store.Value("low"));
                    if(low.Length>0) alerts=alerts.Select(x=>"有空位　"+x).Concat(low).ToArray();
                    else alerts=alerts.Select(x=>"有空位　"+x).ToArray();
                }
                catch {Tell("無法讀取空位提醒設定");}
            }
            feed=fresh;
            ProjectType();
            if(City.IsVisible)AnimateCity();
            marked.IntersectWith(lots.Select(x => x.Code));
            try { store?.Save(feed, now); } catch { StoreError(); }
            WeeklyIfDue();
            SetZones();
            Connection.SetResourceReference(TextBlock.ForegroundProperty,"Mint");
            Connection.Text = fallback?"連線失敗 · 位置備援":fresh[0].Source==Taiwan.Osm?"離線位置索引":$"連線成功　{now:HH:mm:ss} 取得";
            if (store != null) Tell(fresh[0].Source==Taiwan.Osm?"位置僅供參考，請確認現場開放狀態。":PageHint());
        }
        catch (Exception ex)
        {
            Connection.SetResourceReference(TextBlock.ForegroundProperty,"Amber");
            Connection.Text = lots.Count == 0 ? "無法連線" : "更新失敗，顯示上次資料";
            Notify($"請稍後重新整理。{ex.Message}");
        }
        finally { if(ready){nextRefresh=DateTime.UtcNow.AddMinutes(1);CountDown();timer.Start();} busy = false; RegionBox.IsEnabled=true; Refresh.IsEnabled = true; Skeleton.Visibility=Visibility.Collapsed; }
        Display();
        if(hubStatus!=null && Sheet.IsVisible && SheetBody.Children.Contains(hubStatus))OpenHub(this,new RoutedEventArgs());
        if (alerts.Length > 0)
        {
            Notify("收藏提醒　" + string.Join("、", alerts));
            System.Media.SystemSounds.Asterisk.Play();

        }
    }

    string ColorOf(string state) => light ? state switch
    {
        "充足"=>"#007559","偏少"=>"#934900","已滿"=>"#BC324A",_=>"#596B82"
    } : state switch
    {
        "充足" => "#52E4C2", "偏少" => "#FFBE62", "已滿" => "#FF8086", _ => "#A5B3C8"
    };
    void FilterChanged(object sender, RoutedEventArgs e)
    {
        if (ready && !changing) Display();
    }
    private List<Lot> visible = [];
    void Display(string? preferred = null)
    {
        changing = true;
        var now = Lot.Now;
        var query = Search.Text.Trim();
        Hint.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        visible = lots.Where(x => Within(x) && (District.SelectedIndex <= 0 || x.Zone == (string)District.SelectedItem)
            && (StarsTab.IsChecked != true || stars.Contains(x.Key))
            && (Mode.SelectedIndex switch {
                 <= 0 => true, 1 => x.Fresh(now) && x.Free > 0, _ => x.State(now) == (string)Mode.SelectedItem })
            && (x.Name + x.Address + x.Zone + x.Code).Contains(query,StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Fresh(now)).ThenByDescending(x => x.Free).ThenBy(x=>x.Code).ToList();
        var good = visible.Where(x => x.Fresh(now)).ToList();
        int capacity=good.Sum(x=>x.Total!.Value), free=good.Sum(x=>x.Free!.Value);
        Usage.Text=capacity==0?"—":$"{1d-(double)free/capacity:P1}";
        ValidText.Text=$"有效 {good.Count} 場 · 共 {capacity:N0} 格";
        UseMeter.Value=capacity==0?0:100d*(capacity-free)/capacity;
        ExportReport.IsEnabled=visible.Count>0;
        CountText.Text = visible.Count.ToString("N0");
        RegionNote.Text=(feed.FirstOrDefault()?.Source??region)+"　僅統計有效回報";
        if(good.Count>0)CountUp(FreeText,free);
        else {FreeText.BeginAnimation(TextBlock.TextProperty,null);FreeText.Text="—";}
        FullText.Text = good.Count==0?"—":good.Count(x => x.Free == 0).ToString();
        BadText.Text = (visible.Count - good.Count).ToString();
        var rows = visible.Select(x => new Row(x,marked.Contains(x.Code),
            (stars.Contains(x.Key) ? "★ " : "") + x.Name,x.State(now),ColorOf(x.State(now)))).ToList();
        Table.ItemsSource = rows;
        var previousCode=current?.Code;
        var focus = rows.Find(r => r.Lot.Code == (preferred ?? current?.Code)) ?? rows.FirstOrDefault();
        Table.SelectedItem = focus;
        current = focus?.Lot;
        if (focus != null && (preferred != null || current?.Code!=previousCode)) Table.ScrollIntoView(focus);
        Empty.Text = lots.Count == 0 ? "沒有可用資料，請重新整理" : StarsTab.IsChecked==true ? "沒有符合條件的收藏，請在總覽加入收藏" : "查無結果，請調整篩選條件";
        Empty.Visibility = rows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        changing = false;
        UpdateCount();
        ShowLot();
    }

    void TableChanged(object sender, SelectionChangedEventArgs e)
    {
        if (changing || !ready) return;
        current = (Table.SelectedItem as Row)?.Lot;
        ShowLot();
    }

    void ShowLot()
    {
        if (WalkButton.Tag as string!=current?.Key){WalkInfo.Text="";track=null;}
        WalkButton.Tag=current?.Key;
        WalkButton.IsEnabled=!Showcase.Enabled && Target!=null && current?.Located==true;
        AreaInfo.Text=$"範圍內 {visible.Count} 場";
        OtherLots.Children.Clear();
        Details.Visibility = current == null ? Visibility.Hidden : Visibility.Visible;
        if (current is Lot lot)
        {
            var now = Lot.Now;
            LotName.ToolTip = LotName.Text = lot.Name;
            Address.Text = lot.Address;
            Favorite.Content = stars.Contains(lot.Key) ? "★ 已收藏" : "☆ 收藏";
            Scan.IsEnabled=lot.Located;
            Navigate.IsEnabled=lot.Located && !Showcase.Enabled;
            Info.Text = lot.StaticOnly?(lot.Total>0?$"僅位置　登記容量 {lot.Total} 格 · 空位未知":"僅位置　空位未知"):$"{lot.State(now)}　剩餘 {lot.Space} 格　{lot.Updated:yyyy/MM/dd HH:mm:ss}";
            Info.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(ColorOf(lot.State(now))));
            Rate.ToolTip = Rate.Text = lot.Fee.Length > 0 ? lot.Fee : "市府未提供費率，請依現場公告";
            foreach (var candidate in Lot.Nearby(lots,lot,now))
            {
                var line = new DockPanel();
                var dist = new TextBlock { Text = $"直線 {candidate.Distance(lot):0.00} km    剩 {candidate.Free} 格",
                    Foreground = (Brush)FindResource("Mint"), FontSize = 13 };
                DockPanel.SetDock(dist,Dock.Right);
                line.Children.Add(dist);
                line.Children.Add(new TextBlock { Text = candidate.Name, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0,0,8,0) });
                var button = new Button { ToolTip = candidate.Address, Background = Brushes.Transparent, Padding = new(0,5,0,5),
                    Margin = new(0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                line.SetBinding(WidthProperty,new System.Windows.Data.Binding("ActualWidth") {
                    Source = OtherLots, Mode = System.Windows.Data.BindingMode.OneWay });
                button.Content = line;
                button.Click += (_,_) => {
                    FocusSite(candidate.Code);
                    Tell("已切換至附近停車場，並清除清單篩選。");
                };
                OtherLots.Children.Add(button);
            }
            if (OtherLots.Children.Count == 0) OtherLots.Children.Add(new TextBlock { Text="沒有可比較的座標或可用場站" });
        }
        RenderPage();
    }
    void ToggleStar(object sender, RoutedEventArgs e)
    {
        if (current == null) return;
        var code = current.Key;
        bool add = stars.Add(code);
        if (!add) stars.Remove(code);
        Notify(add ? "已收藏。執行期間，從已滿轉為有空位時會提醒。" : "已取消收藏");
        try { store?.Star(code,add); } catch { StoreError(); }
        Display();
    }
    void Mark(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: Row row } box) return;
        row.Marked = box.IsChecked == true;
        if (row.Marked) marked.Add(row.Lot.Code); else marked.Remove(row.Lot.Code);
        UpdateCount();
    }
    void UpdateCount()
    {
        Csv.IsEnabled = Json.IsEnabled = marked.Count > 0;
        SelectedCount.Text = $"已選 {marked.Count} 筆";
    }
    void SelectVisible(object sender, RoutedEventArgs e)
    {
        marked.UnionWith(visible.Select(x => x.Code));
        Display();
    }
    void Unselect(object sender, RoutedEventArgs e)
    {
        marked.Clear(); Display();
    }
    void SaveClick(object sender, RoutedEventArgs e)
    {
        string type = sender == Json ? "json" : "csv";
        var selected = marked.ToHashSet();
        var source = lots;
        var time = Lot.Now;
        var dialog = new SaveFileDialog { Filter = $"{type.ToUpperInvariant()} (*.{type})|*.{type}",
            FileName = $"{region}停車_{time:yyyyMMdd_HHmm}.{type}", DefaultExt = "." + type };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (!string.Equals(Path.GetExtension(dialog.FileName), "." + type, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"請使用 .{type} 副檔名");
            Export.Write(dialog.FileName,source,selected,time);
            Notify($"已匯出 {selected.Count} 筆至 {Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception ex) { Tell("無法匯出　" + ex.Message); }
    }
    void Open(string url)
    {
        if(Showcase.Enabled){Tell("離線展示不開啟外部服務");return;}
        try { Process.Start(new ProcessStartInfo(url){UseShellExecute = true}); }
        catch (Exception ex) { Tell("無法開啟瀏覽器　" + ex.Message); }
    }
    void Directions(object sender, RoutedEventArgs e)
    {
        if (current is { Located: true } x)
            Open(x.Route);
    }
    void Credit(object sender, RoutedEventArgs e) => Open("https://www.openstreetmap.org/copyright");
}
