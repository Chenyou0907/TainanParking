using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using SkiaSharp;

namespace Parking;

internal static partial class Geo
{
    internal static async Task<double[,]> Matrix(Lot[] points,bool driving)
    {
        var profile=driving?"car":"foot";
        var args=string.Join(";",points.Select(x=>FormattableString.Invariant($"{x.Lon:F6},{x.Lat:F6}")));
        using var json=JsonDocument.Parse(await Read($"https://routing.openstreetmap.de/routed-{profile}/table/v1/driving/{args}?annotations=distance,duration"));
        var root=json.RootElement;
        var matrix=new double[points.Length,points.Length];
        for(int i=0;i<points.Length;i++)
        for(int j=0;j<points.Length;j++)
        {
            var item=root.GetProperty("durations")[i][j];
            matrix[i,j]=item.ValueKind==JsonValueKind.Number &&
                root.GetProperty("sources")[i].GetProperty("distance").GetDouble()<=100 &&
                root.GetProperty("destinations")[j].GetProperty("distance").GetDouble()<=100?
                item.GetDouble():double.PositiveInfinity;
        }
        return matrix;
    }
}
internal record Journey(int[] Order,int[] Cars,double Walk,double Drive,int? Bill)
{
    public string Summary=>$"步行 {Math.Ceiling(Walk/60)} 分　移車 {Math.Ceiling(Drive/60)} 分　停車費 {Planner.Money(Bill)}";
}
internal static class Tour
{
    internal static IEnumerable<int[]> Orders(int[] stops)
    {
        if(stops.Length==0)yield return [];
        foreach(int first in stops)
        foreach(var rest in Orders(stops.Where(x=>x!=first).ToArray()))yield return [first,..rest];
    }
    internal static Journey? Choose(Lot[] sites,int count,double[,] foot,double[,] road,DateTime start,
        int stay,bool once,bool rain,Dictionary<string,FareTerms> fares)
    {
        IEnumerable<int> parking=Enumerable.Range(count,sites.Length-count);
        double Penalty(int p)=>rain && !sites[p].Name.Contains("地下")?600:0;
        double best=double.PositiveInfinity;
        Journey? answer=null;
        foreach(var tail in Orders(Enumerable.Range(1,count-1).ToArray()))
        {
            int[] order=[0,..tail];
            List<int> route=[];
            foreach(int g in order)
            {
                var nearby=parking.Where(p=>route.Count==0 || (p!=route[^1] && double.IsFinite(road[route[^1],p])))
                    .OrderBy(p=>foot[p,g]+foot[g,p]+Penalty(p)).ToArray();
                if(nearby.Length==0)break;
                route.Add(nearby[0]);
            }
            if(!once && route.Count!=count)continue;
            var picks=route.ToArray();
            foreach(var cars in once?parking.Select(p=>new[]{p}):new[]{picks})
            {
                double walking=0,driving=0;
                int? price=0;
                DateTime t=start;
                var seen=new HashSet<string>();
                for(int i=0;i<cars.Length;i++)
                {
                    int park=cars[i];
                    var site=sites[park];
                    double ride=i==0?0:road[cars[i-1],park];
                    double step=once?foot[park,0]+order.Zip(order.Skip(1),(a,b)=>foot[a,b]).Sum()+foot[order[^1],park]
                        :foot[park,order[i]]+foot[order[i],park];
                    walking+=step;driving+=ride;
                    if(!double.IsFinite(walking+driving))break;
                    t=t.AddSeconds(ride);
                    var end=t.AddMinutes(stay*(once?count:1)+Math.Ceiling(step/60));
                    var f=fares.GetValueOrDefault(site.Key,FareTerms.Default);
                    if(!seen.Add(site.Key))f=f with {Gift=0,Credit=0};
                    price+=f.Bill(site.Fee,site.Vehicle,t,end);
                    t=end;
                }
                double score=walking+driving+cars.Sum(Penalty);
                if(score>=best)continue;
                best=score;answer=new(order,cars,walking,driving,price);
            }
        }
        return answer;
    }
}

internal static class Brief
{
    public static void Save(string path,string title,IEnumerable<string> lines)
    {
        using var face=SKTypeface.FromFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts),"msjh.ttc"),0)
            ??SKFontManager.Default.MatchCharacter('臺');
        using var head=new SKFont(face,22);
        using var body=new SKFont(face,12);
        using var ink=new SKPaint{Color=new SKColor(20,43,70),IsAntialias=true};
        using var green=new SKPaint{Color=new SKColor(0,108,97),IsAntialias=true};
        using var file=new MemoryStream();
        using var pdf=SKDocument.CreatePdf(file);
        var canvas=pdf.BeginPage(595,842);
        canvas.DrawText(title,40,62,SKTextAlign.Left,head,green);
        int y=104;
        foreach(var line in lines.Append("來源依縣市而異，詳見專案 DATA.md · © OpenStreetMap contributors (ODbL)"))
        {
            string rest=line;
            do
            {
                if(y>790){pdf.EndPage();canvas=pdf.BeginPage(595,842);y=58;}
                int n=rest.Length;
                while(n>1 && body.MeasureText(rest[..n])>510)n--;
                canvas.DrawText(rest[..n],40,y,SKTextAlign.Left,body,ink);
                y+=22;rest=rest[n..];
            }while(rest.Length>0);
            y+=7;
        }
        pdf.EndPage();pdf.Close();File.WriteAllBytes(path,file.ToArray());
    }
}

