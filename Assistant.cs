using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Parking;

internal partial record RequestPlan(string[] Places,int Minutes,int? Budget,int? WalkMinutes,int Mode)
{
    // Self-authored examples. Multinomial naive Bayes over character pairs.
    static readonly string[] samples=[
        "綜合考量 平衡推薦 都可以 幫我推薦 一般選擇",
        "離我近 靠近一點 距離近 最近的 少走路 最短路線 不想走太遠 就近停車",
        "便宜點 省錢優先 費用低 最便宜 價格最低 划算 便宜的 免費",
        "空位多 車位多 好停車 不要滿場 不想等 空位最多 比較空"];
    internal static readonly string[] Labels=["綜合","就近","省錢","空位"];
    static IEnumerable<string> Pairs(string s)=>Enumerable.Range(0,Math.Max(0,s.Length-1)).Select(i=>s.Substring(i,2));
    static readonly Dictionary<string,int>[] model=samples.Select(s=>s.Split(' ').SelectMany(Pairs)
        .GroupBy(k=>k).ToDictionary(g=>g.Key,g=>g.Count())).ToArray();
    static int Classify(string text)
    {
        var vocab=model.SelectMany(m=>m.Keys).ToHashSet();
        var pairs=Pairs(text).Where(vocab.Contains).ToArray();
        if(pairs.Length==0)return 0;
        return Enumerable.Range(0,4).MaxBy(i=>pairs.Sum(k=>Math.Log((model[i].GetValueOrDefault(k)+1d)/
            (vocab.Count+model[i].Values.Sum()))));
    }
    const string Num=@"[0-9零〇一二兩三四五六七八九十百千]+";
    static int Number(string s)
    {
        if(int.TryParse(s,out var n))return n;
        int sum=0,digit=0,unit=10000;
        foreach(char c in s.Replace('兩','二').Replace('〇','零'))
        {
            int value="零一二三四五六七八九".IndexOf(c);
            if(value>=0){if(digit!=0)throw new FormatException();digit=value;continue;}
            var next=c switch{'十'=>10,'百'=>100,'千'=>1000,_=>throw new FormatException()};
            if(next>=unit)throw new FormatException();
            sum+=Math.Max(1,digit)*next;unit=next;digit=0;
        }
        return sum+digit;
    }
    internal static RequestPlan Parse(string text)
    {
        string s=Regex.Replace(text.Normalize(NormalizationForm.FormKC),@"\s","").Trim('，',',','。');
        if(s.Length==0 || Regex.IsMatch(s,@"\d[.點]\d|[-負]\d"))throw new FormatException();
        var dest=Regex.Split(Regex.Replace(s,@"^(?:我)?(?:想要|想|要|準備|打算)?(?:開車)?(?:去|到|前往)",""),
            @"附近|[,，。；;]|預計|停留|預算|希望|走路|步行|停(?="+Num+"|半)")[0];
        var places=dest.Split(['+','、'],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        if(places.Length is <1 or >2 || places.Any(x=>x.Length>32))throw new FormatException();
        var duration=Regex.Match(s,@"(?:停(?:車|留)?|預計)(?:約|大約)?("+Num+@"|半)(?:個)?(小時|分鐘|分)(半)?");
        int minutes=120;
        if(duration.Success)
        {
            string raw=duration.Groups[1].Value;
            int mult=duration.Groups[2].Value=="小時"?60:1;
            minutes=raw=="半"?30:checked(Number(raw)*mult+(duration.Groups[3].Success?30:0));
        }
        else if(s.Contains("小時") || s.Contains("預計"))throw new FormatException();
        int? Read(string pattern)
        {
            var match=Regex.Match(s,pattern);
            return match.Success?Number(match.Groups[1].Value):null;
        }
        int? budget=Read(@"(?:預算(?:上限|不超過|最多|約|是|為|限制|:)?|費用不超過)("+Num+")")??Read("("+Num+")元");
        int? walk=Read(@"(?:走路|步行|走)(?:時間)?(?:不超過|最多|上限|約|限制|:)?("+Num+")分");
        if(minutes is <1 or >1440 || budget>999999 || walk>1440 || budget==null && s.Contains("預算")
            || walk==null && Regex.IsMatch(s,"(?:步行|走路)[^,。]*"+Num+"(?:分|公尺|米|小時)"))
            throw new FormatException();
        return new(places,minutes,budget,walk,Classify(s));
    }
    public bool Fits(int? cost,Walk path)=>(Budget==null || cost<=Budget) &&
        (WalkMinutes==null || path.Seconds<=WalkMinutes*60);
    public string Summary=>$"{string.Join(" ＋ ",Places)}　{Minutes} 分鐘　預算 {Budget?.ToString()??"不限"}　步行 {(WalkMinutes==null?"不限":WalkMinutes+" 分")}　{Labels[Mode]}";
}
internal record Suggestion(Choice Choice,Walk[] Paths,string Risk,double Score,int SampleCount,int Full);

public partial class MainWindow
{
    const string example="我要去台南火車站附近吃飯，預計停三小時，預算100元，希望走路不超過五分鐘。";
    string lastQuery=example;
    void AskPlan(object sender,RoutedEventArgs e)
    {
        OpenSheet("智慧停車助理");
        Line("輸入一到兩個地標，兩站用 ＋ 連接。可加「便宜」「就近」「空位多」。");
        var input=new TextBox{Text=lastQuery,TextWrapping=TextWrapping.Wrap,MinHeight=68,MaxLength=160};
        SheetBody.Children.Add(input);
        Line("本機分析句子。查詢只會將下方地標送交 Nominatim，並以座標向 OSRM 查路線。請先確認地標不含個資。");
        var result=Line("",true);
        RequestPlan? plan=null;
        var submit=ActionButton("依以上條件查詢",async (_,_)=>{
            if(plan==null)return;
            lastQuery=input.Text;
            await Suggest(plan);
        });
        void Preview()
        {
            try {plan=RequestPlan.Parse(input.Text);result.Text=plan.Summary;}
            catch {plan=null;result.Text="請核對格式，例如「赤崁樓，停兩小時，預算100元，步行10分鐘」。";}
            submit.IsEnabled=plan!=null;
        }
        input.TextChanged+=(_,_)=>Preview();Preview();
        Line("未指定停車時間以 120 分鐘試算。選兩站時，各自從停車場步行，按較久一段檢查限制。");
    }
    async Task Suggest(RequestPlan plan)
    {
        OpenSheet("智慧推薦");
        var status=Line("正在搜尋地標…",true);
        bool Active()=>ready && Sheet.IsVisible && SheetBody.Children.Contains(status);
        try
        {
            List<Place> places=[];
            foreach(string term in plan.Places)
            {
                var p=(await Geo.Find(term,region)).FirstOrDefault();
                if(!Active())return;
                if(p==null){status.Text="找不到「"+term+"」，請調整地標";ActionButton("重新輸入",plan.Chat?Concierge:AskPlan);return;}
                places.Add(p);
            }
            var goals=places.Select(p=>p.Point(Vehicle)).ToArray();
            if(NeedsRegional(goals))
            {
                await RegionalTrip(goals,plan,status,Active);
                return;
            }
            var now=Lot.Now;
            var habits=plan.Personal && store!=null?store.Patterns(Vehicle,now):new Habits(0,0,[]);
            var candidates=Planner.Rank(lots.Where(l=>l.Located && !l.Conflicting),goals[0],now,plan.Minutes,0,false,3,terms:fares)
                .Select(c=>plan.Arrive is DateTime at?c with{Price=fares.GetValueOrDefault(c.Site.Key,FareTerms.Default)
                    .Bill(c.Site.Fee,Vehicle,at,at.AddMinutes(plan.Minutes))}:c)
                .Where(c=>goals.All(g=>c.Site.Distance(g)<=3) && (plan.Budget==null || c.Price<=plan.Budget))
                .OrderBy(c=>goals.Max(g=>c.Site.Distance(g))).Take(20).ToArray();
            status.Text="正在計算步行路線…";
            List<Dictionary<string,Walk>> paths=[];
            if(candidates.Length>0)
            foreach(var goal in goals)
            {
                paths.Add(await Geo.Walking(candidates.Select(c=>c.Site).ToArray(),goal));
                if(!Active())return;
            }
            var rows=new List<Suggestion>();
            foreach(var c in candidates)
            {
                var site=c.Site;
                if(paths.Any(p=>!p.ContainsKey(site.Code)))continue;
                var legs=paths.Select(p=>p[site.Code]).ToArray();
                var slow=legs.MaxBy(w=>w.Seconds)!;
                if(!plan.Fits(c.Price,slow))continue;
                var history=store?.History(site.Key,now).Where(o=>o.Time<=now).ToList()??[];
                var forecast=plan.Arrive==null?Planner.Predict(history,site,now):null;
                string risk=plan.Arrive==null?Analysis.Risk(forecast,site.Total,0):"指定時段不預測";
                double score=(plan.Mode==1?80:40)/(1+slow.Seconds/300)
                    +(plan.Mode==3?80:30)*Math.Min(1,site.Free!.Value/30d)
                    +(c.Price is int price?(plan.Mode==2?90:30)/(1+price/50d):0)
                    -(risk.StartsWith("高")?30:risk.StartsWith("中")?12:0);
                score+=habits.Bonus(site.Name)+(plan.Rain && site.Name.Contains("地下")?15:0);
                rows.Add(new(c,legs,risk,score,history.Count,history.Count(x=>x.Free==0)));
            }
            var ranked=plan.Strict switch{
                1=>rows.OrderBy(r=>r.Paths.Max(p=>p.Seconds)).ToArray(),
                2=>rows.Where(r=>r.Choice.Price.HasValue).OrderBy(r=>r.Choice.Price).ToArray(),
                3=>rows.OrderByDescending(r=>r.Choice.Site.Free).ToArray(),
                _=>rows.OrderByDescending(r=>r.Score).ToArray()
            };
            status.Text=plan.Summary;
            if(plan.Chat)
            {
                Line(plan.Explain+"　·　空位採目前回報，抵達前請再確認。");
                if(ranked.Length>0)
                {
                    var top=ranked[0];
                    string reason=plan.Strict switch{1=>"步行時間最短",2=>"可估費用最低",3=>"目前空位最多",_=>"綜合評分最高"};
                    Line($"在 {ranked.Length} 場可比較的候選中，{top.Choice.Site.Name}{reason}。"+
                        (top.Choice.Price==null?"這裡費率不明，請先核對現場收費。":""));
                }
                ActionButton("繼續對話",Concierge);
            }
            Line("地標首筆結果　"+string.Join(" ／ ",places.Select(p=>p.Name.Split(',')[0]))+
                $"　·　{now:HH:mm}　{Lot.Types[Vehicle]}");
            status.ToolTip=string.Join("\n",places);
            if(ranked.Length==0)Line("候選範圍內沒有符合的停車場。可放寬步行或預算，費率未知時無法比較最低費用或通過預算限制。",true);
            int order=0;
            foreach(var row in ranked.Take(3))
            {
                var site=row.Choice.Site;
                Line($"{++order}　{site.Name}　·　剩 {site.Free} 格　·　{row.Choice.Cost}",true);
                Line("步行 "+string.Join(" ／ ",row.Paths.Select(w=>w.ToString()))+(plan.Arrive==null?"　15 分鐘滿位風險　":"　")+row.Risk);
                var sample=row.SampleCount<4?"滿位樣本不足":$"滿位 {row.Full}/{row.SampleCount} 筆";
                var best=row.Paths.Max(w=>w.Seconds)<=300?"步行 5 分內":site.Free>=30?"空位達 30 格":
                    row.Choice.Price!=null?"可估費用":"符合步行條件";
                if(habits.Bonus(site.Name)>0)best+=" · 常停加分";
                if(plan.Rain && site.Name.Contains("地下"))best+=" · 推定地下";
                var caption=Line($"{best}　·　市府 {site.TimeText} 更新　·　近 24 小時{sample}　·　{row.Score:0.0} 分");
                caption.FontSize=12;
                var nav=ActionButton("手機導航 QR",(_,_)=>QrFor(site));
                var bar=new WrapPanel{Orientation=Orientation.Horizontal};
                SheetBody.Children.Remove(nav);bar.Children.Add(nav);
                foreach(var place in places)
                {
                    var route=ActionButton("步行至 "+place.Name.Split(',')[0],(_,_)=>{
                        CloseSheet(this,new RoutedEventArgs());MapRange.SelectedIndex=3;
                        SetPlace(place);Display(site.Code);
                        if(current?.Key==site.Key)WalkTo(this,new RoutedEventArgs());
                    });
                    SheetBody.Children.Remove(route);route.Margin=new(8,8,0,6);bar.Children.Add(route);
                }
                SheetBody.Children.Add(bar);
            }
            Line("在各站 3 公里內，取符合預算且有空位的最近 20 場查路網。步行越短、空位越多、已知費用越低，分數越高。預測風險中、高者扣分。");
        }
        catch {if(!Active())return;status.Text="查詢未完成，請檢查地標、網路或路徑服務後重試。";}
        if(Active() && (!plan.Chat || !SheetBody.Children.OfType<Button>().Any()))ActionButton("調整條件",plan.Chat?Concierge:AskPlan);
    }
}
