using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Parking;

internal record PressureRow(AreaScore Score,DateTime? Last,int Listed)
{
    public static PressureRow From(string name,IEnumerable<Lot> input,DateTime now)
    {
        var rows=input.Where(x=>x.Region==name && x.Vehicle=="car").ToArray();
        var valid=rows.Where(x=>!x.Conflicting&&x.Fresh(now)).ToArray();
        return new(AreaScore.Sum(name,valid,now),valid.Select(x=>x.Updated).Max(),rows.Length);
    }
    public static string Color(double? value)=>value switch{
        null=>"#687E92",<60=>"#28B594",<85=>"#EAA43D",_=>"#EB646D"};
}

public partial class MainWindow
{
    readonly Dictionary<string,(DateTime Checked,List<Lot> Rows)> samplesByCity=[];
    async Task<List<Lot>> CitySample(string name)
    {
        if(samplesByCity.TryGetValue(name,out var prior)&&(Lot.Now-prior.Checked).TotalSeconds<60)return prior.Rows;
        var rows=await Task.Run(()=>Taiwan.Load(name));
        samplesByCity[name]=(Lot.Now,rows);
        return rows;
    }
    async void ShowPressure(object sender,RoutedEventArgs e)
    {
        OpenSheet("全臺停車壓力　·　一般小型車");
        if(Showcase.Enabled){Line("離線展示不連線查詢跨區回報");return;}
        var state=Line("正在核對各縣市的回報時間…",true);
        var names=Taiwan.Cities.Where(c=>Taiwan.Coverage(c)=="含回報時間"||Taiwan.Enabled.ContainsKey(c)).ToArray();
        var groups=await Task.WhenAll(names.Select(async name=>{
            try{return await CitySample(name);}catch{return new List<Lot>();}
        }));
        if(!ready||!SheetBody.Children.Contains(state))return;
        var now=Lot.Now;
        var scores=names.Select((c,i)=>PressureRow.From(c,groups[i],now)).OrderByDescending(x=>x.Score.Pressure).ToArray();
        var ranked=scores.Where(x=>x.Score.Count>0).ToArray();
        state.Text=$"{now:MM/dd HH:mm} 查詢　{ranked.Length} / {Taiwan.Cities.Length} 縣市有有效回報";
        var panel=new DockPanel();
        var map=new Canvas{Width=266,Height=366,ClipToBounds=true,Margin=new(0,0,18,0)};
        panel.Children.Add(map);
        var column=new StackPanel();
        panel.Children.Add(column);
        SheetBody.Children.Add(panel);
        Point ProjectCounty(double[] p)=>new((p[0]-118.05)*68,(26.52-p[1])*75);
        foreach(var name in Taiwan.Cities.OrderBy(c=>c is "臺北市" or "嘉義市"))
        {
            var score=ranked.FirstOrDefault(x=>x.Score.Name==name)?.Score;
            var path=new StreamGeometry();
            using(var ctx=path.Open())
            foreach(var ring in Atlas.Shapes[name])
            {
                ctx.BeginFigure(ProjectCounty(ring[0]),true,true);
                ctx.PolyLineTo(ring.Skip(1).Select(ProjectCounty).ToArray(),true,false);
            }
            path.Freeze();
            var shape=new System.Windows.Shapes.Path{Data=path,Stroke=(Brush)FindResource("Base"),StrokeThickness=.7,
                Fill=(Brush)new BrushConverter().ConvertFromString(PressureRow.Color(score?.Pressure))!,
                ToolTip=name+" · "+(score?.Label??"無有效回報")};
            map.Children.Add(shape);
        }
        void Note(string text,bool bold=false)
        {
            var t=Line(text,bold);SheetBody.Children.Remove(t);column.Children.Add(t);
        }
        Note("使用率排行　點選縣市查看場站",true);
        int rank=0;
        foreach(var r in ranked)
        {
            var s=r.Score;
            var b=new Button{Content=$"{++rank}　{s.Name}　{s.Label}　剩 {s.Free:N0} 格\n有效 {s.Count:N0} / {r.Listed:N0} 場　最新 {r.Last:HH:mm}",
                BorderBrush=(Brush)new BrushConverter().ConvertFromString(PressureRow.Color(s.Pressure))!,
                BorderThickness=new(5,0,0,0),Margin=new(0,4,0,4),Padding=new(10,9,10,9)};
            b.Click+=async (_,_)=>{
                if(busy){Notify("請等目前讀取完成");return;}
                CloseSheet(this,e);Home.IsChecked=true;await ChangeArea(s.Name);
            };
            column.Children.Add(b);
        }
        foreach(var r in scores.Where(x=>x.Score.Count==0))Note(r.Score.Name+(r.Listed==0?" 讀取失敗":" 無有效回報"));
        Note("綠 < 60%　橘 60% 至未滿 85%　紅 ≥ 85%");
        Note("灰色無有效回報，不列入排名。\n使用率以有效格數加權，只代表回報場站。");
        Line("縣市界 · 內政部國土測繪中心　資料快取 60 秒，重新開啟可刷新。");
    }
}