public partial class MainWindow
{
    string[] itinerary=[];
    string tourInput="赤崁樓、臺南車站、林百貨";
    void TourView(object sender,RoutedEventArgs e)
    {
        if(Showcase.Enabled){Tell("多站行程需要連線");return;}
        OpenSheet("多站行程");
        Line("以第一站為起點，輸入 2 至 4 個地標，用頓號分隔。地標交由 Nominatim 查詢，座標交由 OSRM 計算。");
        var input=new TextBox{Text=tourInput,MaxLength=110};
        SheetBody.Children.Add(input);
        var stay=Field("每站停留分鐘（10–240）","45",3);
        var rain=new CheckBox{Content="雨天偏好地下場（依場名推定）",IsChecked=Wet};
        SheetBody.Children.Add(rain);
        var status=Line("",true);
        ActionButton("比較路線與費用",async (button,_)=>{
            var terms=input.Text.Split(['、',',','，','+','＋'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            if(terms.Length is <2 or >4 || !int.TryParse(stay.Text,out int minutes)||minutes is <10 or >240)
            {status.Text="請核對景點數與停留時間";return;}
            tourInput=input.Text;
            bool wet=rain.IsChecked==true;
            input.IsEnabled=stay.IsEnabled=rain.IsEnabled=((Button)button).IsEnabled=false;
            bool Active()=>ready && Sheet.IsVisible && SheetBody.Children.Contains(status);
            try
            {
                var goals=new List<Lot>();
                foreach(var term in terms)
                {
                    status.Text="正在搜尋 "+term;
                    var p=(await Geo.Find(term,region)).FirstOrDefault();
                    if(!Active())return;
                    if(p==null){status.Text="找不到 "+term;return;}
                    var goal=p.Point(Vehicle) with{Name=p.Name.Split(',')[0]};
                    if(goals.Any(g=>g.Distance(goal)<.01)){status.Text="兩站搜尋結果重複，請調整地標";return;}
                    goals.Add(goal);
                }
                if(NeedsRegional(goals))
                {
                    await RegionalTrip(goals,new(terms,minutes,null,null,0){Rain=wet},status,Active);
                    return;
                }
                var now=Lot.Now;
                var near=goals.SelectMany(g=>lots.Where(l=>l.Located && l.Fresh(now) && l.Free>0 &&
                    !l.Conflicting && g.Distance(l)<=2).OrderBy(l=>l.Distance(g)).Take(4)).DistinctBy(l=>l.Key).ToList();
                if(near.Count==0 || goals.Any(g=>!near.Any(l=>g.Distance(l)<=2)))
                {status.Text="有景點在兩公里內查無有效空位";return;}
                var all=goals.Concat(near).ToArray();
                status.Text="計算步行與行車路網…";
                var foot=await Geo.Matrix(all,false);
                if(!Active())return;
                var road=await Geo.Matrix(all,true);
                if(!Active())return;
                var output=new List<string>{$"{now:yyyy/MM/dd HH:mm}　{all[0].Kind}　每站 {minutes} 分　"+(wet?"偏好地下":"依交通時間排序")};
                OpenSheet("行程比較");
                Line(output[0]);
                foreach(var once in new[]{true,false})
                {
                    var j=Tour.Choose(all,goals.Count,foot,road,now,minutes,once,wet,fares);
                    var mode=once?"一次停車":"逐站移車";
                    if(j==null){Line(mode+"　找不到完整路網");output.Add(mode+"　無完整路線");continue;}
                    string[] lines=[mode+"　"+j.Summary,string.Join(" → ",j.Order.Select(i=>all[i].Name)),
                        "停車　"+string.Join(" → ",j.Cars.Select(i=>all[i].Name))];
                    output.AddRange(lines);
                    Line(lines[0],true);Line(lines[1]);Line(lines[2]);
                }
                var note="停車費含步行時間，不含油資、到首站與返家車程。費率缺漏時整筆標示待確認。路網 © OpenStreetMap contributors，空位以抵達時為準。";
                output.Add(note);Line(note);
                itinerary=output.ToArray();
                ActionButton("匯出行程 PDF",(_,_)=>{
                    var dlg=new Microsoft.Win32.SaveFileDialog{Filter="PDF|*.pdf",FileName="停車行程.pdf"};
                    if(dlg.ShowDialog(this)==true)
                    try{Brief.Save(dlg.FileName,"停車行程",output);Notify("已匯出行程");}
                    catch(Exception ex){Tell(ex.Message);}
                });
                ActionButton("重新規劃",TourView);
            }
            catch {status.Text="地標或路網查詢未完成，請稍後重試";}
            finally {input.IsEnabled=stay.IsEnabled=rain.IsEnabled=((Button)button).IsEnabled=true;}
        });
    }
}
