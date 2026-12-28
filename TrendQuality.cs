using System.Diagnostics;
using System.Text;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Parking;


public sealed partial class Store
{
    internal List<(string Key,double Rate,int Count)> FullRates(DateTime now)
    {
        using var cmd=Command("""
            SELECT code,AVG(CASE WHEN free=0 THEN 1.0 ELSE 0.0 END) AS ratio,COUNT(*)
            FROM observations WHERE stamp BETWEEN $begin AND $end GROUP BY code
            HAVING COUNT(*)>=6 AND COUNT(DISTINCT stamp/864000000000)>=3
            ORDER BY ratio DESC,COUNT(*) DESC,code
            """);
        cmd.Parameters.AddWithValue("$begin",now.AddDays(-30).Ticks);cmd.Parameters.AddWithValue("$end",now.Ticks);
        using var r=cmd.ExecuteReader();
        List<(string,double,int)> list=[];
        while(r.Read())list.Add((r.GetString(0),r.GetDouble(1),r.GetInt32(2)));
        return list;
    }
}
internal static class TrendQuality
{
    internal static string Quality(List<int> errors)=>errors.Count==0?"回測樣本不足":
        $"回測 {errors.Count} 筆　平均絕對誤差 {errors.Average():0.0} 格　誤差 ≤ 2 格 {errors.Average(x=>x<=2?1d:0):P0}";
}
public partial class MainWindow
{
    void Desk6(object sender,RoutedEventArgs e)=>Safely(db=>{
        if(current is not Lot l){Notify("請先選擇停車場");return;}
        OpenSheet("預測回測與滿位排行");
        var now=Lot.Now;
        var samples=db.MonthSamples(l.Key,now);
        var profile=Arrival.Profile(samples);
        var history=samples.Where(x=>x.Time>=now.AddDays(-1)).ToList();
        Line(l.Name+"　·　"+l.Kind,true);
        var choose=new ComboBox{ItemsSource=new[]{"15 分鐘預測","30 分鐘預測","60 分鐘預測"},SelectedIndex=0};
        SheetBody.Children.Add(choose);
        var metric=Line("");
        void ShowResults()=>metric.Text=TrendQuality.Quality(Analysis.Errors(history,l,new[]{15,30,60}[choose.SelectedIndex],now));
        choose.SelectionChanged+=(_,_)=>ShowResults();ShowResults();
        Line("近 30 天滿位比例　·　前兩列平日，後兩列週末。點選小時查看樣本。",true);
        var detail=Line("灰色表示不足三天，每天同時段至少兩筆。");
        var grid=new UniformGrid{Columns=12};SheetBody.Children.Add(grid);
        for(int n=0;n<48;n++)
        {
            int hour=n%24;bool weekend=n>=24;
            var match=profile.FirstOrDefault(x=>x.Hour==hour&&x.Weekend==weekend);
            bool enough=match is {Days:>=3};
            var button=new Button{Margin=new(2,n>=24&&n<36?8:2,2,2),Padding=new(1,6,1,6),FontSize=12,
                Content=$"{hour:00}\n"+(enough?$"{match!.Full:P0}":"—"),IsEnabled=enough};
            if(enough)
            {
                button.SetResourceReference(BackgroundProperty,match!.Full>=.5?"Amber":"Brand");
                button.Foreground=Brushes.Black;
                button.Click+=(_,_)=>detail.Text=$"{(weekend?"週末":"平日")} {hour:00} 時　{match.Days} 天　平均 {match.Mean:0.0} 格　滿位 {match.Full:P1}";
            }
            grid.Children.Add(button);
        }
        var names=lots.DistinctBy(x=>x.Key).ToDictionary(x=>x.Key,x=>x.Name);
        var top=db.FullRates(now).Where(x=>names.ContainsKey(x.Key)).Take(10).ToArray();
        Line("滿位排行　·　目前區域與車種",true);
        if(top.Length==0)Line("尚無累積三天且至少六筆的場站。");
        foreach(var row in top)Line($"{row.Rate:P1}　{names[row.Key]}　·　{row.Count} 筆");
        Line("排行按回報筆數，時段按天平均。回測使用最近 24 小時觀測，為各歷史時間重新推估，缺回報不補值。");
    });
}
