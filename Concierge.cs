using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Windows.Media.SpeechRecognition;

namespace Parking;

internal record Habits(int Count,int Average,Dictionary<string,int> Visits)
{
    public double Bonus(string name)=>Math.Min(10,2*Visits.GetValueOrDefault(name));
}
public sealed partial class Store
{
    internal Habits Patterns(string kind,DateTime now)
    {
        using var q=Command("SELECT name,COUNT(*),SUM(stop-start) FROM trips WHERE kind=$kind AND stop BETWEEN $cut AND $now GROUP BY name");
        q.Parameters.AddWithValue("$kind",kind);
        q.Parameters.AddWithValue("$cut",now.AddDays(-90).Ticks);
        q.Parameters.AddWithValue("$now",now.Ticks);
        using var r=q.ExecuteReader();
        var visits=new Dictionary<string,int>();
        long ticks=0;
        while(r.Read()){visits[r.GetString(0)]=r.GetInt32(1);ticks+=r.GetInt64(2);}
        int count=visits.Values.Sum();
        return new(count,count==0?0:(int)Math.Round(TimeSpan.FromTicks(ticks).TotalMinutes/count),visits);
    }
}
internal partial record RequestPlan
{
    public int Strict;
    public bool Chat,Personal,Rain;
    public DateTime? Arrive;
    public string ModelName="本機規則";
    public string Explain=>ModelName+"　"+(Arrive?.ToString("MM/dd HH:mm 入場")??"現在入場")+
        (Rain?"　偏好地下":"")+(Personal?"　常停加分":"");
    public static RequestPlan Converse(string raw,RequestPlan? last,DateTime now)
    {
        string text=Regex.Replace(raw.Normalize(NormalizationForm.FormKC),@"\s","").Trim('。',',');
        if(text.Length==0)throw new FormatException();
        bool change=last!=null && Regex.IsMatch(text,"^(哪個|哪一|為什麼|最便宜|最近的|哪裡|再|改|換|還是|希望|優先|不想|有沒有|這次|便宜|少走|就近|下雨|預算|步行|走路|取消|停留|停車時間|空位|帶長輩|不要|不排隊|放寬|想省|想找便宜|想要便宜)");
        if(Regex.IsMatch(text,"^(改去|改到|換到|換去)")){change=false;text=text[2..];}
        var when=Regex.Match(text,"(今天|明天)?(早上|上午|中午|下午|晚上|今晚|傍晚)?("+Num+@")(?:點|時|:)(半|[0-9]{1,2}分?)?");
        DateTime? start=change?last!.Arrive:null;
        if(when.Success && !(when.Value=="一點" && when.Index>0 && !text[..when.Index].EndsWith("我")))
        {
            string part=when.Groups[2].Value;
            int hour=Number(when.Groups[3].Value);
            if(part is "下午" or "晚上" or "傍晚" or "今晚" or "中午" && hour<12)hour+=12;
            if(part=="上午" && hour==12)hour=0;
            string mins=when.Groups[4].Value;
            int minute=mins==""?0:mins=="半"?30:int.Parse(mins.TrimEnd('分'));
            if(hour>23 || minute>=60)throw new FormatException();
            start=now.Date.AddHours(hour).AddMinutes(minute);
            if(when.Groups[1].Value=="今天" && start<now)throw new FormatException();
            if(when.Groups[1].Value=="明天" || start<now)start=start.Value.AddDays(1);
            text=text.Remove(when.Index,when.Length);
        }
        text=text.Replace("改成","").Replace("改為","").Replace("放寬到","").Replace("停車時間","停留");
        bool dropMoney=text.Contains("預算不限")||text.Contains("取消預算")||text.Contains("不要預算");
        bool dropWalk=text.Contains("步行不限")||text.Contains("取消步行");
        if(dropMoney)text=text.Replace("預算","");
        string query=change?string.Join("+",last!.Places)+","+text:text;
        var p=Parse(query);
        if(change)
        {
            bool duration=Regex.IsMatch(text,"停(?:車|留)?(?:約)?(?:"+Num+"|半)");
            p=p with{Minutes=duration?p.Minutes:last!.Minutes,
                Budget=dropMoney?null:p.Budget??last!.Budget,
                WalkMinutes=dropWalk?null:p.WalkMinutes??last!.WalkMinutes,
                Mode=p.Mode==0?last!.Mode:p.Mode};
        }
        if(text.Contains("最便宜"))p=p with{Mode=2,Strict=2};
        else if(text.Contains("走最少")||text.Contains("最近的")||text.Contains("步行最短"))p=p with{Mode=1,Strict=1};
        else if(text.Contains("空位最多"))p=p with{Mode=3,Strict=3};
        return p with{Chat=true,Arrive=start,Rain=(!text.Contains("不要地下") &&
            (text.Contains("下雨")||text.Contains("室內")||text.Contains("地下")||change&&last!.Rain))};
    }
}

