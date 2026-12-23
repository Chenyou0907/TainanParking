using System.Windows;
using System.Windows.Controls;

namespace Parking;

public partial class MainWindow
{
    void Feedback(object sender,RoutedEventArgs e)=>Safely(db=>{
        if(current==null)return;
        var site=current;
        var now=Lot.Now;
        var rows=db.History(site.Key,now).Where(x=>x.Time<=now).ToArray();
        OpenSheet(site.Name);
        Line("資料判讀",true);
        Line($"{site.Kind}　{site.State(now)}　更新 {site.TimeText}");
        Line(site.Conflicting?"場名與汽車欄位可能衝突，智慧助理略過此場，請核對現場標示。":
            !site.Fresh(now)?"回報異常或過期，不納入推薦。":
            rows.Length<4?"本次回報有效，歷史筆數不足以判讀穩定度。":
            $"本次回報有效。近 24 小時 {rows.Length} 筆，平均更新間距 {(rows[^1].Time-rows[0].Time).TotalMinutes/(rows.Length-1):0.#} 分鐘。");
        if(rows.Length>=4)Line($"近 24 小時滿位 {rows.Count(x=>x.Free==0)} 筆，佔 {rows.Average(x=>x.Free==0?1d:0):P1}。這是有效觀測的比例，無法代表到場時機率。");
        Line("我的評價",true);
        string key="review:"+site.Key;
        var stars=new ComboBox{ItemsSource=new[]{"未評分","★","★★","★★★","★★★★","★★★★★"},
            SelectedIndex=Math.Clamp(db.Value(key),0,5)};
        var note=new TextBox{Text=db.Setting("remark:"+site.Key)??"",MaxLength=240,MinHeight=75,
            Margin=new(0,10,0,4),TextWrapping=TextWrapping.Wrap};
        SheetBody.Children.Add(stars);SheetBody.Children.Add(note);
        Line("依場站與車種儲存在本機。可記錄出入口、照明或付款方式。");
        ActionButton("儲存評價",(_,_)=>Safely(d=>{
            d.Put(key,stars.SelectedIndex.ToString());d.Put("remark:"+site.Key,note.Text);
            CloseSheet(this,e);Notify("已儲存個人評價");
        }));
    });
}
