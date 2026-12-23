using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Parking;

public partial class MainWindow
{
    bool folded;
    int unread;
    readonly DispatcherTimer toastTimer=new(){Interval=TimeSpan.FromSeconds(5)};
    void SetupExperience()
    {
        toastTimer.Tick+=(_,_)=>{Toast.Visibility=Visibility.Collapsed;toastTimer.Stop();};
        using var file=typeof(MainWindow).Assembly.GetManifestResourceStream("Parking.Versions")!;
        using var reader=new StreamReader(file);
        var log=reader.ReadToEnd().Replace("\r","");
        foreach(Match m in Regex.Matches(log,@"## \[(v[\d.]+)\]\([^)]+\)　([^\n]+)\n\n([^\n]+)"))
        {
            var title=new TextBlock{Text=m.Groups[1].Value+"　"+m.Groups[2].Value,Margin=new(0,6,0,2)};
            title.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
            ReleaseEntries.Children.Add(title);
            ReleaseEntries.Children.Add(new TextBlock{Text=m.Groups[3].Value,FontWeight=FontWeights.Normal,
                Style=(Style)FindResource("Description")});
        }
        Events.Children.Add(new TextBlock{Text="本次執行尚無通知",Tag="empty"});
    }
    void ToggleSidebar(object sender,RoutedEventArgs e)
    {
        folded=!folded;
        double end=folded?0:158;
        var from=Sidebar.ActualWidth;
        Sidebar.Width=end;
        Sidebar.IsEnabled=!folded;
        Sidebar.BeginAnimation(WidthProperty,new DoubleAnimation(from,end,TimeSpan.FromMilliseconds(205)){
            EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
    }
    void Notify(string text)
    {
        Tell(text);
        if(Events.Children.Count>0 && Events.Children[0] is TextBlock { Tag:"empty" })Events.Children.Clear();
        var line=new TextBlock {Text=$"{Lot.Now:HH:mm}　{text}",TextWrapping=TextWrapping.Wrap,Margin=new(0,8,7,8)};
        Events.Children.Insert(0,line);
        if(Events.Children.Count>50)Events.Children.RemoveAt(50);
        if(Inbox.Visibility==Visibility.Visible)return;
        InboxButton.Content=$"通知中心（{++unread}）";
        ToastText.Text=text;
        Toast.Visibility=Visibility.Visible;
        toastTimer.Stop();toastTimer.Start();
    }
    void ShowInbox(object sender,MouseButtonEventArgs e)=>OpenInbox(sender,e);
    void OpenInbox(object sender,RoutedEventArgs e)
    {
        unread=0;
        InboxButton.Content="通知中心";
        Toast.Visibility=Visibility.Collapsed;
        Inbox.Visibility=Show(Inbox.Visibility!=Visibility.Visible);
    }
    void ClearInbox(object sender,RoutedEventArgs e)
    {
        Events.Children.Clear();
        Events.Children.Add(new TextBlock{Text="本次執行尚無通知",Tag="empty"});
    }

    // Animate the outgoing frame about the pointer while the new visible tiles load.
    void AnimateZoom(int before,Vector delta)
    {
        if (!SystemParameters.ClientAreaAnimation || Viewport.ActualWidth<1 || Viewport.ActualHeight<1)return;
        int w=(int)Viewport.ActualWidth,h=(int)Viewport.ActualHeight;
        var snapshot=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        snapshot.Render(Viewport);
        ZoomFrame.Source=snapshot;
        var scale=new ScaleTransform(1,1,w/2d+delta.X,h/2d+delta.Y);
        ZoomFrame.RenderTransform=scale;
        var ease=new QuadraticEase{EasingMode=EasingMode.EaseOut};
        var expand=new DoubleAnimation(1,Math.Pow(2,zoom-before),TimeSpan.FromMilliseconds(220)){EasingFunction=ease};
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,expand);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,expand);
        var fade=new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(160)){BeginTime=TimeSpan.FromMilliseconds(115)};
        fade.Completed+=(_,_)=>{if(ZoomFrame.Source==snapshot)ZoomFrame.Source=null;};
        ZoomFrame.Opacity=1;
        ZoomFrame.BeginAnimation(OpacityProperty,fade);
    }
    void ReportClick(object sender,RoutedEventArgs e)
    {
        var data=visible.ToArray();
        if(data.Length==0){Notify("請先選擇有資料的範圍");return;}
        var when=Lot.Now;
        var file=new SaveFileDialog {Filter="PDF 文件|*.pdf",DefaultExt=".pdf",
            FileName=$"{region}停車分析_{when:yyyyMMdd_HHmm}_{data[0].Kind}.pdf"};
        if(file.ShowDialog(this)!=true)return;
        try
        {
            ParkingReport.Save(file.FileName,data,when);
            Notify($"已輸出 {data.Length} 場分析報表　"+Path.GetFileName(file.FileName));
        }
        catch(Exception ex){Notify("無法輸出分析報表　"+ex.Message);}
    }
}
