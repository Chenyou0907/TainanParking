using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Parking;

internal record BuildAsset(Version Version,string Url,string Digest,long Bytes);
internal static class Distribution
{
    static readonly HttpClient client=new(){Timeout=TimeSpan.FromMinutes(5)};
    internal static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs","TainanParking");
    internal static readonly string Link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        "臺南智慧停車決策與導航系統.lnk");
    internal static string Binary(string root,Version version)=>Path.Combine(root,"v"+version,"TainanParking.exe");
    internal static BuildAsset Decode(JsonElement data)
    {
        if(data.GetProperty("draft").GetBoolean() || data.GetProperty("prerelease").GetBoolean())throw new InvalidDataException();
        var v=Releases.ParseTag(data.GetProperty("tag_name").GetString())??throw new InvalidDataException();
        string file=$"TainanParking-v{v}-win-x64.exe";
        var asset=data.GetProperty("assets").EnumerateArray().Single(a=>a.GetProperty("name").GetString()==file);
        var url=Releases.History+"/download/v"+v+"/"+file;
        var digest=asset.GetProperty("digest").GetString()??"";
        var bytes=asset.GetProperty("size").GetInt64();
        if(asset.GetProperty("browser_download_url").GetString()!=url || bytes is <1 or >250000000
            || digest.Length!=71 || !digest.StartsWith("sha256:") || !digest[7..].All(Uri.IsHexDigit))
            throw new InvalidDataException("版本檔案來源或驗證值無效");
        return new(v,url,digest[7..],bytes);
    }
    internal static async Task<BuildAsset> Official(Version? version=null)
    {
        if(Showcase.Enabled)throw new InvalidOperationException();
        var suffix=version==null?"latest":"tags/v"+version;
        using var req=new HttpRequestMessage(HttpMethod.Get,"https://api.github.com/repos/Chenyou0907/TainanParking/releases/"+suffix);
        req.Headers.UserAgent.ParseAdd("TainanParking/"+Releases.Current);
        using var response=await client.SendAsync(req);
        using var json=JsonDocument.Parse(await response.EnsureSuccessStatusCode().Content.ReadAsStreamAsync());
        var item=Decode(json.RootElement);
        if(version!=null && item.Version!=version)throw new InvalidDataException();
        return item;
    }
    internal static bool Valid(string file,BuildAsset asset)
    {
        if(!File.Exists(file) || new FileInfo(file).Length!=asset.Bytes)return false;
        using var src=File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(src)).Equals(asset.Digest,StringComparison.OrdinalIgnoreCase)
            && FileVersionInfo.GetVersionInfo(file).FileVersion==asset.Version+".0";
    }
    internal static async Task<string> Stage(BuildAsset asset,string root,string? local=null)
    {
        var target=Binary(root,asset.Version);
        if(Valid(target,asset))return target;
        if(File.Exists(target))throw new IOException("已安裝的檔案未通過驗證，請先確認 "+target);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var tmp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            if(local!=null)File.Copy(local,tmp);
            else
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));
                using var response=await client.GetAsync(asset.Url,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
                using var input=await response.EnsureSuccessStatusCode().Content.ReadAsStreamAsync(timeout.Token);
                using var output=File.Open(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                byte[] buffer=new byte[81920];int read;
                while((read=await input.ReadAsync(buffer,timeout.Token))!=0)
                {
                    if(output.Length+read>asset.Bytes)throw new InvalidDataException();
                    await output.WriteAsync(buffer.AsMemory(0,read),timeout.Token);
                }
            }
            if(!Valid(tmp,asset))throw new InvalidDataException("版本或 SHA-256 不符，保留原版");
            File.Move(tmp,target);
            return target;
        }
        finally {if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal static void Activate(string target,string link)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        string tmp=link+"."+Guid.NewGuid().ToString("N")+".lnk";
        try
        {
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true)!)!;
            dynamic shortcut=shell.CreateShortcut(tmp);
            shortcut.TargetPath=target;
            shortcut.WorkingDirectory=Path.GetDirectoryName(target)!;
            shortcut.Description="臺灣智慧停車與交通決策系統";
            shortcut.Save();
            if(!string.Equals((string)shell.CreateShortcut(tmp).TargetPath,target,StringComparison.OrdinalIgnoreCase))
                throw new IOException("捷徑驗證失敗");
            File.Move(tmp,link,true);
        }
        finally {if(File.Exists(tmp))File.Delete(tmp);}
    }
}

