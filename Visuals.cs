using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Parking;

public partial class MainWindow
{
    void ShowView()
    {
        bool map = ChartTab.IsChecked != true;
        ViewTitle.Text=map ? heat ? "使用率　綠低 · 黃中 · 紅高" : "附近空位" :
            pie ? "空位與使用中" : current?.Name??"空位趨勢";
        SwitchView.Content=map ? heat?"數字標記":"使用熱圖" : pie?"空位趨勢":"使用比例";
        MapPanel.Visibility = map ? Visibility.Visible : Visibility.Collapsed;
        Chart.Visibility = ChartNote.Visibility = map ? Visibility.Collapsed : Visibility.Visible;
        TimeStrip.Visibility=Show(MapTab.IsChecked==true);
        ReadReplay();
        if (map)
        {
            if (replay!=null) ViewTitle.Text=Showcase.Enabled?"歷史熱圖 · 清單為快照":"歷史熱圖 · 清單維持即時";
            SwitchView.IsEnabled=replay==null;
            DrawMap();
            return;
        }
        SwitchView.IsEnabled=true;
        PauseMap();
        var model = new PlotModel { Background = OxyColor.Parse(light?"#FFFFFF":"#142236"),
            TextColor = OxyColor.Parse(light?"#102E40":"#E6EDF7"), DefaultFont = "Microsoft JhengHei UI",
            DefaultFontSize = 12, TitleFontSize = 15, PlotAreaBorderThickness = new OxyThickness(0),
            Padding = new OxyThickness(7,4,7,25) };
        var now = Lot.Now;
        List<(DateTime Time,int Free)> samples = [];
        try { if (current != null && store != null) samples = store.History(current.Key, now); }
        catch { StoreError(); }
        var future=current==null?null:Planner.Predict(samples,current,now);
        Prediction.ToolTip=Prediction.Text=future==null ? "暫無推估　需最近一小時至少 4 筆、跨度 10 分鐘，最新回報在 10 分鐘內" :
            $"預估空位　15 分後 {future[0]} 格　30 分後 {future[1]} 格　60 分後 {future[2]} 格";
        ShowAnalysis(samples,future,now);
        Ranking.Children.Clear();
        var groups=visible.Where(l=>l.Fresh(now)).GroupBy(l=>National?l.Region:l.Zone)
            .Select(g=>new {Zone=g.Key, Used=1-(double)g.Sum(l=>l.Free!.Value)/g.Sum(l=>l.Total!.Value)})
            .OrderByDescending(g=>g.Used);
        foreach (var district in groups)
        {
            var row=new DockPanel { Margin=new Thickness(0,4,10,5) };
            row.Children.Add(new TextBlock { Text=district.Zone, Width=85 });
            var rate=new TextBlock { Text=$"{district.Used:P1}", Width=72, TextAlignment=TextAlignment.Right };
            DockPanel.SetDock(rate,Dock.Right);
            row.Children.Add(rate);
            row.Children.Add(new ProgressBar { Value=district.Used, Maximum=1, Height=8, BorderThickness=new Thickness(0),
                Foreground=(Brush)FindResource("Mint"), Background=(Brush)FindResource("Input") });
            Ranking.Children.Add(row);
        }
        if (Ranking.Children.Count==0) Ranking.Children.Add(new TextBlock{ Text="無有效車位資料" });
        if (pie)
        {
            var valid = visible.Where(l => l.Fresh(now)).ToList();
            int total = valid.Sum(l => l.Total ?? 0), free = valid.Sum(l => l.Free ?? 0);
            if (total == 0) { model.Title = "沒有可計算的車位"; ChartNote.Text = ""; }
            else
            {
                var donut = new PieSeries { InnerDiameter = .64, Diameter = .97,
                    StartAngle = -90, StrokeThickness = 0, OutsideLabelFormat = null, InsideLabelFormat = null };
                if (free > 0) donut.Slices.Add(new PieSlice("空位",free) { Fill = OxyColor.Parse(light?"#008471":"#52E4C2") });
                if (total > free) donut.Slices.Add(new PieSlice("使用中",total-free) { Fill = OxyColor.Parse("#638BFF") });
                model.Series.Add(donut);
                model.Title = $"篩選範圍使用率　{1.0 - (double)free / total:P1}";
                ChartNote.Text = $"綠色空位 {free:N0} 格　藍色使用中 {total-free:N0} 格　共 {valid.Count} 場";
            }
        }
        else
        {
            model.Title = samples.Count == 0 ? "尚無有效紀錄" : $"最近 24 小時　最新剩餘 {samples.Last().Free} 格";
            ChartNote.Text = samples.Count <= 1 ? "累積兩個不同的資料時間後顯示折線" : $"本機已記錄 {samples.Count} 個時間點，僅含程式執行期間";
            if (samples.Count > 0)
            {
                var line = new LineSeries { Color = OxyColor.Parse(light?"#008471":"#52E4C2"), MarkerType = MarkerType.Circle,
                    MarkerSize = 3, MarkerFill = OxyColor.Parse(light?"#008471":"#52E4C2"), StrokeThickness = 2.5 };
                foreach (var item in samples) line.Points.Add(new DataPoint(DateTimeAxis.ToDouble(item.Time),item.Free));
                var axis = new DateTimeAxis { Position = AxisPosition.Bottom, StringFormat = "HH:mm", IntervalLength = 78 };
                if (samples.Count == 1)
                {
                    axis.Minimum = DateTimeAxis.ToDouble(samples[0].Time.AddMinutes(-3));
                    axis.Maximum = DateTimeAxis.ToDouble(samples[0].Time.AddMinutes(3));
                }
                model.Axes.Add(axis);
                model.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Minimum = 0,
                    Maximum = Math.Max(3,Math.Ceiling(samples.Max(s => s.Free) * 1.18)), MinimumMajorStep = 1,
                    MajorGridlineStyle = LineStyle.Solid, MajorGridlineColor = OxyColor.Parse(light?"#D8E3EF":"#2A4059") });
                model.Series.Add(line);
            }
        }
        Chart.Model = model;
    }

    // OpenStreetMap uses Web Mercator tiles. Draw only the tiles in the visible window.
    static Point Project(Lot lot,int z)
    {
        var scale = 256 * (1 << z);
        return new((lot.Lon!.Value + 180) / 360 * scale,
            (1 - Math.Asinh(Math.Tan(lot.Lat!.Value * Math.PI / 180)) / Math.PI) / 2 * scale);
    }
    static readonly HttpClient Tiles = new() { Timeout = TimeSpan.FromSeconds(9) };
    static readonly SemaphoreSlim Slots = new(3);
    static async Task<BitmapImage?> Tile(int z,int x,int y,bool imagery,Func<bool> needed)
    {
        await Slots.WaitAsync();
        try
        {
            if (!needed()) return null;
            var folder = Path.Combine(Store.Folder,"tiles");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder,$"{z}-{x}-{y}.png");
            byte[] bytes;
            if (!imagery && File.Exists(path) && File.GetLastWriteTimeUtc(path) > DateTime.UtcNow.AddDays(-7))
                bytes = await File.ReadAllBytesAsync(path);
            else
            {
                using var request = new HttpRequestMessage(HttpMethod.Get,imagery?
                    $"https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}":
                    $"https://tile.openstreetmap.org/{z}/{x}/{y}.png");
                request.Headers.UserAgent.ParseAdd("TainanParking/1.0 (+https://github.com/Chenyou0907/TainanParking)");
                using var response = await Tiles.SendAsync(request);
                bytes = await response.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync();
                if(!imagery)await File.WriteAllBytesAsync(path,bytes);
            }
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch { return null; }
        finally { Slots.Release(); }
    }
    readonly Dictionary<(int Z,int X,int Y),Image> cells=new();
    readonly HashSet<Image> fetching=new();
    readonly TranslateTransform overlayOffset=new();
    Point overlayOrigin;

    void DrawMap(bool rebuild=true)
    {
        double w=Viewport.ActualWidth,h=Viewport.ActualHeight;
        Floating();
        var origin=current is {Located:true}?current:MapTab.IsChecked==true?Target:null;
        if (origin?.Key!=focusKey || origin==null)
        {
            PauseMap();
            focusKey=null;
            if (origin is {Located:true} site)
            {
                focusKey=site.Key;
                camera.Set(Project(site,zoom),zoom);
            }
        }
        Recenter.IsEnabled=current?.Located==true;
        ZoomIn.IsEnabled=focusKey!=null && zoom<MapCamera.MaxZoom;
        ZoomOut.IsEnabled=focusKey!=null && zoom>MapCamera.MinZoom;
        if (focusKey==null || w<=0 || h<=0)
        {
            cells.Clear();
            TileLayer.Children.Clear();
            Surface.Children.Clear();
            MapStatus.Text="沒有可顯示的座標";
            return;
        }
        double left=Math.Round(camera.Center.X-w/2), top=Math.Round(camera.Center.Y-h/2);
        if(Showcase.Enabled)MapStatus.Text=$"{zoom} 級 · 離線座標圖";
        else UpdateTiles(left,top,w,h,rebuild);
        var shift=overlayOrigin-new Point(left,top);
        if (!rebuild && Math.Abs(shift.X)<128 && Math.Abs(shift.Y)<128)
        {
            overlayOffset.X=shift.X;
            overlayOffset.Y=shift.Y;
            return;
        }
        // Keep a small margin of local markers. Only visible map tiles are requested.
        Surface.Children.Clear();
        Surface.RenderTransform=overlayOffset;
        overlayOffset.X=overlayOffset.Y=0;
        overlayOrigin=new Point(left,top);
        bool InRange(double x,double y)=>x>=-180 && x<=w+180 && y>=-180 && y<=h+180;
        void Put(UIElement element,double px,double py)
        {
            Canvas.SetLeft(element,px);
            Canvas.SetTop(element,py);
            Surface.Children.Add(element);
        }
        if (MapTab.IsChecked==true && Target is Lot target)
        {
            var pt=Project(target,zoom);
            var r=Geo.Pixels(RangeMeters,target.Lat!.Value,zoom);
            Put(new System.Windows.Shapes.Ellipse{Width=2*r,Height=2*r,Stroke=Brushes.RoyalBlue,
                StrokeThickness=2,Fill=new SolidColorBrush(Color.FromArgb(27,31,96,254)),IsHitTestVisible=false},
                pt.X-left-r,pt.Y-top-r);
            Put(new Border{Background=Brushes.RoyalBlue,Padding=new(6,3,6,3),CornerRadius=new(6),
                Child=new TextBlock{Text="目的地",Foreground=Brushes.White},IsHitTestVisible=false},pt.X-left-25,pt.Y-top-26);
        }
        Overlays(left,top,Put);
        var shown=replay==null?visible:pastLots;
        var when=replay??Lot.Now;
        bool glow=heat || replay!=null;
        if (glow)
        {
            foreach (var lot in shown.Where(l=>l.Located && l.Fresh(when)))
            {
                var pt=Project(lot,zoom);
                if (!InRange(pt.X-left,pt.Y-top)) continue;
                double used=1.0-(double)lot.Free!.Value/lot.Total!.Value;
                double radius=Math.Clamp((12+used*16)*Math.Pow(1.15,zoom-13),10,42);
                var rgb=used>=.85?Colors.Crimson:used>=.6?Colors.Orange:Colors.SeaGreen;
                var fill=new RadialGradientBrush(Color.FromArgb(186,rgb.R,rgb.G,rgb.B),
                    Color.FromArgb(0,rgb.R,rgb.G,rgb.B));
                Put(new System.Windows.Shapes.Ellipse { Width=2*radius,Height=2*radius,Fill=fill,IsHitTestVisible=false },
                    pt.X-left-radius,pt.Y-top-radius);
            }
        }
        var grouped=shown.Where(l=>l.Located && l.Key!=focusKey)
            .GroupBy(l=>{var p=Project(l,zoom);double cell=glow?23:53;
                return (Math.Floor(p.X/cell),Math.Floor(p.Y/cell));});
        var skip=new HashSet<string>();
        foreach(var group in grouped.Where(g=>zoom<=14 && g.Count()>1))
        {
            var pt=Project(group.First(),zoom);
            if(!InRange(pt.X-left,pt.Y-top))continue;
            foreach(var l in group)skip.Add(l.Code);
            var badge=new Border {Tag="#group",CornerRadius=new(13),Padding=new(6,3,6,3),
                BorderBrush=Brushes.White,BorderThickness=new Thickness(1),Background=Brushes.MidnightBlue,
                ToolTip="按一下放大此區域",Child=new TextBlock {Text=group.Count()+"場",Foreground=Brushes.White,FontSize=11}};
            Put(badge,pt.X-left-17,pt.Y-top-12);
        }
        foreach (var lot in shown.Where(l => l.Located && !skip.Contains(l.Code)).OrderBy(l => l.Key == focusKey))
        {
            var point = Project(lot,zoom);
            double x = point.X-left, y = point.Y-top;
            if (!InRange(x,y)) continue;
            var state = lot.State(when);
            var active = lot.Key == focusKey;
            var pin = new Border { BorderBrush = active ? Brushes.White : Brushes.Black,
                BorderThickness = new Thickness(active ? 3 : 1), CornerRadius=new(12), Padding=new(7,2,7,2),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(ColorOf(state))),
                ToolTip = $"{lot.Name}　{state}　{lot.Space}", Cursor=System.Windows.Input.Cursors.Hand,
                Child = new TextBlock { Text = lot.Fresh(when) ? lot.Free.ToString() : "—",
                    Foreground=light ? Brushes.White : Brushes.Black,FontWeight=System.Windows.FontWeights.Bold,FontSize=active ? 15 : 12 } };
            if (glow && !active)
            {
                pin.Child=null;
                pin.Width=pin.Height=9;
                if (lot.Fresh(when))
                {
                    var used=1.0-(double)lot.Free!.Value/lot.Total!.Value;
                    pin.Background=used>=.85?Brushes.Crimson:used>=.6?Brushes.DarkOrange:Brushes.SeaGreen;
                    pin.ToolTip=$"{lot.Name}　使用率 {used:P1}　剩餘 {lot.Space}";
                }
                pin.Padding=new Thickness(0);
                pin.BorderBrush=Brushes.White;
            }
            pin.Tag=lot.Code;
            pin.Measure(new Size(200,80));
            Put(pin,x-pin.DesiredSize.Width/2,y-pin.DesiredSize.Height/2);
        }
    }

    void UpdateTiles(double left,double top,double width,double height,bool retry)
    {
        int n=1<<zoom;
        int firstX=Math.Max(0,(int)Math.Floor(left/256));
        int firstY=Math.Max(0,(int)Math.Floor(top/256));
        int lastX=Math.Min(n,(int)Math.Ceiling((left+width)/256));
        int lastY=Math.Min(n,(int)Math.Ceiling((top+height)/256));
        foreach (var key in cells.Keys.ToArray())
        {
            if (key.Z==zoom && key.X>=firstX && key.X<lastX && key.Y>=firstY && key.Y<lastY) continue;
            TileLayer.Children.Remove(cells[key]);
            cells.Remove(key);
        }
        for (int x=firstX;x<lastX;x++)
        for (int y=firstY;y<lastY;y++)
        {
            var key=(zoom,x,y);
            bool added=!cells.TryGetValue(key,out var image);
            if (image==null)
            {
                image=new Image { Width=256, Height=256, Stretch=Stretch.Fill };
                cells.Add(key,image);
                TileLayer.Children.Add(image);
            }
            Canvas.SetLeft(image,x*256-left);
            Canvas.SetTop(image,y*256-top);
            if ((added || retry) && image.Source==null && fetching.Add(image)) _=FillTile(key,image);
        }
        TileStatus();
    }
    async Task FillTile((int Z,int X,int Y) key,Image image)
    {
        bool Needed()=>ready && Viewport.IsVisible && cells.TryGetValue(key,out var slot) && slot==image;
        // Skip areas crossed briefly during a fast drag or multiple wheel ticks.
        await Task.Delay(90);
        var result=Needed()?await Tile(key.Z,key.X,key.Y,satellite,Needed):null;
        fetching.Remove(image);
        if (!Needed()) return;
        image.Source=result;
        TileStatus();
    }
    void TileStatus()
    {
        string status=cells.Values.Any(fetching.Contains) ? "載入中…" :
            cells.Values.Any(i=>i.Source==null) ? "底圖未完整載入" :
            replay!=null?"回看 · 依現有容量":heat ? "黃 ≥60%　紅 ≥85%" : "數字為空位";
        MapStatus.Text=$"{zoom} 級　{status}";
    }
}
