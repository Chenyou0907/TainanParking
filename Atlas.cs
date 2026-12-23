using System.Windows;
using System.Windows.Controls;

namespace Parking;

internal static class Atlas
{
    internal static readonly Dictionary<string,double[][][]> Shapes=Taiwan.Resource<Dictionary<string,double[][][]>>("Regions");
    static readonly Lazy<Lot[]> All=new(()=>Taiwan.Cities.SelectMany(Taiwan.Points).ToArray());
    public static string? At(double lat,double lon)
    {
        // Resolve the enclosed cities before their surrounding counties.
        foreach(var city in Taiwan.Cities.OrderByDescending(x=>x=="臺北市"||x=="嘉義市"))
        foreach(var ring in Shapes[city])
        {
            bool inside=false;
            var prev=ring[^1];
            foreach(var p in ring)
            {
                if((p[1]>lat)!=(prev[1]>lat)&&lon<(prev[0]-p[0])*(lat-p[1])/(prev[1]-p[1])+p[0])inside=!inside;
                prev=p;
            }
            if(inside)return city;
        }
        return null;
    }
    internal static IEnumerable<Lot> Index=>All.Value;
    public static Lot[] Find(string text)
    {
        string[] terms=text.Trim().Replace('台','臺').Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(terms.Length==0)return [];
        return All.Value.Where(l=>{
            var s=(l.Region+l.Name+l.Address+l.Code).Replace('台','臺');
            return terms.All(t=>s.Contains(t,StringComparison.OrdinalIgnoreCase));
        }).OrderBy(x=>x.Name.Length).ThenBy(x=>x.Region).ToArray();
    }
}

public partial class MainWindow
{
    void AcrossSheet(object sender,RoutedEventArgs e)
    {
        OpenSheet("全臺搜尋");
        Line("輸入縣市、場名或路名。用空格組合關鍵字，例如「臺中 高鐵」。");
        var input=new TextBox{Padding=new(10,8,10,8),FontSize=16};
        SheetBody.Children.Add(input);
        var status=Line("搜尋內附位置索引，不傳送關鍵字。",true);
        var stack=new StackPanel();
        SheetBody.Children.Add(stack);
        input.TextChanged+=(_,_)=>{
            stack.Children.Clear();
            var results=Atlas.Find(input.Text);
            status.Text=$"共 {results.Length:N0} 筆　顯示前 40 筆 · 點選以此為目的地";
            foreach(var item in results.Take(40))
            {
                var b=new Button{Content=$"{item.Region}　{item.Name}　{item.Address}",HorizontalContentAlignment=HorizontalAlignment.Left,
                    Margin=new(0,3,0,3),Padding=new(10,8,10,8),ToolTip=item.Code,IsEnabled=!Showcase.Enabled};
                b.Click+=(_,_)=>{
                    if(busy){Notify("請等目前讀取完成");return;}
                    CloseSheet(this,e);
                    SetPlace(new(item.Name,item.Lat!.Value,item.Lon!.Value));
                };
                stack.Children.Add(b);
            }
        };
        Line(Taiwan.Osm);
        input.Focus();
    }
}