public partial class MainWindow
{
    bool installing;
    bool Installed=>string.Equals(Environment.ProcessPath,Distribution.Binary(Distribution.Root,Releases.Current),
        StringComparison.OrdinalIgnoreCase);
    async Task AutoInstall()
    {
        try
        {
            if(!Installed || store?.Value("auto-install")!=1 || Showcase.Enabled)return;
            installing=true;
            var latest=await Distribution.Official();
            if(ready && latest.Version>Releases.Current)
            {
                var file=await Distribution.Stage(latest,Distribution.Root);
                if(!ready || store?.Value("auto-install")!=1)return;
                Distribution.Activate(file,Distribution.Link);
                Notify("已更新至 v"+latest.Version+"，下次從開始功能表啟用");
            }
        }
        catch {if(ready)Tell("未完成自動更新，請至版本管理檢查。");}
        finally {installing=false;}
    }
    void InstallWizard(object sender,RoutedEventArgs e)
    {
        if(Showcase.Enabled)return;
        OpenSheet("安裝與版本管理");
        Line("目前執行 "+Releases.Tag+(Installed?"　已安裝":"　可攜版"),true);
        Line(@"透過 GitHub 驗證正式版雜湊與檔案版本。依版本安裝至 %LOCALAPPDATA%\Programs\TainanParking，並切換開始功能表捷徑。");
        Line("只影響下一次從捷徑啟動的版本。回退不會還原資料，請先備份。若舊版沒有版本管理，請用較新的可攜版重新設定。");
        var automatic=new CheckBox{Content="從安裝版啟動時自動下載新版並切換捷徑",IsChecked=store?.Value("auto-install")==1};
        automatic.Click+=(_,_)=>Safely(db=>db.Put("auto-install",automatic.IsChecked==true?"1":"0"));
        SheetBody.Children.Add(automatic);
        void Option(string label,Version? version)
        {
            ActionButton(label,async (_,_)=>{
                if(installing){Tell("版本檢查或安裝進行中");return;}
                installing=true;
                OpenSheet("確認版本");
                var state=Line("正在比對 GitHub 正式版本…");
                try
                {
                    var asset=await Distribution.Official(version);
                    if(!ready || !Sheet.IsVisible || !SheetBody.Children.Contains(state))return;
                    state.Text=$"v{asset.Version}　{asset.Bytes/1048576d:0.0} MB　·　"+Distribution.Binary(Distribution.Root,asset.Version);
                    Line("SHA-256　"+asset.Digest);
                    bool rollback=asset.Version<Releases.Current;
                    Line(rollback?"回退時會關閉自動更新。原本程式與資料會保留。":"完成後請關閉目前視窗，再從開始功能表開啟。");
                    ActionButton("確認安裝並切換捷徑",async (button,_)=>{
                        if(installing)return;
                        installing=true;
                        ((Button)button).IsEnabled=false;
                        state.Text="正在取得並驗證程式…";
                        try
                        {
                            string? local=asset.Version==Releases.Current && Distribution.Valid(Environment.ProcessPath!,asset)
                                ?Environment.ProcessPath:null;
                            var path=await Distribution.Stage(asset,Distribution.Root,local);
                            if(!ready)return;
                            if(rollback)store?.Put("auto-install","0");
                            Distribution.Activate(path,Distribution.Link);
                            state.Text="已將開始功能表捷徑指向 v"+asset.Version;
                            Notify(state.Text);
                        }
                        catch(Exception ex){state.Text="未切換捷徑　"+ex.Message;Tell(state.Text);}
                        finally {installing=false;}
                    });
                }
                catch(Exception ex){state.Text="查詢失敗　"+ex.Message;}
                finally {installing=false;}
            });
        }
        Option("安裝目前正式版",Releases.Current);
        Option("取得最新正式版",null);
        var older=new HashSet<Version>{new(6,0,0),new(5,9,0),new(5,8,0),new(5,7,0),new(5,6,0),new(5,5,0),new(5,4,0),new(5,3,0),new(5,2,0),new(5,1,0),new(5,0,0),new(4,9,0),new(4,8,0),new(4,7,0),new(4,6,0),new(4,5,0),new(4,4,0),new(4,3,0),new(4,2,0),new(4,1,0),new(4,0,0),new(3,5,0),new(2,6,0),new(2,0,0)};
        if(Directory.Exists(Distribution.Root))
        foreach(var path in Directory.EnumerateDirectories(Distribution.Root))
            if(Releases.ParseTag(Path.GetFileName(path)) is Version v && v>=new Version(1,8,0))older.Add(v);
        foreach(var v in older.Where(v=>v<Releases.Current).OrderDescending())Option("回退至 v"+v,v);
    }
}
