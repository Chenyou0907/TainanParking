using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace Parking;

internal static class LocalModel
{
    internal const string Model="Qwen3-0.6B-Q8_0.gguf";
    const string Engine="llama-b13640-bin-win-cpu-x64.zip";
    const string EngineHash="6aad6b50c5d6e7dccefb16147de87d717b2c43ae310d36d0c967af5b518c9cf6";

    static readonly string local=Path.Combine(Store.Folder,"AI-b13640");
    static readonly string portable=Path.Combine(AppContext.BaseDirectory,"AI-b13640");
    static readonly SemaphoreSlim gate=new(1,1);
    static string Root(int c,bool gpu)
    {
        var alongside=c==1&&!gpu?portable:portable+"-"+c+(gpu?"-vk":"-cpu");
        if(File.Exists(Path.Combine(alongside,ModelDesk.Choices[c-1].FileName))&&File.Exists(Tool(alongside)))return alongside;
        return c==1&&!gpu?local:local+"-"+c+(gpu?"-vk":"-cpu");
    }
    static string Tool(string dir)=>Path.Combine(dir,"engine","llama-completion.exe");
    internal static bool Ready(int c,bool gpu)=>c is >=1 and <=3&&File.Exists(Tool(Root(c,gpu)))&&File.Exists(Path.Combine(Root(c,gpu),ModelDesk.Choices[c-1].FileName));
    internal static bool Available=>ModelDesk.Choice==4||Ready(ModelDesk.Choice,ModelDesk.Vulkan);
    internal static string Label=>ModelDesk.Choice==4?"自訂 API":ModelDesk.Choice==0?"內建規則":ModelDesk.Choices[ModelDesk.Choice-1].Label;
    static async Task<bool> Matches(string path,string hash)
    {
        using var input=File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(input)).Equals(hash,StringComparison.OrdinalIgnoreCase);
    }
    internal static async Task Install(IProgress<string> status,int choice=1,bool gpu=false)
    {
        if(Showcase.Enabled || !await gate.WaitAsync(0))throw new InvalidOperationException("目前忙碌");
        string folder=Root(choice,gpu);
        var spec=ModelDesk.Choices[choice-1];
        string stage=folder+"-"+Guid.NewGuid().ToString("N");
        try
        {
            if(Ready(choice,gpu))return;
            if(Directory.Exists(folder))throw new IOException("模型資料夾已有其他檔案，請先檢查");
            Directory.CreateDirectory(stage);
            using var web=new HttpClient{Timeout=TimeSpan.FromMinutes(15)};
            web.DefaultRequestHeaders.UserAgent.ParseAdd("TainanParking/"+Releases.Current);
            async Task<string> Download(string url,string name,string expected,long length)
            {
                string path=Path.Combine(stage,name);
                using(var response=await web.GetAsync(url,HttpCompletionOption.ResponseHeadersRead))
                using(var src=await response.EnsureSuccessStatusCode().Content.ReadAsStreamAsync())
                using(var dst=File.Create(path))
                {
                    byte[] bytes=new byte[131072];int n;long previous=-1;
                    using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(15));
                    while((n=await src.ReadAsync(bytes,limit.Token))>0)
                    {
                        if(dst.Length+n>length)throw new InvalidDataException("下載大小不符");
                        await dst.WriteAsync(bytes.AsMemory(0,n),limit.Token);
                        long pct=dst.Length*100/length;
                        if(pct!=previous){previous=pct;status.Report($"{name}　{pct}%");}
                    }
                }
                if(new FileInfo(path).Length!=length||!await Matches(path,expected))throw new InvalidDataException("下載驗證失敗");
                return path;
            }
            string zip=gpu?await Download("https://github.com/ggml-org/llama.cpp/releases/download/b13640/llama-b13640-bin-win-vulkan-x64.zip","vk.zip","0ff553d37a61fd652bc60baabbc88cf7b6a4160efe4919c1171841877406eb8b",31158123)
                :await Download("https://github.com/ggml-org/llama.cpp/releases/download/b13640/"+Engine,Engine,EngineHash,27765244);
            var from=Path.Combine(Root(choice,!gpu),spec.FileName);
            if(File.Exists(from)&&await Matches(from,spec.Hash))File.Copy(from,Path.Combine(stage,spec.FileName));
            else await Download(spec.Url,spec.FileName,spec.Hash,spec.Bytes);
            ZipFile.ExtractToDirectory(zip,Path.Combine(stage,"engine"));
            if(!File.Exists(Tool(stage)))throw new InvalidDataException();
            File.Delete(zip);Directory.Move(stage,folder);
        }
        finally
        {
            gate.Release();
            if(Directory.Exists(stage))Directory.Delete(stage,true);
        }
    }
    internal static async Task<int> Intent(string query)
    {
        if(!Available || Showcase.Enabled)throw new InvalidOperationException("缺少本機模型");
        if(ModelDesk.Choice==4){var intent=await ModelDesk.Remote(query);return intent>=0?intent:throw new InvalidDataException();}
        var choice=ModelDesk.Choice;bool gpu=ModelDesk.Vulkan;
        var root=Root(choice,gpu);
        await gate.WaitAsync();
        string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".txt");
        try
        {
            var prompt="<|im_start|>system\n任務是判斷停車偏好，僅可選「綜合、就近、省錢、空位」。少走路、靠近、長輩選就近；省錢、便宜、減少開銷選省錢；不排隊、好停、空車位多選空位；只給時間、預算上限或地點則選綜合。<|im_end|>\n<|im_start|>user\n"
                +query.Replace("<","").Replace(">","")+" /no_think<|im_end|>\n<|im_start|>assistant\n<think>\n\n</think>\n\n偏好：";
            await File.WriteAllTextAsync(file,prompt,new UTF8Encoding(false));
            var start=new ProcessStartInfo(Tool(root)){UseShellExecute=false,CreateNoWindow=true,
                WorkingDirectory=Path.Combine(root,"engine"),RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8};
            foreach(var arg in new[]{"-m",Path.Combine(root,ModelDesk.Choices[choice-1].FileName),"-ngl",gpu?"99":"0","--no-conversation","--no-display-prompt","--no-warmup",
                "-t","5","-c","1024","-n","10","--temp","0","--grammar","root ::= \"綜合\" | \"就近\" | \"省錢\" | \"空位\"","-f",file})
                start.ArgumentList.Add(arg);
            using var process=Process.Start(start)!;
            var output=process.StandardOutput.ReadToEndAsync();
            var log=process.StandardError.ReadToEndAsync();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try{await process.WaitForExitAsync(timeout.Token);}
            catch(OperationCanceledException){if(!process.HasExited)process.Kill(true);throw;}
            await log;
            string value=(await output).Trim();
            int mode=Array.FindIndex(RequestPlan.Labels,x=>value.StartsWith(x,StringComparison.Ordinal));
            if(process.ExitCode!=0 || mode<0)throw new InvalidDataException();
            return mode;
        }
        finally{gate.Release();File.Delete(file);}
    }
}
