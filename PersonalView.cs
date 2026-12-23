using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Parking;
public partial class MainWindow
{
    long noteId;
    byte[]? picture;
    string? budgetKey, lastExceeded;
    static string MonthKey(DateTime dt)=>dt.ToString("'budget-'yyyyMM");
    internal static string[] LowAlerts(IEnumerable<Lot> old,IEnumerable<Lot> items,DateTime now,int limit)
    {
        if(limit<=0)return [];
        var above=old.Where(x=>x.Fresh(now)&&x.Free>limit).Select(x=>x.Key).ToHashSet();
        return items.Where(x=>above.Contains(x.Key)&&x.Fresh(now)&&x.Free<=limit)
            .Select(x=>$"{x.Name}（{x.Kind}）剩 {x.Free} 格").ToArray();
    }
    void Safely(Action<Store> action)
    {
        if(store==null){Tell("資料庫暫時無法使用");return;}
        try {action(store);}
        catch(Exception ex){Tell("操作未完成　"+ex.Message);}
    }
    void SetThreshold(object sender,RoutedEventArgs e)=>Safely(db=>{
        if(!int.TryParse(Threshold.Text,out int n)||n<0){Tell("請填入非負整數");return;}
        db.Put("low",n.ToString());
        Tell(n==0?"低空位通知已關閉":$"收藏場降至 {n} 格以下時通知");
    });
    void SaveBudget(object sender,RoutedEventArgs e)=>Safely(db=>{
        if(!int.TryParse(Budget.Text,out int n)||n<0){Tell("預算必須為非負整數");return;}
        db.Put(MonthKey(month),n.ToString());
        budgetKey=null;
        ReadMonth();
        Tell(BudgetState.Text);
    });
    void Spending(List<Trip> rows,long total)
    {
        string id=MonthKey(month);
        int limit=store!.Value(id);
        if(budgetKey!=id){budgetKey=id;Budget.Text=limit.ToString();}
        bool over=limit>0 && total>limit;
        BudgetState.Text=limit==0?"本月尚未設定預算":over?$"超出預算 NT$ {total-limit:N0}":$"剩餘預算 NT$ {limit-total:N0}";
        BudgetState.Foreground=BudgetMeter.Foreground=(Brush)FindResource(over?"Amber":"Mint");
        BudgetMeter.Value=limit<=0?0:Math.Min(100,100d*total/limit);
        string warning=id+":"+limit+":"+total;
        if(over && lastExceeded!=warning)Notify(BudgetState.Text);
        lastExceeded=over?warning:null;
        Costs.Children.Clear();
        foreach(var group in rows.Where(t=>t.Paid!=null).GroupBy(t=>t.Name)
            .Select(g=>(Name:g.Key,Sum:g.Sum(t=>(long)t.Paid!.Value))).OrderByDescending(x=>x.Sum))
        {
            Costs.Children.Add(new TextBlock {Text=$"{group.Name}　NT$ {group.Sum:N0}",TextWrapping=TextWrapping.Wrap});
            Costs.Children.Add(new ProgressBar {Height=7,BorderThickness=new Thickness(0),Margin=new(0,5,0,10),
                Foreground=(Brush)FindResource("Mint"),Background=(Brush)FindResource("Input"),
                Value=total>0?100d*group.Sum/total:0});
        }
        if(Costs.Children.Count==0)Costs.Children.Add(new TextBlock{Text="尚無實付紀錄"});
    }
    void PlaceMenu(object sender,RoutedEventArgs e)=>Safely(db=>{
        var menu=new ContextMenu {PlacementTarget=SavedMenu,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        var save=new MenuItem {Header="儲存目前目的地",IsEnabled=destination!=null};
        save.Click+=(_,_)=>Safely(s=>{
            if(destination is not Place place)return;
            string label=Microsoft.VisualBasic.Interaction.InputBox("地點名稱","儲存目的地",place.Name.Split(',')[0]).Trim();
            if(label.Length==0)return;
            s.SavePlace(place with{Name=label});
            Tell("已儲存 "+label);
        });
        menu.Items.Add(save);
        foreach(var place in db.Places())
        {
            var item=new MenuItem {Header=place.Name};
            var go=new MenuItem {Header="前往"};
            go.Click+=(_,_)=>SetPlace(new Place(place.Name,place.Latitude,place.Longitude));
            var remove=new MenuItem {Header="移除"};
            remove.Click+=(_,_)=>Safely(s=>{s.Forget(place.Id);Tell("已移除 "+place.Name);});
            item.Items.Add(go);item.Items.Add(remove);
            menu.Items.Add(item);
        }
        menu.IsOpen=true;
    });

    static BitmapImage DecodePhoto(byte[] data)
    {
        using var stream=new MemoryStream(data);
        var bitmap=new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption=BitmapCacheOption.OnLoad;
        bitmap.StreamSource=stream;
        bitmap.DecodePixelWidth=1100;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
    void SetPhoto(byte[]? data)
    {
        Photo.Source=data==null?null:DecodePhoto(data);
        picture=data;
        NoPhoto.Visibility=Show(data==null);
    }
    void EditCar(object sender,RoutedEventArgs e)=>Safely(db=>{
        var row=sender==ActiveNote?active:Trips.SelectedItem as Trip;
        if(row==null){Tell("請先選取紀錄，或開始停車計時");return;}
        var note=db.Note(row.Id);
        noteId=row.Id;
        NoteTitle.Text=row.Name+"　"+row.Start.ToString("MM/dd HH:mm");
        FloorBox.Text=note.Level;AreaBox.Text=note.Area;SpotBox.Text=note.Space;MemoBox.Text=note.Memo;
        SetPhoto(note.Photo);
        NoteDialog.Visibility=Visibility.Visible;
        Sidebar.IsEnabled=false;
        FloorBox.Focus();
    });
    void PickPhoto(object sender,RoutedEventArgs e)
    {
        var file=new OpenFileDialog{Filter="相片|*.jpg;*.jpeg;*.png"};
        if(file.ShowDialog(this)!=true)return;
        try
        {
            if(new FileInfo(file.FileName).Length>12*1024*1024)throw new IOException("請選擇 12 MB 以內的圖片");
            var image=DecodePhoto(File.ReadAllBytes(file.FileName));
            var encoder=new JpegBitmapEncoder {QualityLevel=86};
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream=new MemoryStream();
            encoder.Save(stream);
            SetPhoto(stream.ToArray());
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"無法開啟照片");}
    }
    void ClearPhoto(object sender,RoutedEventArgs e)=>SetPhoto(null);
    void CancelNote(object sender,RoutedEventArgs e)
    {
        NoteDialog.Visibility=Visibility.Collapsed;
        Sidebar.IsEnabled=true;
        SetPhoto(null);
    }
    void SaveNote(object sender,RoutedEventArgs e)=>Safely(db=>{
        db.Note(noteId,new(FloorBox.Text,AreaBox.Text,SpotBox.Text,MemoBox.Text,picture));
        CancelNote(sender,e);
        Tell("車位與備註已保存在本機");
    });
    void LocalBackup(object sender,RoutedEventArgs e)=>Safely(db=>{
        var dialog=new SaveFileDialog{Filter="SQLite 備份|*.db",FileName=$"停車備份_{Lot.Now:yyyyMMdd_HHmmss}.db"};
        if(dialog.ShowDialog(this)!=true)return;
        db.Backup(dialog.FileName);
        Notify("備份完成　"+dialog.FileName);
    });
    void LocalRestore(object sender,RoutedEventArgs e)=>Safely(db=>{
        if(pair!=null){Tell("請先停止手機連動");return;}
        if(active!=null || busy){Tell("請先結束計時並等候更新完成");return;}
        var dialog=new OpenFileDialog{Filter="SQLite 備份|*.db"};
        if(dialog.ShowDialog(this)!=true)return;
        if(MessageBox.Show(this,"確定還原這份備份？目前資料會先另存，再以備份內容取代。","還原本機資料",
            MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(busy || db.Active()!=null){Tell("更新中或計時尚未結束，請稍後再試");return;}
        var path=db.Restore(dialog.FileName);
        palette=Math.Clamp(db.Value("palette"),0,2);
        ApplyTheme(db.Light);
        fares=db.Fares(); ReadEntries(db);
        stars=db.Stars();
        active=db.Active();
        sounded=false;
        budgetKey=null;
        marked.Clear();
        Threshold.Text=db.Value("low").ToString();
        Paid.Clear();
        RestoreArea(db.Last());
        ProjectType();
        SetZones();
        Connection.Text="已還原快照，請重新整理";
        Display();
        Notify("還原完成。原始資料保存在 "+path);
    });
}
