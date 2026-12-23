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
    void TabChanged(object sender,RoutedEventArgs e) { if (ready) ShowView(); }
    void MapResized(object sender,SizeChangedEventArgs e) { if (ready && MapTab.IsChecked == true) ShowView(); }
    int zoom = 15, generation;
    void Zoom(object sender,RoutedEventArgs e)
    {
        zoom = Math.Clamp(zoom + ((sender as Button)?.Content.ToString() == "+" ? 1 : -1),11,18);
        ShowView();
    }
    void ShowView()
    {
        int version = ++generation;
        bool map = MapTab.IsChecked == true;
        MapPanel.Visibility = map ? Visibility.Visible : Visibility.Collapsed;
        Chart.Visibility = ChartNote.Visibility = map ? Visibility.Collapsed : Visibility.Visible;
        if (map) { _ = DrawMap(version); return; }
        var model = new PlotModel { Background = OxyColor.Parse("#152236"),
            TextColor = OxyColor.Parse("#E6EDF7"), DefaultFont = "Microsoft JhengHei UI",
            DefaultFontSize = 12, TitleFontSize = 15, PlotAreaBorderThickness = new OxyThickness(0),
            Padding = new OxyThickness(7,4,7,25) };
        var now = Lot.Now;
        if (PieTab.IsChecked == true)
        {
            var valid = visible.Where(l => l.Fresh(now)).ToList();
            int total = valid.Sum(l => l.Total ?? 0), free = valid.Sum(l => l.Free ?? 0);
            if (total == 0) { model.Title = "沒有可計算的車位"; ChartNote.Text = ""; }
            else
            {
                var donut = new PieSeries { InnerDiameter = .64, Diameter = .97,
                    StartAngle = -90, StrokeThickness = 0, OutsideLabelFormat = null, InsideLabelFormat = null };
                if (free > 0) donut.Slices.Add(new PieSlice("空位",free) { Fill = OxyColor.Parse("#52E4C2") });
                if (total > free) donut.Slices.Add(new PieSlice("使用中",total-free) { Fill = OxyColor.Parse("#638BFF") });
                model.Series.Add(donut);
                model.Title = $"篩選範圍使用率　{1.0 - (double)free / total:P1}";
                ChartNote.Text = $"綠色空位 {free:N0} 格　藍色使用中 {total-free:N0} 格　共 {valid.Count} 場";
            }
        }
        else
        {
            List<(DateTime Time,int Free)> samples = [];
            try { if (current != null && store != null) samples = store.History(current.Code, now); }
            catch { StoreError(); }
            model.Title = samples.Count == 0 ? "尚無有效紀錄" : $"最近 24 小時　最新剩餘 {samples.Last().Free} 格";
            ChartNote.Text = samples.Count <= 1 ? "累積兩個不同的資料時間後顯示折線" : $"本機已記錄 {samples.Count} 個時間點，僅含程式執行期間";
            if (samples.Count > 0)
            {
                var line = new LineSeries { Color = OxyColor.Parse("#52E4C2"), MarkerType = MarkerType.Circle,
                    MarkerSize = 3, MarkerFill = OxyColor.Parse("#52E4C2"), StrokeThickness = 2.5 };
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
                    MajorGridlineStyle = LineStyle.Solid, MajorGridlineColor = OxyColor.Parse("#2A4059") });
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
    static async Task<BitmapImage?> Tile(int z,int x,int y)
    {
        await Slots.WaitAsync();
        try
        {
            var folder = Path.Combine(Store.Folder,"tiles");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder,$"{z}-{x}-{y}.png");
            byte[] bytes;
            if (File.Exists(path) && File.GetLastWriteTimeUtc(path) > DateTime.UtcNow.AddDays(-7))
                bytes = await File.ReadAllBytesAsync(path);
            else
            {
                using var request = new HttpRequestMessage(HttpMethod.Get,$"https://tile.openstreetmap.org/{z}/{x}/{y}.png");
                request.Headers.UserAgent.ParseAdd("TainanParking/1.0 (+https://github.com/Chenyou0907/TainanParking)");
                using var response = await Tiles.SendAsync(request);
                bytes = await response.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync();
                await File.WriteAllBytesAsync(path,bytes);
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
    async Task DrawMap(int version)
    {
        await Task.Delay(180);
        if (version != generation || !ready) return;
        Surface.Children.Clear();
        double w = Surface.ActualWidth, h = Surface.ActualHeight;
        if (current is not { Located: true } focus || w <= 0 || h <= 0)
        { MapStatus.Text = "沒有可顯示的座標"; return; }
        var center = Project(focus,zoom);
        double left = Math.Round(center.X - w / 2), top = Math.Round(center.Y - h / 2);
        void Put(UIElement element,double px,double py)
        {
            Canvas.SetLeft(element,px);
            Canvas.SetTop(element,py);
            Surface.Children.Add(element);
        }
        MapStatus.Text = "載入地圖中…";
        var jobs = new List<Task<bool>>();
        async Task<bool> Load(Image image,int z,int x,int y)
        {
            var result = await Tile(z,x,y);
            if (version == generation) image.Source = result;
            return result != null;
        }
        for (int x = (int)(left/256); x*256 < left+w; x++)
        for (int y = (int)(top/256); y*256 < top+h; y++)
        {
            var image = new Image { Width=256, Height=256, Stretch=Stretch.Fill };
            Put(image,x*256-left,y*256-top);
            jobs.Add(Load(image,zoom,x,y));
        }
        foreach (var lot in visible.Where(l => l.Located).OrderBy(l => l.Code == focus.Code))
        {
            var point = Project(lot,zoom);
            double x = point.X-left, y = point.Y-top;
            if (x < 0 || x > w || y < 0 || y > h) continue;
            var state = lot.State(Lot.Now);
            var active = lot.Code == focus.Code;
            var pin = new Border { BorderBrush = active ? Brushes.White : Brushes.Black,
                BorderThickness = new Thickness(active ? 3 : 1), CornerRadius=new(12), Padding=new(7,2,7,2),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(ColorOf(state))),
                ToolTip = $"{lot.Name}　{state}　{lot.Space}", Cursor=System.Windows.Input.Cursors.Hand,
                Child = new TextBlock { Text = lot.Fresh(Lot.Now) ? lot.Free.ToString() : "—",
                    Foreground=Brushes.Black,FontWeight=System.Windows.FontWeights.Bold,FontSize=active ? 15 : 12 } };
            pin.MouseLeftButtonDown += (_,_) => Display(lot.Code);
            pin.Measure(new Size(200,80));
            Put(pin,x-pin.DesiredSize.Width/2,y-pin.DesiredSize.Height/2);
        }
        var loaded = await Task.WhenAll(jobs);
        if (version == generation) MapStatus.Text = loaded.All(ok => ok)
            ? "數字為空位　灰色待確認" : "底圖未完整載入";
    }
}
