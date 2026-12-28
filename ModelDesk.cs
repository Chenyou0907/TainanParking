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


internal record EngineChoice(string Label,string Size,string Revision,string Hash,long Bytes)
{
    public string FileName=>Size switch{"0.6B"=>LocalModel.Model,_=>$"Qwen3-{Size}-Q4_K_M.gguf"};
    public string Url=>$"https://huggingface.co/Qwen/Qwen3-{Size}-GGUF/resolve/{Revision}/{FileName}";
}
internal static class ModelDesk
{
    internal static readonly EngineChoice[] Choices=[
        new("Qwen3 0.6B","0.6B","23749fefcc72300e3a2ad315e1317431b06b590a","9465e63a22add5354d9bb4b99e90117043c7124007664907259bd16d043bb031",639446688),
        new("Qwen3 4B","4B","bc640142c66e1fdd12af0bd68f40445458f3869b","7485fe6f11af29433bc51cab58009521f205840f5b4ae3a32fa7f92e8534fdf5",2497280256),
        new("Qwen3 8B","8B","7c41481f57cb95916b40956ab2f0b139b296d974","d98cdcbd03e17ce47681435b5150e34c1417f50b5c0019dd560e4882c5745785",5027783488)];
    internal static int Choice=1;
    internal static bool Vulkan;
    internal static string Endpoint="",Key="",RemoteModel="";
    internal static int Recommend(long ram,int vram)=>ram>=16&&vram>=8192?3:ram>=12?2:ram>=4?1:0;
    internal static bool Allowed(string url)=>Uri.TryCreate(url,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.UserInfo==""&&u.Fragment==""&&u.Query=="";
    internal static async Task<(string Info,int Suggest)> Inspect()
    {
        var ram=(long)Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes/1073741824d);
        string info=$"可用記憶體上限約 {ram} GB　·　{Environment.ProcessorCount} 個邏輯處理器";
        int vram=0;
        try
        {
            var cmd=Path.Combine(Environment.SystemDirectory,"nvidia-smi.exe");
            var start=new ProcessStartInfo(cmd,"--query-gpu=name,memory.total --format=csv,noheader,nounits"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
            using var proc=Process.Start(start)!;
            using var cancel=new CancellationTokenSource(5000);
            var lines=await proc.StandardOutput.ReadToEndAsync(cancel.Token);
            foreach(var line in lines.Split('\n',StringSplitOptions.RemoveEmptyEntries))
            {
                var parts=line.Split(',');
                if(parts.Length!=2||!int.TryParse(parts[1],out int mb))continue;
                vram=Math.Max(vram,mb);info+=$"\n{parts[0]}　{mb:N0} MiB";
            }
        }
        catch{info+="\n未取得 NVIDIA 資料，可使用 CPU 或手動選擇 Vulkan。";}
        return (info,Recommend(ram,vram));
    }
    internal static async Task<int> Remote(string sentence)
    {
        using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(25)};
        using var msg=new HttpRequestMessage(HttpMethod.Post,Endpoint);
        if(Key.Length>0)msg.Headers.Authorization=new("Bearer",Key);
        msg.Content=new StringContent(JsonSerializer.Serialize(new{model=RemoteModel,messages=new[]{
            new{role="system",content="判斷停車偏好，只回答綜合、就近、省錢、空位其中之一。"},new{role="user",content=sentence}},max_tokens=32}),Encoding.UTF8,"application/json");
        using var r=await http.SendAsync(msg);
        using var doc=JsonDocument.Parse(await r.EnsureSuccessStatusCode().Content.ReadAsStringAsync());
        var answer=doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()?.Trim();
        return Array.FindIndex(RequestPlan.Labels,x=>answer==x);
    }
}
public partial class MainWindow
{
    void LoadEngine(Store s)
    {
        ModelDesk.Choice=Math.Clamp(s.Value("engineChoice",1),0,3);
        ModelDesk.Vulkan=s.Value("engineGpu")==1;
    }
    async void Desk0(object sender,RoutedEventArgs e)
    {
        OpenSheet("模型管理中心");
        var hardware=Line("正在偵測本機硬體…");
        var suggestion=Line("依記憶體估算，實際速度視驅動與其他程式而定。",true);
        var options=new[]{"內建規則　不需下載"}.Concat(ModelDesk.Choices.Select(x=>$"{x.Label}　約 {x.Bytes/1e9:0.00} GB")).Append("自訂 HTTPS API　僅本次執行").ToArray();
        var select=new ComboBox{ItemsSource=options,SelectedIndex=ModelDesk.Choice};
        SheetBody.Children.Add(select);
        var gpu=new CheckBox{Content="使用 Vulkan GPU 加速（需支援 Vulkan 的驅動）",Margin=new(0,10,0,6),IsChecked=ModelDesk.Vulkan};
        SheetBody.Children.Add(gpu);
        var remote=new StackPanel();SheetBody.Children.Add(remote);
        var url=new TextBox{Text=ModelDesk.Endpoint};var key=new PasswordBox{Padding=new(6)};var model=new TextBox{Text=ModelDesk.RemoteModel};
        foreach(var (label,field) in new (string,Control)[]{("相容 Chat Completions 的完整 HTTPS 網址",url),("模型識別碼",model),("API 金鑰（選用，記憶體暫存）",key)})
        {remote.Children.Add(new TextBlock{Text=label,Margin=new(0,6,0,4)});remote.Children.Add(field);}
        var status=Line("");
        var install=ActionButton("下載並套用",async (sender,_)=>{
            int choice=select.SelectedIndex;
            if(choice==4&&(!ModelDesk.Allowed(url.Text.Trim())||string.IsNullOrWhiteSpace(model.Text))){status.Text="請輸入 HTTPS 網址與模型識別碼。";return;}
            var trigger=(Button)sender;select.IsEnabled=gpu.IsEnabled=trigger.IsEnabled=false;
            try
            {
                bool useGpu=gpu.IsChecked==true&&choice is >=1 and <=3;
                if(choice is >=1 and <=3&&!LocalModel.Ready(choice,useGpu))
                    await LocalModel.Install(new Progress<string>(s=>status.Text=s),choice,useGpu);
                if(!Here(status))return;
                ModelDesk.Choice=choice;ModelDesk.Vulkan=useGpu;
                ModelDesk.Endpoint=choice==4?url.Text.Trim():"";ModelDesk.Key=choice==4?key.Password:"";ModelDesk.RemoteModel=choice==4?model.Text.Trim():"";
                key.Clear();
                Safely(db=>{db.Put("engineChoice",choice==4?"0":choice.ToString());db.Put("engineGpu",useGpu?"1":"0");});
                status.Text="已套用　"+options[choice]+(useGpu?" · Vulkan":"");
            }
            catch{status.Text="安裝失敗。請檢查連線、可用空間與檔案驗證，仍可選內建規則。";}
            finally{select.IsEnabled=gpu.IsEnabled=trigger.IsEnabled=true;}
        });
        void Preview()
        {
            int i=select.SelectedIndex;
            remote.Visibility=Show(i==4);gpu.Visibility=Show(i is >=1 and <=3);
            bool download=i is >=1 and <=3&&!LocalModel.Ready(i,gpu.IsChecked==true);
            install.IsEnabled=!Showcase.Enabled||i==0;
            install.Content=download?"下載並套用":"套用設定";
            status.Text=i switch{0=>"由 C# 解析時間、地點及偏好。",4=>"按分析會將輸入文字及金鑰送至指定服務，可能產生費用。",_=>download?"需下載選定模型或引擎。模型檔另加約 28 至 32 MB 引擎。":"已安裝，可直接套用。"};
        }
        select.SelectionChanged+=(_,_)=>Preview();gpu.Click+=(_,_)=>Preview();Preview();
        Line("模型只負責偏好判斷。查詢停車場及計費由程式處理，模型失敗時改用規則。");
        ActionButton("前往 AI 停車管家",(_,_)=>{CloseSheet(this,e);Concierge(this,e);});
        var result=await ModelDesk.Inspect();
        if(Here(hardware)){hardware.Text=result.Info;suggestion.Text="硬體建議　"+options[result.Suggest];}
    }
}
