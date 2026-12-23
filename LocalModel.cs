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
    const string ModelHash="9465e63a22add5354d9bb4b99e90117043c7124007664907259bd16d043bb031";
    static readonly string local=Path.Combine(Store.Folder,"AI-b13640");
    static readonly string portable=Path.Combine(AppContext.BaseDirectory,"AI-b13640");
    static readonly SemaphoreSlim gate=new(1,1);
    static string Root=>File.Exists(Path.Combine(portable,Model))?portable:local;
    static string Tool(string dir)=>Path.Combine(dir,"engine","llama-completion.exe");
    internal static bool Available=>File.Exists(Tool(Root)) && File.Exists(Path.Combine(Root,Model));
    static async Task<bool> Matches(string path,string hash)
    {
        using var input=File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(input)).Equals(hash,StringComparison.OrdinalIgnoreCase);
    }
    internal static async Task Install(IProgress<string> status)
    {
        if(Showcase.Enabled || !await gate.WaitAsync(0))throw new InvalidOperationException("目前忙碌");
        string stage=local+"-"+Guid.NewGuid().ToString("N");
        try
        {
            if(Available)return;
            if(Directory.Exists(local))throw new IOException("模型資料夾已有其他檔案，請先檢查");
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
                if(!await Matches(path,expected))throw new InvalidDataException("下載驗證失敗");
                return path;
            }
            string zip=await Download("https://github.com/ggml-org/llama.cpp/releases/download/b13640/"+Engine,Engine,EngineHash,27765244);
            await Download("https://huggingface.co/Qwen/Qwen3-0.6B-GGUF/resolve/23749fefcc72300e3a2ad315e1317431b06b590a/"+Model,Model,ModelHash,639446688);
            ZipFile.ExtractToDirectory(zip,Path.Combine(stage,"engine"));
            if(!File.Exists(Tool(stage)))throw new InvalidDataException();
            File.Delete(zip);Directory.Move(stage,local);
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
        await gate.WaitAsync();
        string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".txt");
        try
        {
            var prompt="<|im_start|>system\n任務是判斷停車偏好，僅可選「綜合、就近、省錢、空位」。少走路、靠近、長輩選就近；省錢、便宜、減少開銷選省錢；不排隊、好停、空車位多選空位；只給時間、預算上限或地點則選綜合。<|im_end|>\n<|im_start|>user\n"
                +query.Replace("<","").Replace(">","")+" /no_think<|im_end|>\n<|im_start|>assistant\n<think>\n\n</think>\n\n偏好：";
            await File.WriteAllTextAsync(file,prompt,new UTF8Encoding(false));
            var start=new ProcessStartInfo(Tool(Root)){UseShellExecute=false,CreateNoWindow=true,
                WorkingDirectory=Path.Combine(Root,"engine"),RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8};
            foreach(var arg in new[]{"-m",Path.Combine(Root,Model),"--no-conversation","--no-display-prompt","--no-warmup",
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
