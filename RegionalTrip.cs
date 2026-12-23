using System.Windows;
using System.Windows.Controls;

namespace Parking;

internal static class Regional
{
    public static List<Choice> Candidates(IEnumerable<Lot> input,Lot goal,RequestPlan plan,DateTime now,Dictionary<string,FareTerms> fares)
    {
        var at=plan.Arrive??now;
        var list=input.Where(l=>l.Vehicle==goal.Vehicle&&l.Located&&!l.Conflicting&&l.Distance(goal)<=3)
            .Where(l=>l.Fresh(now)?l.Free>0:l.StaticOnly||l.State(now)=="未標時"&&l.Free>0)
            .Select(l=>{
                var km=l.Distance(goal);
                var price=fares.GetValueOrDefault(l.Key,FareTerms.Default).Bill(l.Fee,l.Vehicle,at,at.AddMinutes(plan.Minutes));
                var points=45/(1+km)+(l.Fresh(now)?Math.Min(1,l.Free!.Value/30d)*35:0)
                    +(price.HasValue?20/(1+price.Value/50d):0)+(plan.Rain&&l.Name.Contains("地下")?15:0);
                return new Choice(l,km,price,points);
            }).Where(x=>plan.Budget==null||x.Price<=plan.Budget);
        return (plan.Mode switch{
            1=>list.OrderBy(x=>x.Distance),
            2=>list.Where(x=>x.Price!=null).OrderBy(x=>x.Price),
            3=>list.Where(x=>x.Site.Fresh(now)).OrderByDescending(x=>x.Site.Free),
            _=>list.OrderByDescending(x=>x.Points)
        }).ThenBy(x=>x.Distance).Take(10).ToList();
    }
}
public partial class MainWindow
{
    bool NeedsRegional(IEnumerable<Lot> goals)=>goals.Any(x=>Atlas.At(x.Lat!.Value,x.Lon!.Value)!=region)
        ||Taiwan.Coverage(region)!="含回報時間"||feed.FirstOrDefault()?.StaticOnly==true;

    async Task RegionalTrip(IEnumerable<Lot> stops,RequestPlan plan,TextBlock status,Func<bool> activeView)
    {
        var goals=stops.ToList();
        var output=new List<string>{$"{Lot.Now:MM/dd HH:mm}　{plan.ModelName}　每站 {plan.Minutes} 分鐘　{RequestPlan.Labels[plan.Mode]}"};
        var entries=new List<(string Title,string Note,Lot? Site)>();
        var cars=new List<Lot>();
        int index=0;
        foreach(var goal in goals)
        {
            var city=Atlas.At(goal.Lat!.Value,goal.Lon!.Value);
            string title=$"{++index}　{city}　{goal.Name.Split(',')[0]}";
            status.Text="查詢中　"+title;
            if(city==null){entries.Add((title,"未能判定縣市，請核對地標。",null));continue;}
            List<Lot> data;
            try {data=city==region?feed:await CitySample(city);}
            catch {data=Taiwan.Points(city);}
            if(!activeView())return;
            var pool=data.Select(l=>l.As(goal.Vehicle)).OfType<Lot>();
            var near=Regional.Candidates(pool,goal,plan,Lot.Now,fares);
            Dictionary<string,Walk> routes=[];
            if(near.Count!=0)
                try{routes=await Geo.Walking(near.Select(x=>x.Site).ToArray(),goal);}catch{ }
            if(!activeView())return;
            var options=near.Select(x=>x with{Path=routes.GetValueOrDefault(x.Site.Code)})
                .Where(x=>plan.WalkMinutes==null||x.Path?.Seconds<=plan.WalkMinutes*60)
                .Where(x=>!x.Site.Updated.HasValue||x.Site.Fresh(Lot.Now));
            var chosen=(plan.Mode==1?options.OrderBy(x=>x.Path?.Seconds??double.PositiveInfinity):options).FirstOrDefault();
            if(chosen==null){entries.Add((title,"3 公里內查無符合條件的候選，請核對車種、預算或步行限制。",null));continue;}
            var l=chosen.Site;
            var availability=l.Fresh(Lot.Now)?$"{l.TimeText} 剩 {l.Free} 格":$"{l.State(Lot.Now)} · 空位未確認";
            var walk=chosen.Path==null?$"直線 {chosen.Km}，步行未驗證":"步行 "+chosen.Walking;
            entries.Add((title+"　→　"+l.Name,$"{availability}　{walk}　{chosen.Cost}\n{l.Source}",l));
            cars.Add(l);
        }
        string trip="依輸入順序逐站停車";
        if(cars.Count==goals.Count&&cars.Count>1)
        {
            try
            {
                var m=await Geo.Matrix(cars.ToArray(),true);
                double seconds=Enumerable.Range(1,cars.Count-1).Sum(i=>m[i-1,i]);
                trip+=double.IsFinite(seconds)?$"　站間行車估計 {Math.Ceiling(seconds/60)} 分鐘":"　無完整行車路網";
            }
            catch{trip+="　行車時間未取得";}
        }
        if(!activeView())return;
        OpenSheet("跨區停車行程");
        Line(output[0],true);Line(trip);output.Add(trip);
        foreach(var (title,note,site) in entries)
        {
            Line(title,true);Line(note);
            output.Add(title);output.Add(note);
            if(site!=null)ActionButton("手機導航 QR",(_,_)=>QrFor(site));
        }
        string limit="預算、停留與步行限制逐站檢查。每站最多查 10 場路網，費用按同一入場基準估算。未計塞車、個人加分或未來空位。";
        Line(limit);output.Add(limit);itinerary=output.ToArray();
        if(plan.Chat)ActionButton("繼續對話",Concierge);
        ActionButton("匯出行程 PDF",(_,_)=>{
            var d=new Microsoft.Win32.SaveFileDialog{Filter="PDF|*.pdf",FileName="跨區停車行程.pdf"};
            if(d.ShowDialog(this)==true)
            try{Brief.Save(d.FileName,"跨區停車行程",output);}
            catch(Exception err){Notify(err.Message);}
        });
    }
}
