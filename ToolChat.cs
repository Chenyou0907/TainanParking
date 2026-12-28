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


internal record ChatTurn(string Question,string Answer);
internal static class ToolChat
{
    public static List<ChatTurn> Read(string? s)
    {
        try{return JsonSerializer.Deserialize<List<ChatTurn>>(s??"[]")?.TakeLast(12).ToList()??[];}catch{return [];}
    }
    public static async IAsyncEnumerable<(string Message,Lot? Lot)> Answer(RequestPlan plan,Lot[] pool,Place anchor,DateTime now)
    {
        var origin=anchor.Point("car");
        var near=pool.Where(l=>l.Located&&l.Distance(origin)<=3).ToArray();
        var valid=near.Where(l=>l.Fresh(now)&&l.Free>0).ToArray();
        yield return ($"以 {anchor.Name} 為中心，3 公里內 {near.Length} 場。滿位 {near.Count(x=>x.Fresh(now)&&x.Free==0)} 場，無有效回報 {near.Count(x=>!x.Fresh(now))} 場。",null);
        await Task.Yield();
        var begin=plan.Arrive??now;
        var costs=valid.Select(l=>new {Lot=l,Fee=Planner.Price(l.Fee,l.Vehicle,begin,begin.AddMinutes(plan.Minutes)),Km=l.Distance(origin)}).ToArray();
        var filtered=costs.Where(x=>(plan.Budget==null||x.Fee<=plan.Budget)&&(plan.Mode!=2||x.Fee!=null));
        var order=plan.Mode switch{1=>filtered.OrderBy(x=>x.Km),2=>filtered.OrderBy(x=>x.Fee),3=>filtered.OrderByDescending(x=>x.Lot.Free),
            _=>filtered.OrderByDescending(x=>45/(1+x.Km)+35*Math.Min(x.Lot.Free!.Value/30d,1)+(x.Fee==null?0:20/(1+x.Fee.Value/50d)))};
        var ranked=order.ThenBy(x=>x.Km).ToArray();
        yield return ($"停 {plan.Minutes} 分鐘，依「{RequestPlan.Labels[plan.Mode]}」排序。{valid.Length-ranked.Length} 場因預算或費率不明排除，符合 {ranked.Length} 場。",null);
        if(ranked.Length==0){yield return ("可換一個地點或放寬預算。",null);yield break;}
        foreach(var x in ranked.Take(3))
        {
            await Task.Yield();
            yield return ($"{x.Lot.Name}　直線 {x.Km:0.00} km　餘 {x.Lot.Free} 格（{x.Lot.Updated:HH:mm}）　{Planner.Money(x.Fee)}",x.Lot);
        }
    }
}
public partial class MainWindow
{
    RequestPlan? chatPlan;
    Place? chatAnchor;
    void Desk1(object sender,RoutedEventArgs e)=>Safely(db=>{
        OpenSheet("停車對話");
        var remember=new CheckBox{Content="記住本機最近 12 組對話（含地點，未加密）",Margin=new(0,8,0,0),IsChecked=db.Value("chatSave")==1};
        remember.Click+=(_,_)=>Safely(s=>s.Put("chatSave",remember.IsChecked==true?"1":"0"));
        var history=ToolChat.Read(db.Setting("chatTurns"));
        string lastQuestion="";
        var mode=new ComboBox{ItemsSource=RequestPlan.Labels,SelectedIndex=Math.Clamp(db.Value("chatMode"),0,3)};
        var title=Line("輸入地名或「附近」，可追加停留時間、預算及偏好。",true);
        var input=new TextBox{Text="附近，停兩小時，空位最多",MaxLength=165,FontSize=16};
        SheetBody.Children.Add(input);
        var tools=new WrapPanel{Margin=new(0,8,0,6)};SheetBody.Children.Add(tools);
        mode.Width=94;mode.ToolTip="未指定偏好時的排序，保存在本機";tools.Children.Add(mode);
        mode.SelectionChanged+=(_,_)=>Safely(s=>s.Put("chatMode",mode.SelectedIndex.ToString()));
        var log=new StackPanel();SheetBody.Children.Add(log);
        void ShowLog()
        {
            log.Children.Clear();
            foreach(var h in history.AsEnumerable().Reverse())
                log.Children.Add(new TextBlock{Text=h.Question+"\n"+h.Answer,TextWrapping=TextWrapping.Wrap,Margin=new(0,6,0,8)});
        }
        void Add(string text,RoutedEventHandler action){var b=new Button{Content=text};b.Click+=action;tools.Children.Add(b);}
        Add("送出",async (_,_)=>{
            string raw=input.Text.Trim();
            if(raw.Length==0||current is not {Located:true} site){title.Text="請輸入問題並選取有座標的場站。";return;}
            tools.IsEnabled=input.IsEnabled=false;
            log.Children.Clear();
            var answer=new StringBuilder();
            void Emit(string msg,Lot? l=null)
            {
                answer.AppendLine(msg);
                if(l==null)log.Children.Add(new TextBlock{Text=msg,TextWrapping=TextWrapping.Wrap,Margin=new(0,5,0,5)});
                else
                {
                    var b=new Button{Content=new TextBlock{Text=msg,TextWrapping=TextWrapping.Wrap},Margin=new(0,4,0,3)};
                    b.Click+=(_,_)=>{CloseSheet(this,e);SetPlace(new(l.Name,l.Lat!.Value,l.Lon!.Value));};log.Children.Add(b);
                }
            }
            try
            {
                var plan=RequestPlan.Converse(raw.StartsWith("附近")?"選取點"+(raw.Length>2?"，"+raw[2..]:""):raw,chatPlan,Lot.Now);
                if(plan.WalkMinutes!=null||plan.Places.Length>1){Emit("有步行上限或多站需求，請用下方「交給 AI 管家」查路網。");return;}
                title.Text="正在比對地點與偏好…";
                var key=plan.Places[0];
                Place? point=key=="選取點"?destination??new Place(site.Name,site.Lat!.Value,site.Lon!.Value):
                    chatPlan?.Places.FirstOrDefault()==key?chatAnchor:null;
                if(point==null)
                {
                    var snapshot=lots.ToArray();var results=await Task.Run(()=>Destination.SearchFor(key,snapshot,Lot.Now,Showcase.Enabled));
                    if(!Here(input))return;
                    point=results.FirstOrDefault(x=>x.Point.Name.Replace('台','臺').Contains(key.Replace('台','臺')))?.Point??results.FirstOrDefault()?.Point;
                }
                if(point==null){Emit("本機索引找不到這個地點，請改用場名或交給 AI 管家。");return;}
                Emit("比對位置　"+point.Name+"　·　空位以查詢時間為準");
                if(plan.Strict==0&&LocalModel.Available&&!Showcase.Enabled)
                {
                    try{int pref=await LocalModel.Intent(raw);if(pref>0)plan=plan with{Mode=pref};}
                    catch{Emit("模型無法回應，使用規則。");}
                }
                if(!Here(input))return;
                if(plan.Mode==0)plan=plan with{Mode=mode.SelectedIndex};
                chatPlan=plan;chatAnchor=point;
                await foreach(var part in ToolChat.Answer(plan,lots.ToArray(),point,Lot.Now))
                {
                    if(!Here(input))return;
                    Emit(part.Message,part.Lot);
                }
                if(remember.IsChecked==true)
                {
                    history.Add(new(raw,answer.ToString()));history=history.TakeLast(12).ToList();
                    Safely(s=>s.Put("chatTurns",JsonSerializer.Serialize(history)));
                }
                lastQuestion=raw;input.Clear();input.ToolTip="可追問「最便宜」或「取消預算」";
            }
            catch{Emit("無法解析，請試「附近，停兩小時，預算一百元」。");}
            finally{tools.IsEnabled=input.IsEnabled=true;title.Text="可追問「最便宜」「最近的」或「空位最多」。";}
        });
        Add("歷史",(_,_)=>ShowLog());
        Add("清除紀錄",(_,_)=>{history.Clear();log.Children.Clear();chatPlan=null;chatAnchor=null;Safely(s=>s.Put("chatTurns","[]"));});
        Add("交給 AI 管家",(_,_)=>{CloseSheet(this,e);Concierge(this,e);if(SheetBody.Children.OfType<TextBox>().FirstOrDefault() is TextBox ask)ask.Text=string.IsNullOrWhiteSpace(input.Text)?lastQuestion:input.Text;});
        SheetBody.Children.Add(remember);
        Line("只比對已載入的車種和區域，距離為直線，費用未計個人折抵。"+(ModelDesk.Choice==4?"已啟用外部 API，按送出將傳送文字。":"文字在本機處理。"));
    });
}
