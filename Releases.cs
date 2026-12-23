using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;

namespace Parking;

internal static class Releases
{
    public const string History="https://github.com/Chenyou0907/TainanParking/releases";
    const string Latest="https://api.github.com/repos/Chenyou0907/TainanParking/releases/latest";
    static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(10)};
    public static readonly Version Current=Version.Parse(typeof(Releases).Assembly.GetName().Version!.ToString(3));
    public static string Tag=>"v"+Current;

    internal static Version? ParseTag(string? tag)
    {
        if (tag==null || !tag.StartsWith('v') || !Version.TryParse(tag[1..],out var value)
            || value.Build<0 || value.Revision>=0 || "v"+value!=tag) return null;
        return value;
    }
    public static async Task<Version?> Check()
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,Latest);
        request.Headers.UserAgent.ParseAdd("TainanParking/"+Current);
        using var response=await Client.SendAsync(request);
        if (response.StatusCode==HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data=json.RootElement;
        if (data.GetProperty("draft").GetBoolean() || data.GetProperty("prerelease").GetBoolean()) return null;
        return ParseTag(data.GetProperty("tag_name").GetString());
    }
}

public partial class MainWindow
{
    async void CheckUpdates(object sender,RoutedEventArgs e)
    {
        CheckVersion.IsEnabled=false;
        UpdateStatus.Text="正在查詢 GitHub…";
        try
        {
            var latest=await Releases.Check();
            UpdateStatus.Text=latest==null?"尚未取得可辨識的正式版本。" :
                latest>Releases.Current?$"已有 v{latest}，請從「歷代版本與下載」取得新版。" :
                latest==Releases.Current?$"已是最新正式版 v{latest}。" :
                $"GitHub 目前的正式版為 v{latest}，本機版本較新。";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
            or KeyNotFoundException or InvalidOperationException)
        {
            UpdateStatus.Text="暫時無法確認版本，請稍後再試或查看歷代版本。";
        }
        finally { CheckVersion.IsEnabled=true; }
    }
    void VersionHistory(object sender,RoutedEventArgs e)=>Open(Releases.History);
}