public partial class MainWindow
{
    RequestPlan? conversation;
    string utterance="我晚上六點要去花園夜市，預計停三小時，預算一百元，今天可能下雨，幫我找最適合的停車場。";
    void Concierge(object sender,RoutedEventArgs e)
    {
        if(Showcase.Enabled){Tell("AI 管家需要連線查地標與路網");return;}
        OpenSheet("AI 停車管家");
        Line("跨縣市請加上縣市名，例如「臺北市臺北車站＋臺中市臺中車站，停一小時，就近」。");
        if(conversation!=null)Line("上次　"+conversation.Summary,true);
        var input=new TextBox{Text=conversation==null?utterance:"",MaxLength=165,TextWrapping=TextWrapping.Wrap,MinHeight=56};
        SheetBody.Children.Add(input);
        if(conversation!=null)Line("可問「哪個最便宜」「哪個步行最短」「空位最多」或輸入「取消預算」「改去赤崁樓」。");
        var bar=new WrapPanel();
        SheetBody.Children.Add(bar);
        Button Control(string title,RoutedEventHandler handler)
        {
            var b=ActionButton(title,handler);
            SheetBody.Children.Remove(b);bar.Children.Add(b);b.Margin=new(0,7,8,4);return b;
        }
        var personal=new CheckBox{Content="參考本機近 90 天同車種紀錄",IsChecked=conversation?.Personal??true,Margin=new(0,9,0,6)};
        SheetBody.Children.Add(personal);
        Habits habits=new(0,0,[]);
        Safely(db=>habits=db.Patterns(Vehicle,Lot.Now));
        Line(habits.Count==0?"尚無同車種紀錄，暫不加分。":
            $"共 {habits.Count} 次，平均停留 {habits.Average} 分鐘　常停 {habits.Visits.MaxBy(v=>v.Value).Key}。");
        bool rain=weather is {Rain:>0} && weather.Recent(Lot.Now);
        Line("市區目前 "+WeatherText.Text.Replace("\n","　")+"。有雨或要求遮雨時依場名優先推薦地下場。");
        var info=Line(LocalModel.Available?"可使用本機 Qwen3 判斷偏好。":"未安裝 Qwen3，可先用本機規則。",true);
        var options=new ComboBox{ItemsSource=RequestPlan.Labels,SelectedIndex=0,Visibility=Visibility.Collapsed};
        SheetBody.Children.Add(options);
        RequestPlan? draft=null;
        var run=ActionButton("確認地標並查詢",async (_,_)=>{
            if(draft==null)return;
            conversation=draft with{Mode=options.SelectedIndex,Strict=draft.Strict==options.SelectedIndex?draft.Strict:0,
                Personal=personal.IsChecked==true && habits.Count>0};
            await Suggest(conversation);
        });
        run.Visibility=Visibility.Collapsed;
        Line("先在電腦解析，確認後才將地標交給 Nominatim、座標交給 OSRM。語音使用 Windows 辨識服務，可能由 Microsoft 線上處理。");
        void Clear(){draft=null;run.Visibility=options.Visibility=Visibility.Collapsed;}
        input.TextChanged+=(_,_)=>{Clear();info.Text="按分析需求檢查地標與條件";};
        bool Here()=>ready && Sheet.IsVisible && SheetBody.Children.Contains(input);
        Control("分析需求",async (_,_)=>{
            Clear();
            bar.IsEnabled=input.IsEnabled=false;
            try
            {
                string sentence=input.Text;
                var p=RequestPlan.Converse(sentence,conversation,Lot.Now);
                if(rain && !sentence.Contains("不要地下") && !p.Places.Any(t=>Taiwan.Cities.Any(c=>c!=region&&t.Replace('台','臺').Contains(c))))p.Rain=true;
                if(LocalModel.Available)
                {
                    info.Text="本機模型分析中…";
                    try
                    {
                        int intent=await LocalModel.Intent(sentence);
                        if(!Here())return;
                        if(intent!=0 && p.Strict==0)p=p with{Mode=intent};
                        p.ModelName="Qwen3 ＋ 規則";
                    }
                    catch{p.ModelName="模型未完成，改用規則";}
                }
                options.SelectedIndex=p.Mode;
                info.Text=p.Summary+"\n"+p.Explain+(p.Strict>0?"　指定排序":"　可調整偏好");
                options.Visibility=run.Visibility=Visibility.Visible;draft=p;
                SheetScroll.ScrollToBottom();
            }
            catch{info.Text="請核對地點、入場時間或條件。例如「赤崁樓，停兩小時，步行十分鐘」。";}
            finally{bar.IsEnabled=input.IsEnabled=true;}
        });
        Control("語音輸入",async (_,_)=>{
            bar.IsEnabled=false;
            try
            {
                using var speech=new SpeechRecognizer(new Windows.Globalization.Language("zh-TW"));
                speech.Timeouts.InitialSilenceTimeout=TimeSpan.FromSeconds(8);
                var compiled=await speech.CompileConstraintsAsync();
                if(compiled.Status!=SpeechRecognitionResultStatus.Success)throw new InvalidOperationException();
                info.Text="請說出停車需求…";
                var response=await speech.RecognizeAsync();
                if(response.Status!=SpeechRecognitionResultStatus.Success)throw new InvalidOperationException();
                if(Here())input.Text=response.Text;
            }
            catch{info.Text="語音辨識未完成。請檢查 Windows 中文語音與麥克風授權，也可在輸入框按 Win + H。";input.Focus();}
            finally{bar.IsEnabled=true;}
        });
        Control("清除對話",(_,_)=>{conversation=null;utterance="";Concierge(this,e);});
        if(!LocalModel.Available)Control("下載模型（約 667 MB）",async (_,_)=>{
            bar.IsEnabled=false;
            var progress=new Progress<string>(s=>info.Text=s);
            try{await LocalModel.Install(progress);if(Here())Concierge(this,e);}
            catch(Exception ex){info.Text="下載未完成　"+ex.Message;}
            finally{bar.IsEnabled=true;}
        });
    }
}
