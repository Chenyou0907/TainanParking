using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Parking;

public partial class MainWindow
{
    void AreaSheet(object sender,RoutedEventArgs e)
    {
        OpenSheet("全臺停車場資料覆蓋");
        Line($"{region}　已載入 {feed.Count:N0} 場　{Lot.Types[Vehicle]}有效 {lots.Count(l=>l.Fresh(Lot.Now)):N0} 場",true);
        Line($"下列數字是位置索引筆數，共 {Taiwan.Cities.Sum(Taiwan.PointCount):N0} 筆。點選縣市優先讀取官方資料，兩種來源不相加。");
        var grid=new UniformGrid{Columns=4};
        SheetBody.Children.Add(grid);
        foreach(var name in Taiwan.Cities)
        {
            var b=new Button{Content=$"{name}   {Taiwan.PointCount(name):N0}\n{Taiwan.Coverage(name)}",
                Margin=new(3),Padding=new(8,6,8,6),HorizontalContentAlignment=HorizontalAlignment.Left,
                ToolTip=Taiwan.Link(name),IsEnabled=!Showcase.Enabled};
            if(name==region)b.SetResourceReference(Control.ForegroundProperty,"Mint");
            b.Click+=async (_,_)=>{
                if(busy){Notify("請等目前讀取完成");return;}
                CloseSheet(this,e);
                Home.IsChecked=true;
                await ChangeArea(name);
            };
            grid.Children.Add(b);
        }
        Line(Taiwan.Osm+"　位置可能重複或缺漏，請依現場公告。");
    }
}
