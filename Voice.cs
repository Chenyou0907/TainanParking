using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Windows.Media.Capture;
using Windows.Media.SpeechRecognition;
using Windows.Security.Authorization.AppCapabilityAccess;

namespace Parking;

internal record VoiceHelp(string Message,string? Settings=null)
{
    internal static readonly VoiceHelp Microphone=new(
        "Windows 未允許使用麥克風。請檢查「麥克風存取權」和「讓桌面應用程式存取您的麥克風」。","privacy-microphone");
    internal static readonly VoiceHelp Online=new(
        "Windows 尚未允許線上語音辨識。開啟後，語音可能由 Microsoft 線上處理。","privacy-speech");
    internal static readonly VoiceHelp Device=new(
        "找不到可用的麥克風。請確認裝置已接上，並在音效設定中選擇輸入裝置。","sound");
    internal static readonly VoiceHelp Language=new(
        "Windows 無法使用臺灣中文辨識。請檢查中文（台灣）的語音套件，或在輸入框按 Win + H。","speech");

    internal static VoiceHelp Failure(Exception error)=>unchecked((uint)error.HResult) switch
    {
        0x80070005=>Microphone,
        0x80045509=>Online,
        0xC00DABE0=>Device,
        0x8004503A=>Language,
        _=>new($"Windows 語音辨識未完成（0x{error.HResult:X8}）。可在輸入框按 Win + H 或直接打字。","speech")
    };

    internal static VoiceHelp Failure(SpeechRecognitionResultStatus status)=>status switch
    {
        SpeechRecognitionResultStatus.MicrophoneUnavailable=>Device,
        SpeechRecognitionResultStatus.TopicLanguageNotSupported or SpeechRecognitionResultStatus.GrammarLanguageMismatch=>Language,
        SpeechRecognitionResultStatus.NetworkFailure=>new("無法連到 Windows 語音服務。請檢查網路後再試。"),
        SpeechRecognitionResultStatus.UserCanceled=>new("已取消語音輸入，可直接打字。"),
        SpeechRecognitionResultStatus.TimeoutExceeded or SpeechRecognitionResultStatus.PauseLimitExceeded
            or SpeechRecognitionResultStatus.AudioQualityFailure=>new("沒有聽清楚，請靠近麥克風再試一次。"),
        _=>new($"語音辨識未完成（{status}）。可在輸入框按 Win + H 或直接打字。","speech")
    };
}

internal static class VoiceAccess
{
    internal static bool Denied(AppCapabilityAccessStatus? state)=>
        state is AppCapabilityAccessStatus.DeniedBySystem or AppCapabilityAccessStatus.DeniedByUser;

    // A desktop build without package identity may not expose a capability status.
    internal static async Task<bool> Check(AppCapabilityAccessStatus? state,Func<bool> confirm,
        Func<Task<AppCapabilityAccessStatus>> request,Func<Task> checkDevice,Action<VoiceHelp> help)
    {
        if(Denied(state)){help(VoiceHelp.Microphone);return false;}
        if(!confirm())return false;
        if(state==AppCapabilityAccessStatus.UserPromptRequired)
        {
            state=await request();
            if(Denied(state))return false; // Do not prompt again after a Windows refusal.
        }
        if(state!=AppCapabilityAccessStatus.Allowed)await checkDevice();
        return true;
    }

    internal static async Task CheckDevice()
    {
        using var test=new MediaCapture();
        await test.InitializeAsync(new MediaCaptureInitializationSettings{
            StreamingCaptureMode=StreamingCaptureMode.Audio,MediaCategory=MediaCategory.Speech});
    }
}

public partial class MainWindow
{
    bool VoicePrompt(string title,string message,string accept)
    {
        var body=new StackPanel{Margin=new(22)};
        var dialog=new Window{
            Owner=this,Title=title,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,Width=450,SizeToContent=SizeToContent.Height,
            FontFamily=FontFamily,FontSize=14,Background=(System.Windows.Media.Brush)FindResource("Card"),
            Foreground=Foreground,Content=body};
        dialog.Resources.MergedDictionaries.Add(Resources);
        body.Children.Add(new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,LineHeight=24});
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,18,0,0)};
        var no=new Button{Content="先不用",IsCancel=true};
        var yes=new Button{Content=accept,Style=(Style)FindResource("Primary")};
        yes.Click+=(_,_)=>dialog.DialogResult=true;
        buttons.Children.Add(no);buttons.Children.Add(yes);body.Children.Add(buttons);
        dialog.Loaded+=(_,_)=>no.Focus();
        return dialog.ShowDialog()==true;
    }

    async Task<string?> Dictate(TextBlock info,CancellationToken stop)
    {
        void Help(VoiceHelp help)
        {
            if(stop.IsCancellationRequested)return;
            info.Text=help.Message;
            if(help.Settings==null || !VoicePrompt("語音輸入",help.Message+"\n\n要開啟 Windows 設定嗎？調整後請再按「語音輸入」。","開啟設定"))return;
            try{Process.Start(new ProcessStartInfo("ms-settings:"+help.Settings){UseShellExecute=true});}
            catch{info.Text="無法開啟設定。"+help.Message;}
        }
        try
        {
            AppCapability? mic=null;
            AppCapabilityAccessStatus? status=null;
            try{mic=AppCapability.Create("microphone");status=mic.CheckAccess();}
            catch(Exception ex) when(ex is not UnauthorizedAccessException){ /* Use the audio-only check after consent. */ }
            info.Text="未啟用語音輸入，可直接打字。";
            if(!await VoiceAccess.Check(status,
                ()=>VoicePrompt("麥克風授權","是否允許這次使用麥克風？\n\nWindows 會將這次說話的內容轉成文字，語音可能由 Microsoft 線上處理。辨識後只會填入輸入框。","允許這次使用"),
                async ()=>await mic!.RequestAccessAsync(),VoiceAccess.CheckDevice,Help))return null;
            stop.ThrowIfCancellationRequested();
            using var speech=new SpeechRecognizer(new Windows.Globalization.Language("zh-TW"));
            speech.Timeouts.InitialSilenceTimeout=TimeSpan.FromSeconds(8);
            var compiled=await speech.CompileConstraintsAsync().AsTask(stop);
            if(compiled.Status!=SpeechRecognitionResultStatus.Success){Help(VoiceHelp.Failure(compiled.Status));return null;}
            stop.ThrowIfCancellationRequested();
            info.Text="請說出停車需求…";
            var result=await speech.RecognizeAsync().AsTask(stop);
            if(result.Status!=SpeechRecognitionResultStatus.Success){Help(VoiceHelp.Failure(result.Status));return null;}
            if(string.IsNullOrWhiteSpace(result.Text))info.Text="未辨識出文字，請再試一次。";
            else info.Text="請核對文字後按「分析需求」。";
            return result.Text;
        }
        catch(OperationCanceledException){return null;}
        catch(Exception ex){Help(VoiceHelp.Failure(ex));return null;}
    }
}
