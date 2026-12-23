using System.IO;
using System.Text.Json;

namespace Parking;

internal static class Verification
{
    public static async Task Main(string[] args)
    {
        int passed=0;
        void Check(bool ok, string label)
        {
            if(!ok) throw new Exception(label);
            Console.WriteLine($"PASS {++passed} {label}");
        }

        var now = new DateTime(2026,12,23,10,0,0);
        var first = new Lot("a","測試,場名","中西區","地址","",0,100,now,23.0,120.2);
        var next = first with { Code="b", Name="第二場", Free=10, Lat=23.001 };
        var old = first with { Code="c", Free=12, Updated=now.AddMinutes(-31) };
        var invalid = next with { Code="d", Free=101 };
        var far = next with { Code="e", Lat=23.005, Free=78 };
        List<Lot> items=[first,next,old,invalid,far];
        Check(first.State(now)=="已滿" && next.State(now)=="偏少" && far.State(now)=="充足","狀態與一成邊界");
        Check(old.State(now)=="過期" && !invalid.Fresh(now) && !first.Fresh(now.AddMinutes(-6)),"排除過期、超量、未來時間");
        Check(Lot.Nearby(items,first,now).Select(x=>x.Code).SequenceEqual(["b","e"]),"替代場排除無效資料並按距離排序");
        Check(next.Distance(first) is >0.110 and <0.112,"直線距離換算");
        Check(Lot.Alerts(items,[first with { Free=3 }],["a"],now).Length==1 &&
            Lot.Alerts(items,[first with { Free=3 }],[],now).Length==0,"僅收藏場從已滿轉有位才通知");
        var parsed=Feed.Parse("""
        {"data":[{"code":"x","name":"測試","car":"3","car_total":8,"update_time":"2026-12-23 10:00:00","lnglat":"23.001,120.200"},{"code":"x","name":"重複"}]}
        """);
        Check(parsed.Count==1 && parsed[0].Located && parsed[0].Free==3,"字串數字、座標順序、代碼去重");
        bool rejected=false;
        try { Feed.Parse("""{"data":[]}"""); } catch (InvalidDataException) { rejected=true; }
        Check(rejected,"空回應拒絕取代舊資料");
        var folder=Directory.CreateTempSubdirectory("parking-check-").FullName;
        try
        {
            var path=Path.Combine(folder,"selection.json");
            Export.Write(path,items,["a","e"],now);
            using var json=JsonDocument.Parse(File.ReadAllText(path));
            Check(json.RootElement.EnumerateArray().Select(row=>row.GetProperty("Code").GetString())
                .SequenceEqual(["a","e"]),"JSON 僅有勾選的兩筆");
            path=Path.Combine(folder,"selection.csv");
            Export.Write(path,items,["a"],now);
            Check(File.ReadAllLines(path).Length==2 && File.ReadAllText(path).Contains("\"測試,場名\""),"CSV 選取、中文、逗號跳脫");
            using (var db=new Store(folder))
            {
                db.Save(items,now); db.Save(items,now); db.Star("a",true);
            }
            using var reopened=new Store(folder);
            Check(reopened.Stars().Contains("a") && reopened.Last().Count==5,"重開資料庫保留收藏與快照");
            Check(reopened.History("a",now).Count==1 && reopened.History("c",now).Count==0 &&
                  reopened.History("a",now.AddHours(25)).Count==0,"歷史去重、過期與時間範圍");
        }
        finally { Directory.Delete(folder,true); }
        if (args.Contains("--live"))
        {
            var live = await Feed.Fetch();
            Check(live.Any(x=>x.Fresh(Lot.Now) && x.Located), $"市府連線，回傳 {live.Count} 場");
        }
        Console.WriteLine($"{passed} checks passed");
    }
}
