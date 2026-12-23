using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Parking;

internal static class Showcase
{
    internal static readonly bool Enabled=Environment.GetCommandLineArgs().Contains("--demo");
    static readonly Lazy<(DateTime Stamp,List<Lot> Data)[]> samples=new(()=>{
        using var stream=typeof(Showcase).Assembly.GetManifestResourceStream("Parking.Demo")!;
        using var json=JsonDocument.Parse(stream);
        return json.RootElement.EnumerateArray().Select(x=>
            (x.GetProperty("when").GetDateTime(),Feed.Parse(x.GetRawText()))).ToArray();
    });
    internal static DateTime When=>samples.Value[^1].Stamp;
    internal static void Load(Store db)
    {
        foreach(var snap in samples.Value)db.Save(snap.Data,snap.Stamp);
    }
    internal static void Clean(string folder)
    {
        if(!Path.GetFileName(folder).StartsWith("TainanDemo-") ||
            !Path.GetFullPath(folder).StartsWith(Path.GetTempPath(),StringComparison.OrdinalIgnoreCase))return;
        try{File.Delete(Path.Combine(folder,"parking.db"));Directory.Delete(folder,false);}catch(IOException){}
    }
}

public partial class MainWindow
{
    DateTime nextRefresh;
    int palette;
    readonly DispatcherTimer movie=new(){Interval=TimeSpan.FromMilliseconds(950)};
    void SetupModern()
    {
        movie.Tick+=(_,_)=>{
            Timeline.Value=Math.Max(0,Timeline.Value-(Showcase.Enabled?1:movieStep));
            if(Timeline.Value==0)StopPlayback();
        };
    }
    int movieStep=5;
    void PlayTimeline(object sender,RoutedEventArgs e)
    {
        if(movie.IsEnabled){StopPlayback();return;}
        if(Timeline.Value==0)Timeline.Value=Showcase.Enabled?4:60;
        PlayHistory.Content="暫停";movie.Start();
    }
    void StopPlayback()
    {
        movie.Stop();movieStep=5;PlayHistory.Content="播放";
    }
    void Floating()
    {
        bool compact=Viewport.ActualWidth<530 || Viewport.ActualHeight<250;
        FloatCard.Margin=new Thickness(8,0,8,satellite?49:26);
        FloatCard.MaxWidth=compact?Math.Max(90,Viewport.ActualWidth*.42):320;
        FloatCard.Visibility=Show(current?.Located==true && replay==null && MapTab.IsChecked==true && Viewport.ActualHeight>=180);
        if(current is not Lot l)return;
        FloatName.Text=l.Name;
        FloatFree.Text=compact?$"{l.State(Lot.Now)}　{l.Space} 格":$"{l.State(Lot.Now)}　{l.Space} 格　·　{l.TimeText}";
    }
    void CountDown()
    {
        if(Showcase.Enabled)return;
        Countdown.Text=busy || Automatic.IsChecked!=true?"":$"{Math.Clamp((int)Math.Ceiling((nextRefresh-DateTime.UtcNow).TotalSeconds),0,60)} 秒";
    }
    void CountUp(TextBlock block,int value)
    {
        string final=value.ToString("N0");
        if(block.Text==final)return;
        int.TryParse(block.Text.Replace(",",""),out int start);
        block.Text=final;
        if(!SystemParameters.ClientAreaAnimation || !block.IsVisible)return;
        var animation=new StringAnimationUsingKeyFrames{Duration=TimeSpan.FromMilliseconds(340),FillBehavior=FillBehavior.Stop};
        for(int i=0;i<16;i++)
        {
            var at=Math.Round(value-(value-start)*Math.Pow(1-i/16d,3));
            animation.KeyFrames.Add(new DiscreteStringKeyFrame(at.ToString("N0"),KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i*20))));
        }
        block.BeginAnimation(TextBlock.TextProperty,animation);
    }
    void ApplyPalette()
    {
        string[] names=["薄荷","海洋","紫藤"];
        PaletteButton.Content="配色 · "+names[palette];
        Brush Paint(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        var colors=palette switch {
            1=>("#83D5FF","#00588F","#184568","#D0ECFF","#155480","#93DCFF"),
            2=>("#CFB2FF","#6934A7","#473066","#EADBFF","#543986","#DDC6FF"),
            _=>("#60E4C1","#006E61","#174445","#C3F1E4","#126356","#66F2C4")};
        Resources["Mint"]=Paint(light?colors.Item2:colors.Item1);
        Resources["Select"]=Paint(light?colors.Item4:colors.Item3);
        Resources["Brand"]=Paint(colors.Item6);
        UsagePanel.Background=Paint(colors.Item5);UseMeter.Foreground=Paint(colors.Item6);
    }
    void NextPalette(object sender,RoutedEventArgs e)
    {
        palette=(palette+1)%3;ApplyPalette();
        Safely(db=>db.Put("palette",palette.ToString()));
    }
    void StartDemo(object sender,RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--demo"){UseShellExecute=false});
            Tell("離線展示另開視窗，本視窗仍為連線模式。");
        }
        catch(Exception err){Tell("啟動展示失敗　"+err.Message);}
    }
    void OfflineView()
    {
        Title+="　離線展示";
        Connection.Text=$"離線快照 {Lot.Now:yyyy/MM/dd HH:mm:ss}";
        Automatic.IsChecked=false;
        Refresh.IsEnabled=Automatic.IsEnabled=AutoOption.IsEnabled=CheckVersion.IsEnabled=Install.IsEnabled=
            Demo.IsEnabled=Ask.IsEnabled=Locate.IsEnabled=RouteBatch.IsEnabled=FindPlace.IsEnabled=false;
        BackLive.Content="快照";
        WeatherText.Text="離線展示";
        Timeline.Maximum=4;Timeline.TickFrequency=1;Timeline.ToolTip="回看快照中的有效回報";
        Skeleton.Visibility=Visibility.Collapsed;
        Tell("展示資料為市府歷史快照。計時與連線功能停用，展示紀錄關閉後清除。");
    }
}
