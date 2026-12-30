using System.IO;
using System.Text.Json;
using System.Net;
using System.Net.NetworkInformation;
using VoiceState=Windows.Security.Authorization.AppCapabilityAccess.AppCapabilityAccessStatus;

namespace Parking;

internal static class Verification
{
    public static async Task Main(string[] args)
    {
        int passed=0;
        void Check(bool ok, string label)
        {
            if(!ok) throw new Exception(label);
            Console.WriteLine($"PASS {System.Threading.Interlocked.Increment(ref passed)} {label}");
        }

        Check(Releases.ParseTag(Releases.Tag)==Releases.Current &&
            Releases.ParseTag("v1.10.0")>Releases.ParseTag("v1.9.9"),"正式版辨識與數字排序");
        Check(Releases.ParseTag("v1.3.0-beta")==null && Releases.ParseTag("v1.3")==null &&
            Releases.ParseTag("latest")==null,"排除預覽版與無效標籤");
        var pathData=Geo.ParseTrail("""{"waypoints":[{"distance":1},{"distance":2}],"routes":[{"distance":200,"duration":160,"geometry":{"coordinates":[[120,23],[120.001,23.001]]}}]}""");
        Check(pathData.Steps[0].Lat==23 && pathData.Time.Seconds==160,"步行折線經緯與秒數");
        var poi=Geo.ParseStops("""{"elements":[{"center":{"lat":23,"lon":120},"tags":{"amenity":"bicycle_rental","brand":"YouBike"}},{"lat":23,"lon":120,"tags":{"amenity":"bicycle_rental"}}]}""");
        Check(poi[0].Name.StartsWith("YouBike") && poi[1].Name.StartsWith("單車"),"設施中心與品牌辨識");
        var ask=RequestPlan.Parse("我要去台南火車站附近吃飯，預計停三小時，預算100元，希望走路不超過五分鐘。");
        Check(ask.Places.Single()=="台南火車站" && ask.Minutes==180 && ask.Budget==100 && ask.WalkMinutes==5,"中文規劃條件");
        Check(ask.Fits(100,new(200,300)) && !ask.Fits(100,new(200,300.01)) && !ask.Fits(null,new(1,1))
            && !ask.Fits(101,new(10,30)),"路網秒數、預算邊界與費率未知");
        var two=RequestPlan.Parse("赤崁樓＋臺南車站，停一個小時半，預算一百五十元，想省錢");
        Check(two.Minutes==90 && two.Places.Length==2 && two.Budget==150 && two.Mode==2,"雙目的地與省錢偏好");
        Check(RequestPlan.Parse("安平古堡，空位多").Mode==3 && RequestPlan.Parse("臺南車站，就近停車").Mode==1,"空位與就近意圖");
        var mid=Geo.Unproject(new System.Windows.Point(1048576,1048576),13);
        Check(mid.Lat==0 && mid.Lon==0,"地圖反投影");
        Check(Geo.Pixels(500,23,15)>Geo.Pixels(300,23,15) &&
            Math.Abs(Geo.Pixels(500,23,15)*2-Geo.Pixels(500,23,16))<0.01,"半徑圈與層級");
        var camera=new MapCamera();
        var center=new System.Windows.Point(7000000,3600000);
        var offset=new System.Windows.Vector(101,-63);
        camera.Set(center,15);
        camera.Pan(offset);
        Check(camera.Center+offset==center,"地圖拖曳方向與位移");
        camera.Pan(-offset);
        camera.Scale(1,offset);
        Check(camera.Zoom==16 && camera.Center+offset==
            new System.Windows.Point(2*(center.X+offset.X),2*(center.Y+offset.Y)),"游標所在地縮放後固定");
        camera.Scale(-1,offset);
        Check(camera.Center==center && camera.Zoom==15,"連續放大縮小回到原位");
        camera.Scale(20,default);
        Check(camera.Zoom==18 && camera.Center.X==center.X*8,"地圖最大層級");
        camera.Scale(-20,default);
        Check(camera.Zoom==11 && camera.Center.Y==center.Y/16,"地圖最小層級");
        camera.Pan(new System.Windows.Vector(1e8,-1e8));
        Check(camera.Center.X==0 && camera.Center.Y==256*(1<<11),"投影邊界限制");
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
        var multi=Feed.Parse("""
        {"data":[{"code":"a","name":"測試","car":1,"car_total":8,"moto":9,"moto_total":12,"update_time":"2026-12-23 10:00:00"}]}
        """).Single();
        var bike=multi.As("moto")!;
        Check(bike.Free==9 && bike.Total==12 && bike.Key!="a" && multi.As("carGreen")==null,
            "多車種容量與缺漏欄位");
        Check(Lot.Alerts([bike with {Free=0}],[bike],["a"],now).Length==0 &&
            Lot.Alerts([bike with {Free=0}],[bike],[bike.Key],now).Length==1,"收藏提醒區分車種");
        int? Bill(string fee,int minutes,string kind="car")=>Planner.Price(fee,kind,now,now.AddMinutes(minutes));
        Check(Bill("每小時 20 元",61)==40 && Bill("1小時20元",60)==20,"計費單位與進位");
        Check(Bill("每半小時10元當日最高上限100元",321)==100 &&
            Bill("每小時 20 元,每日上限100元",870)==120,"每日上限及跨午夜");
        Check(Bill("",15)==null && Bill("每小時20元假日另計",60)==null &&
            Bill("每小時20元",30,"moto")==null,"不猜複雜與其他車種費率");
        const string mixed="汽車每半小時10元當日最高上限160元,機車每小時10元當日最高上限30元";
        Check(Bill(mixed,120)==40 && Bill(mixed,120,"moto")==20,"雙車種費率拆分");
        var underground=far with {Name="地下停車場",Fee="每小時 20 元"};
        List<Choice> Rank(int mode,bool rain=false)=>Planner.Rank([first,next,old,invalid,underground],
            first,now,90,mode,rain,1);
        Check(Rank(1).First().Site==next && Rank(2).Single().Price==40 &&
            Rank(3).First().Site==underground && Rank(0).Count==2,"排序、未知費率與無效車位排除");
        Check(Math.Abs(Rank(0,true).Single(x=>x.Site==underground).Points-
            Rank(0).Single(x=>x.Site==underground).Points-15)<.001,"模擬雨天加分");
        List<(DateTime,int)> samples=[(now.AddMinutes(-15),4),(now.AddMinutes(-10),6),
            (now.AddMinutes(-5),8),(now,10)];
        Check(Planner.Predict(samples,next,now)!.SequenceEqual([16,22,34]),"線性趨勢三種時間");
        Check(Planner.Predict(samples.Take(3).ToList(),next,now)==null &&
            Planner.Predict(samples,next,now.AddMinutes(11))==null,"樣本不足與最新時間門檻");
        Check(Planner.Predict(samples,next with {Total=12},now)!.All(n=>n==12) &&
            Planner.Predict(samples.Select(p=>(p.Item1,10-p.Item2)).ToList(),first,now)!.All(n=>n==0),
            "推估限制於有效容量");
        Check(first.Route.Contains("destination=23,120.2&") &&
            Planner.Qr(first).Take(4).SequenceEqual(new byte[]{137,80,78,71}),"導航網址與 QR 圖檔");
        Check(Analysis.Risk([0,3,20],100,0).StartsWith("高") && Analysis.Risk(null,50,1)=="樣本不足","風險門檻");
        var backtest=Enumerable.Range(0,9).Select(i=>(now.AddMinutes(5*i),i+1)).ToList();
        Check(Analysis.Errors(backtest,next,15,now.AddMinutes(40)).SequenceEqual([0,0,0]),"僅以過去資料回測");
        Check(Planner.Rank([next,far],first,now,60,0,false,3,100,0,0)[0].Site==next,"距離優先權重");
        var terms=new FareTerms(30,15,90,30,10,5);
        var fare=new Meter("",terms,"k",23,120);
        var timedTrip=new Trip(1,"測試","car",now,fare.Pack(),60);
        Check(timedTrip.Calculate(now.AddMinutes(31))==5 && timedTrip.Calculate(now.AddHours(5))==80,"折抵與日上限");
        Check(fare.Next(timedTrip,now.AddMinutes(58))==now.AddMinutes(60),"跳表時間");
        var folder=Directory.CreateTempSubdirectory("parking-check-").FullName;
        try
        {
            var pdf=Path.Combine(folder,"test.pdf");
            ParkingReport.Save(pdf,Enumerable.Repeat(first,21).ToArray(),now);
            Check(File.ReadAllBytes(pdf).Take(4).SequenceEqual("%PDF"u8.ToArray()),"多頁分析 PDF 產生");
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
            using(var previous=new Store(folder))
            {
                previous.Light=true;
                previous.Begin(underground,now,60);
            }
            using var reopened=new Store(folder);
            Check(reopened.Stars().Contains("a") && reopened.Last().Count==5,"重開資料庫保留收藏與快照");
            Check(reopened.History("a",now).Count==1 && reopened.History("c",now).Count==0 &&
                  reopened.History("a",now.AddHours(25)).Count==0,"歷史去重、過期與時間範圍");
            reopened.Save([multi],now);
            Check(reopened.History(bike.Key,now).Single().Free==9 &&
                reopened.History("a",now).Single().Free==1 && reopened.Last()[0].As("moto")!.Free==9,
                "歷史與快照依車種讀取");
            Check(reopened.At(now)["a"].Free==1 && !reopened.At(now.AddMinutes(-1)).ContainsKey("a"),"歷史熱圖不取未來值");
            for(int day=1;day<=3;day++)
            foreach(int h in new[]{8,14})
            foreach(int m in new[]{0,5})
            {
                var date=now.Date.AddDays(-day).AddHours(h).AddMinutes(m);
                reopened.Save([next with{Code="hour",Free=h,Updated=date}],date);
            }
            Check(reopened.Best("hour",now).Contains("14 時"),"多日同時段比較");
            var trip=reopened.Active()!;
            Check(reopened.Light && trip.Start==now && !trip.Due(now.AddMinutes(59)) && trip.Due(now.AddHours(1)),
                "主題、進行中的計時與提醒門檻");
            Check(reopened.Finish(trip,now.AddMinutes(75),25) && !reopened.Finish(trip,now.AddHours(2),20)
                && reopened.Active()==null,"同一趟只結算一次");
            var row=reopened.ReadTrips(now).Single();
            Check(row.Paid==25 && row.Estimate==40 && reopened.ReadTrips(now.AddMonths(-1)).Count==0,
                "依月份分組並區別實付與估算");
            Check(MainWindow.LowAlerts([far],[far with{Free=3}],now,3).Length==1 &&
                MainWindow.LowAlerts([far],[far with{Free=3}],now,0).Length==0,"收藏門檻與關閉");
            reopened.Put("low","3");
            reopened.SavePlace(new Place("測試",23,120.2));
            var bookmark=reopened.Places().Single();
            reopened.Note(trip.Id,new("B1","A","120","電梯旁",Planner.Qr(first)));
            var backup=Path.Combine(folder,"test.db");
            reopened.Backup(backup);
            reopened.Forget(bookmark.Id);
            reopened.Put("low","9");
            reopened.Note(trip.Id,new("","","","",null));
            bool invalidBackup=false;
            try {reopened.Restore(path);} catch {invalidBackup=true;}
            Check(invalidBackup && reopened.Value("low")==9,"拒絕無效檔案且保留現況");
            var original=reopened.Restore(backup);
            Check(File.Exists(original) && reopened.Value("low")==3 && reopened.Places().Single()==bookmark,
                "還原設定與地點並保留原始資料庫");
            Check(reopened.Note(trip.Id).Space=="120" && reopened.Note(trip.Id).Photo!.Length>100,
                "車位與照片完整還原");
            reopened.Begin(bike,now,10);
            reopened.Finish(reopened.Active()!,now.AddMinutes(8),null);
            Check(reopened.ReadTrips(now).First().Cost=="待確認" ||
                reopened.ReadTrips(now).Last().Cost=="待確認","未填金額且無費率不當免費");
        }
        finally { Directory.Delete(folder,true); }
        var prof=Arrival.Profile(Enumerable.Range(0,14).SelectMany(d=>new[]{9,10}.SelectMany(h=>new[]{0,5}
            .Select(m=>(new DateTime(2026,6,1,h,m,0).AddDays(d),h==9?0:15)))).ToList());
        Check(prof.Length==4 && prof.Single(x=>x.Weekend&&x.Hour==9).Days==4,"區分快照的平日週末與不重複日期");
        Check(Arrival.Best(prof,new DateTime(2026,6,1,9,25,0))?.Hour==10 && Arrival.Best([],now)==null,"較低滿位率與缺值拒推");
        Check(Tour.Orders([1,2,3]).Count()==6,"四站固定首站後排列");
        var matrix=new double[,]{{0,60,60,90},{60,0,60,60},{60,60,0,60},{90,60,60,0}};
        var tourSites=new[]{first,next,first with{Fee="每小時20元",Vehicle="car"},next with{Fee="每小時20元",Vehicle="car"}};
        Check(Tour.Choose(tourSites,2,matrix,matrix,now,20,true,false,new())?.Bill==20 &&
            Tour.Choose(tourSites,2,matrix,matrix,now,20,false,false,new())?.Bill==40,"分次進位與全程停車費");
        matrix[0,1]=matrix[1,0]=double.PositiveInfinity;
        Check(Tour.Choose(tourSites,2,matrix,matrix,now,20,true,false,new())==null,"不可通行時不估算");
        var shape=Geo.Structures("""{"elements":[{"type":"node","id":1,"lat":23,"lon":120},{"type":"node","id":2,"lat":23.001,"lon":120},{"type":"node","id":3,"lat":23,"lon":120.001},{"type":"way","nodes":[1,2,3,1],"tags":{"building":"yes"}}]}""",
            first with{Lat=23,Lon=120});
        Check(shape.Single().Building && shape[0].Shape[1].Y<0 && shape[0].Shape[2].X>0,"建物閉合及北、東投影");
        var press=AreaScore.Sum("test",[first with{Updated=now,Total=20,Free=10},first with{Updated=now,Total=80,Free=20},
            first with{Updated=now.AddDays(-1),Free=0,Total=300}],now);
        Check(press.Pressure==70 && AreaScore.Sum("test",[],now).Pressure==null,"全市加權壓力與空集合");
        Check(AreaScore.Monday(new DateTime(2027,1,3))==new DateTime(2026,12,28),"跨年週報界線");
        Check(LinkSession.Local(System.Net.IPAddress.Parse("192.168.1.9")) &&
            !LinkSession.Local(System.Net.IPAddress.Parse("203.0.113.1")),"連動僅限私人或本機 IPv4");
        int prompts=0,requests=0,probes=0,help=0;
        Task<bool> VoiceTest(VoiceState? status,bool yes,VoiceState result=VoiceState.Allowed)=>
            VoiceAccess.Check(status,()=>{prompts++;return yes;},
                ()=>{requests++;return Task.FromResult(result);},
                ()=>{probes++;return Task.CompletedTask;},h=>{if(h==VoiceHelp.Microphone)help++;});
        Check(!await VoiceTest(VoiceState.Allowed,false) && prompts==1 && probes==0 && requests==0,"語音拒絕後不接觸裝置");
        Check(!await VoiceTest(VoiceState.DeniedByUser,true) && !await VoiceTest(VoiceState.DeniedBySystem,true)
            && help==2 && prompts==1 && requests==0 && probes==0,"使用者或系統禁止時只詢問是否開啟設定");
        Check(!await VoiceTest(VoiceState.UserPromptRequired,false) && requests==0,"不同意時不要求 Windows 授權");
        Check(!await VoiceTest(VoiceState.UserPromptRequired,true,VoiceState.DeniedByUser) &&
            requests==1 && probes==0 && help==2,"Windows 拒絕後停止且不重複詢問");
        Check(await VoiceTest(VoiceState.UserPromptRequired,true) && requests==2 && probes==0,"模擬同意後系統授權");
        Check(await VoiceTest(VoiceState.Allowed,true) && requests==2 && probes==0,"允許時不重複要求系統授權");
        Check(!await VoiceTest(null,false) && probes==0 && await VoiceTest(VoiceState.NotDeclaredByApp,true)
            && probes==1,"桌面版權限狀態不明時先徵求同意");
        Check(VoiceHelp.Failure(new UnauthorizedAccessException())==VoiceHelp.Microphone &&
            VoiceHelp.Failure(new Exception{HResult=unchecked((int)0x80045509)})==VoiceHelp.Online &&
            VoiceHelp.Failure(new Exception{HResult=unchecked((int)0x8004503A)})==VoiceHelp.Language &&
            VoiceHelp.Failure(new Exception{HResult=unchecked((int)0xC00DABE0)})==VoiceHelp.Device,
            "麥克風、線上語音、語言套件與裝置分流");
        Check(VoiceHelp.Failure(Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.TimeoutExceeded).Settings==null &&
            VoiceHelp.Failure(Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.NetworkFailure).Settings==null,
            "逾時或網路異常不誤判為權限問題");
        Check(VoiceHelp.Failure(Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.TopicLanguageNotSupported)==VoiceHelp.Language,
            "語系不支援時引導檢查語音套件");
        Check(PairNetwork.IsVirtual(NetworkInterfaceType.Ethernet,"ZeroTier Virtual Port") &&
            PairNetwork.IsVirtual(NetworkInterfaceType.Tunnel,"tunnel") &&
            !PairNetwork.IsVirtual(NetworkInterfaceType.Wireless80211,"Wi-Fi"),"區分虛擬網卡與 Wi-Fi");
        var home=new PairNetwork("家用網路",IPAddress.Parse("10.0.1.20"),false,true,true);
        var vpn=new PairNetwork("VPN",IPAddress.Parse("10.0.2.20"),true,true,true);
        var other=home with{Name="其他網路",Address=IPAddress.Parse("192.168.8.9"),Preferred=false};
        Check(PairNetwork.Sort([vpn,other,home,home,home with{Address=IPAddress.Loopback},
            home with{Address=IPAddress.Parse("169.254.100.2")},home with{Address=IPAddress.Parse("203.0.113.9")}])
            .SequenceEqual([home,other,vpn]),"一般網路優先、保留 10 開頭區網、排除無效位址並去重");
        var shortCode=new PairCode();
        shortCode.Issue(now,now.AddHours(2));
        Check(shortCode.Current(now)?.Length==8 && shortCode.Current(now.AddMinutes(5))==null,"配對碼五分鐘到期");
        shortCode.Issue(now,now.AddSeconds(15));
        Check(shortCode.Current(now.AddSeconds(15))==null,"配對碼最晚隨連動到期");
        shortCode.Issue(now,now.AddHours(2));
        string originalCode=shortCode.Current(now)!;
        string wrong=originalCode=="00000000"?"00000001":"00000000";
        Check(Enumerable.Range(0,5).All(_=>!shortCode.Redeem(wrong,now)) && !shortCode.Redeem(originalCode,now),"輸錯五次即停用配對碼");
        var session=new LinkSession();
        try
        {
            await session.Start(System.Net.IPAddress.Loopback,(_,_)=>Task.FromResult<object?>(new{ok=true}));
            using var http=new System.Net.Http.HttpClient();
            Check(session.Status.StartsWith("等待手機") && (await http.GetStringAsync(session.Address+"/")).Contains("一次性配對碼")
                && session.Status.Contains("等待配對"),"首頁和配對完成狀態分開");
            var denied=await http.GetAsync(session.Address+"/state");
            Check((int)denied.StatusCode==401,"未配對不能讀手機資料");
            async Task<System.Net.Http.HttpResponseMessage> Exchange(string code)
            {
                using var request=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post,session.Address+"/pair");
                request.Headers.Add("X-Pair-Code",code);
                return await http.SendAsync(request);
            }
            Check((await Exchange("00000000")).StatusCode==HttpStatusCode.Unauthorized,"無配對碼時拒絕交換");
            session.Code.Issue(DateTime.UtcNow,session.Expires);
            string pin=session.Code.Current(DateTime.UtcNow)!;
            using var response=await Exchange(pin);
            using var token=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            string key=token.RootElement.GetProperty("token").GetString()!;
            Check(key==new Uri(session.Url).Fragment[1..] && (await Exchange(pin)).StatusCode==HttpStatusCode.Unauthorized,
                "手動配對與 QR 同一工作階段且配對碼限用一次");
            http.DefaultRequestHeaders.Authorization=new("Bearer",key);
            Check((await http.GetStringAsync(session.Address+"/state")).Contains("true") && session.Status.StartsWith("已同步"),"配對後可同步");
        }
        finally {await session.End();}
        var atNoon=new DateTime(2026,12,23,12,0,0);
        var dialog=RequestPlan.Converse("我晚上六點要去花園夜市，預計停三小時，預算一百元，今天可能下雨，幫我找最適合的停車場。",null,atNoon);
        Check(dialog.Places.Single()=="花園夜市" && dialog.Arrive==atNoon.AddHours(6) && dialog.Minutes==180 &&
            dialog.Budget==100 && dialog.Rain,"指定晚上入場、預算、時長與下雨情境");
        var revise=RequestPlan.Converse("預算改成150元，步行放寬到十分鐘",dialog,atNoon);
        Check(revise.Budget==150 && revise.WalkMinutes==10 && revise.Arrive==dialog.Arrive && revise.Minutes==180,"續問沿用並修改條件");
        var cheap=RequestPlan.Converse("再便宜一點",revise,atNoon);
        Check(cheap.Mode==2 && cheap.Arrive==dialog.Arrive && RequestPlan.Converse("取消預算",cheap,atNoon).Budget==null,"續問省錢與取消預算");
        if(args.Contains("--gpu-test"))
        {
            ModelDesk.Vulkan=true;
            try
            {
                Check(await LocalModel.Intent("帶長輩不想走太多")==1,"Vulkan 就近");
                Check(await LocalModel.Intent("我想減少開銷")==2,"Vulkan 省錢");
                Check(await LocalModel.Intent("不要排隊喜歡好停的")==3,"Vulkan 空位");
            }
            finally{ModelDesk.Vulkan=false;}
        }
        if(args.Contains("--model-test"))
        {
            Check(await LocalModel.Intent("帶長輩不想走太多")==1,"Qwen 就近意圖");
            Check(await LocalModel.Intent("我想減少開銷")==2,"Qwen 省錢意圖");
            Check(await LocalModel.Intent("不要排隊喜歡好停的")==3,"Qwen 空位意圖");
        }
        Check(RequestPlan.Converse("哪個最便宜",dialog,atNoon).Strict==2 &&
            RequestPlan.Converse("哪個步行最短",dialog,atNoon).Strict==1 &&
            RequestPlan.Converse("空位最多",dialog,atNoon).Strict==3,"追問指定排序");
        Check(RequestPlan.Converse("改去赤崁樓",dialog,atNoon).Places.Single()=="赤崁樓","主動切換目的地");
        var (tpLat,tpLon)=Taiwan.Wgs(302864.7812,2771988.958);
        Check(Math.Abs(tpLat!.Value-25.0552)<.002&&Math.Abs(tpLon!.Value-121.5242)<.002,"雙北 TM2 投影");
        var ty=Taiwan.Taoyuan("""<parkingLots updatetime="2026-01-01 00:00:00"><parkingLot><wgsX>24.95</wgsX><wgsY>121.29</wgsY><surplusSpace>-9</surplusSpace><totalSpace>20</totalSpace></parkingLot></parkingLots>""").Single();
        Check(ty.Located&&ty.Free==null&&ty.State(now)=="未回報"&&(ty with{Free=5,Updated=null}).State(now)=="未標時","缺值與時間不當即時");
        Check(Taiwan.Points("臺中市").All(l=>l.Located&&!l.Fresh(now)),"位置資料不計入空位");
        Check(Taiwan.Cities.Distinct().Count()==22&&Taiwan.Cities.All(city=>Taiwan.PointCount(city)>0&&
            Taiwan.Points(city).All(x=>x.Located&&x.Region==city&&!x.Fresh(now)&&x.Free==null)),"22 縣市位置與缺值");
        Check(Taiwan.Cities.SelectMany(Taiwan.Points).DistinctBy(x=>x.Code).Count()==Taiwan.Cities.Sum(Taiwan.PointCount),"位置識別碼唯一");
        Check(Atlas.At(25.0339,121.5645)=="臺北市"&&Atlas.At(23.48,120.45)=="嘉義市"&&Atlas.At(0,0)==null,"內層縣市與境外");
        Check(Atlas.At(24.432,118.32)=="金門縣"&&Atlas.At(22.9915,120.1956)=="臺南市","離島及本島判區");
        var train=Atlas.Find("台中 高鐵");
        Check(train.Length>0&&train.All(x=>x.Region=="臺中市")&&Atlas.Find("高鐵").Select(x=>x.Region).Distinct().Count()>1,"多關鍵字跨區");
        var report=PressureRow.From("桃園市",[ty with{Total=10,Free=5,Updated=now},ty with{Total=90,Free=15,Updated=now},ty],now);
        Check(report.Score.Count==2&&report.Score.Pressure==80&&PressureRow.From("臺中市",[],now).Score.Pressure==null,"加權及空白區域");
        Check(PressureRow.Color(59)!=PressureRow.Color(60)&&PressureRow.Color(84)!=PressureRow.Color(85)&&PressureRow.Color(null)!=PressureRow.Color(0),"分級臨界與未知");
        var visit=RequestPlan.Converse("臺北市臺北車站＋臺中市臺中車站，停一小時，就近",null,now);
        Check(visit.Places.Length==2&&visit.Minutes==60,"跨區對話條件");
        var sampleSpot=Taiwan.Points("臺中市")[0];
        Check(Regional.Candidates([sampleSpot],sampleSpot,visit,now,[]).Count==1&&
            Regional.Candidates([sampleSpot],sampleSpot,visit with{Mode=3},now,[]).Count==0&&
            Regional.Candidates([sampleSpot],sampleSpot,visit with{Budget=100},now,[]).Count==0,"純位置不假設空位與價格");
        var stop=new Node("YouBike","臺北市",new("測試",25.0478,121.517),"測試",now,0,12);
        Check(stop.Availability(now).Contains("可借 0")&&!stop.Availability(now.AddMinutes(16)).Contains("可借")&&
            !(stop with{Active=false}).Availability(now).Contains("可借"),"借還數量、過期與暫停服務");
        var connections=Mobility.Near(stop.Point.Point("car"),3);
        Check(connections.Select(x=>x.Kind).Distinct().Count()==3&&connections.All(x=>x.Point.Point("car").Distance(stop.Point.Point("car"))<=3),"臺北三類轉乘與直線半徑");
        var outFile=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try
        {
            Export.Write(outFile,[sampleSpot,ty],[sampleSpot.Code],now);
            using var selectedDoc=JsonDocument.Parse(File.ReadAllText(outFile));
            var single=selectedDoc.RootElement.EnumerateArray().Single();
            Check(single.GetProperty("Free").ValueKind==JsonValueKind.Null&&single.GetProperty("Region").GetString()=="臺中市"&&
                single.GetProperty("Source").GetString()==Taiwan.Osm,"選取匯出保留縣市、來源與空值");
        }
        finally{File.Delete(outFile);}
        var seeded=Nation.Seed([ty]);
        Check(seeded.Select(x=>x.Region).Distinct().Count()==22&&seeded.Count(l=>l.Region=="桃園市")==1,
            "上次只有單一縣市也開啟全臺，不混入重複索引");
        var mock=await Nation.Fetch(seeded,c=>c=="臺南市"?Task.FromResult(new List<Lot>{first}):
            Task.FromException<List<Lot>>(new IOException("離線測試")));
        Check(mock.Failed.Length==4&&mock.Rows.Count(l=>l.Region=="臺南市")==1&&mock.Rows.Contains(ty)&&
            mock.Rows.Select(x=>x.Region).Distinct().Count()==22,"單一縣市中斷不阻塞其他來源");
        var interleaved=Nation.Weave(mock.Rows);
        Check(interleaved.Count==mock.Rows.Count&&interleaved.Take(22).Select(x=>x.Region).Distinct().Count()==22&&
            interleaved.DistinctBy(x=>x.Code).Count()==interleaved.Count,"跨縣市清單每輪各一筆且無重複代碼");
        var tdxSites=JsonSerializer.Deserialize<JsonElement[]>("""[{"CarParkID":"A","CarParkName":{"Zh_tw":"測試"},"CarParkPosition":{"PositionLat":24,"PositionLon":120.5}}]""")!;
        var tdxData=JsonSerializer.Deserialize<JsonElement[]>("""[{"CarParkID":"A","DataCollectTime":"2026-12-01T08:30:00+08:00","Availabilities":[{"VehicleType":1,"AvailableSpaces":3,"TotalSpaces":8}]}]""")!;
        var merged=Network.Merge("臺中市",tdxSites,tdxData).Single();
        Check(merged.Free==3&&merged.Total==8&&merged.Located&&merged.Fresh(new DateTime(2026,12,1,8,35,0)),"TDX 格式測試資料合併");
        Check(!Network.Merge("臺中市",tdxSites,[]).Single().Fresh(now)&&Taiwan.Resource<JsonElement[]>("Chiayi").Length==29,"無對應回報不計入與嘉義場站");
        var typedSites=JsonSerializer.Deserialize<JsonElement[]>("""[{"CarParkID":"A","CarParkName":{"Zh_tw":"測試"},"Spaces":[{"VehicleType":2,"Spaces":60},{"VehicleType":1,"Spaces":20}]}]""")!;
        var typedAvail=JsonSerializer.Deserialize<JsonElement[]>("""[{"CarParkID":"A","Availabilities":[{"VehicleType":1,"AvailableSpaces":4}]}]""")!;
        Check(Network.Merge("臺中市",typedSites,typedAvail).Single() is {Total:20,Free:4},"模擬分車種靜態容量與動態回報合併");
        var road=DrivePath.Parse("""{"waypoints":[{"distance":1}],"routes":[{"distance":1350,"duration":300,"geometry":{"coordinates":[[120,23],[120.01,23]]}}]}""").Single();
        Check(road.Minutes==5&&road.Km==1.35&&road.Near(new("",23,120))<.001,"開車路線單位與鄰近取樣");
        Check(Bulletin.Group("道路施工","施工封閉")=="災害與封路"&&Bulletin.Group("事故","回堵")=="事故","路況關鍵字優先與事故分類");
        if(args.Contains("--roads"))
        {
            var reports=Bulletin.Reports();var events=Bulletin.Events();
            foreach(var t in new[]{reports,events})Check((await t).Length>0,"取得公開通報或活動");
        }
        var prices=QuoteRow.Compare([first with{Fee="每小時40元"},first with{Code="other",Fee="每小時30元每日上限90元"},first with{Code="missing",Fee=""}],first,now.Date.AddHours(9),240,[]);
        Check(prices[0].Planned==90&&prices[0].Long==90&&prices[1].Planned==160&&prices[2].Planned==null,"長短停與未知費率排序");
        var timetable=Routes.Times("routeid,stopid,estimatetime,goback\n8,1,90,0\n8,2,-3,1");
        Check(timetable.Count==1&&timetable[("1","8")]==90&&Routes.Rail.Value.Length>500,"公車雙鍵與鐵路位置");
        Check(Routes.Carbon(10,125)==1.25,"碳排單位換算測試");
        var chargers=Charger.Stations();
        Check(chargers.Length==24&&chargers.All(x=>x.Point==null||x.Point.Point("car").Located),"國道設備與缺漏座標");
        Check(Charger.Status(default,now)=="可用性未確認","缺少充電狀態不等於可用");
        var chanceData=Enumerable.Range(1,3).SelectMany(i=>new[]{(now.AddDays(-i*7),0),(now.AddDays(-i*7).AddMinutes(1),1)}).ToList();
        Check(Outlook.Chance(chanceData,now)?.Chance==0.5&&Outlook.Chance(chanceData.Take(4),now)==null,"同類日有位率與樣本下限");
        Check(Outlook.Alternatives(items,first,now).Select(x=>x.Code).SequenceEqual(["b","e"]),"備案排除過期與無效回報");
        var schedule=new Commute(true,true,"10:00","測試");
        Check(schedule.Due(now,null)&&!schedule.Due(now,now.ToString("yyyyMMdd"))&&!schedule.Due(now.AddDays(3),null),"平日提醒與每日去重");
        Check(!Commute.Read("invalid").Remind&&Commute.Read(JsonSerializer.Serialize(schedule))==schedule,"通勤設定讀取");
        var places=Destination.SearchFor("台北",[],now);
        Check(places.Any(x=>x.Type=="軌道")&&places.Any(x=>x.Type=="停車場")&&places.Any(x=>x.Type=="公車"),"搜尋跨資料來源與臺台正規化");
        Check(places.SequenceEqual(Destination.SearchFor("臺北",[],now))&&!places.Any(x=>x.Fresh),"位置不推測空位");
        Check(Destination.SearchFor("國道充電",[],now).Any(x=>x.Type=="國道充電")&&Destination.SearchFor("台北",[],now,true).Length==0,"補能搜尋與展示隔離");
        Check(Destination.SearchFor("高雄 捷運",[],now).Any(x=>x.Type=="軌道"&&x.Area=="高雄市"),"多關鍵字篩選");
        var queryLot=merged with{Name="單元測試專用場站",Updated=now};
        Check(Destination.SearchFor(queryLot.Name,[queryLot],now).Single().Fresh&&!Destination.SearchFor(queryLot.Name,[queryLot],now.AddHours(1)).Single().Fresh,"搜尋排除逾時格數");
        Check(ModelDesk.Recommend(16,8192)==3&&ModelDesk.Recommend(3,0)==0,"硬體建議上下界");
        Check(ModelDesk.Allowed("https://example.com/v1/chat/completions")&&!ModelDesk.Allowed("http://example.com")&&!LocalModel.Ready(0,false),"HTTPS 與規則模式");
        Check(ToolChat.Read(JsonSerializer.Serialize(Enumerable.Range(1,15).Select(i=>new ChatTurn(i.ToString(),"答")))).First().Question=="4","對話上限 12 組");
        Check(ToolChat.Read("bad").Count==0,"未識別紀錄不顯示");
        Check(Departure.Parse("2027-01-02 00:10","20","10","10","5")?.Leave==new DateTime(2027,1,1,23,25,0),"跨日倒推抵達期限");
        Check(Departure.Parse("2027-02-29 12:00","1","1","0","2")==null&&Departure.Parse("2027-01-31 12:00","-1","1","0","2")==null,"排除錯誤日期與負數");
        var exampleRide=new Ride("測試車",0,185,195,false,7.5m,"");
        Check(Ride.Read(JsonSerializer.Serialize(new[]{exampleRide})).Single()==exampleRide&&!(exampleRide with{Usage=0}).Valid,"車庫往返與耗能驗證");
        Check(exampleRide.Fits(185,200).Contains("勿進入")&&exampleRide.Fits(210,220).Contains("低於"),"淨空臨界值");
        Check(TravelCost.Read(["100","7.5","30","50","15","30","2"]) is {Total:320,Each:160},"全程費用與兩人分攤");
        Check(TravelCost.Read(["100","4","10","","0","0","2"])==null&&TravelCost.Read(["25","4","7","0","0","0","0"])==null,"缺費率與零人不可試算");
        var testNearby=Geo.LeisureRows("""{"elements":[{"tags":{"amenity":"fuel","name":"測試"},"center":{"lat":23,"lon":120.2}},{"tags":{"amenity":"toilets","access":"private"},"lat":23,"lon":120.2}]}""",new Place("",23,120.2),1);
        Check(testNearby.Length==1&&testNearby[0].Category=="加油站","設施區域中心與私人設施排除");
        Check(Geo.LeisureRows("""{"elements":[{"tags":{"tourism":"museum"},"lat":24,"lon":121}]}""",new Place("",23,120.2),1).Length==0,"排除範圍外景點");
        Check(TrendQuality.Quality([0,2,3,5]).Contains("50")&&TrendQuality.Quality([]).Contains("不足"),"回測比例與空樣本");
        Check(Arrival.Profile(Enumerable.Range(0,7).SelectMany(d=>new[]{(now.Date.AddDays(-d),1),(now.Date.AddDays(-d).AddMinutes(10),0)}).ToList()).All(x=>x.Full==0.5),"平日週末滿位比");
        Check(PhoneSpot.Create("測試",23,120)?.Name=="測試"&&PhoneSpot.Create("測試",null,120)==null,"手機選點缺座標處理");
        Check(PhoneSpot.Create("不在範圍內",0,0)==null,"手機導航範圍");
        var carry=new Uri(PhoneSpot.Link(first with{Name="測試 & #1+停車",Fee="私密",Address="住址",Lat=23.1234567}));
        Check(carry.GetLeftPart(UriPartial.Path)==PhoneSpot.Home && carry.Scheme=="https" && carry.Query=="",
            "外出網址使用固定 HTTPS 站點，請求不含停車場參數");
        Check(Uri.UnescapeDataString(carry.Fragment)=="#v=1&lat=23.123457&lon=120.2&n=測試 & #1+停車" &&
            carry.Fragment.Count(c=>c=='&')==3,"外出連結僅含場名與經緯度，特殊符號編碼");
        Check(PhoneSpot.Link(null)==PhoneSpot.Home && Planner.QrImage(carry.AbsoluteUri).Take(4).SequenceEqual(new byte[]{137,80,78,71}),
            "手機可單獨開啟，場站連結可產生圖檔");
        bool refused=false;
        try {PhoneSpot.Link(first with {Lat=0});}catch(ArgumentException){refused=true;}
        Check(refused && PhoneSpot.Link(first with{Name=new string('中',100)}).Length<512,"拒絕無效座標並限制 QR 場名長度");
        string mobileFile=PhoneSpot.Portable(first with{Name="A & B</script>"});
        Check(!mobileFile.Contains("A & B") && !mobileFile.Contains("script src=") &&
            mobileFile.Contains("n=A%20%26%20B%3C%2Fscript%3E") && mobileFile.Contains("script-src 'sha256-"),
            "單檔手機版內嵌程式與目的地，特殊字元不能變成網頁標籤");
        var notification=new AgendaEvent(Guid.NewGuid().ToString("N"),new string('臺',38)+",\n測試",new DateTime(2027,1,2,0,15,0),true);
        var calendar=AgendaEvent.Calendar([notification],now);
        Check(calendar.Contains("DTSTART:20270101T161500Z")&&calendar.Contains("BEGIN:VALARM"),"ICS 臺灣時間轉 UTC");
        Check(calendar.Split("\r\n").All(x=>System.Text.Encoding.UTF8.GetByteCount(x)<=75)&&calendar.Replace("\r\n ","").Contains("\\,\\n測試"),"ICS 中文換行及跳脫");
        Check(notification.Due(notification.When)&&!(notification with{Done=true}).Due(notification.When),"繳費補發與去重");
        Check(Practice.Rank(Practice.Options,0,18).First().Name.StartsWith("乙")&&Practice.Rank(Practice.Options,1,18).All(x=>!x.Name.StartsWith("甲")),"雨天與滿位模擬");
        Check(Practice.Rank(Practice.Options,2,18).Single().Name.StartsWith("丙")&&Practice.Rank(Practice.Options,3,1).All(x=>x.Total>1),"封路與超時模擬");
        Check(Practice.Delay(null,now)=="無時間"&&Practice.Delay(now.AddMinutes(7),now)=="時間異常","延遲顯示及未來時間");
        Check(Nation.Reason(new TimeoutException())=="連線逾時"&&Nation.Reason(new System.Net.Http.HttpRequestException(null,null,System.Net.HttpStatusCode.Unauthorized))=="HTTP 401","連線錯誤分類");
        var demo=Directory.CreateTempSubdirectory("TainanDemo-").FullName;
        using(var isolated=new Store(demo))
        {
            Showcase.Load(isolated);
            Check(isolated.Last().Any(l=>l.Fresh(Showcase.When)) && isolated.At(Showcase.When.AddMinutes(-3)).Count>0,
                "內附歷史快照與較早觀測");
            var end=new DateTime(2026,2,1,0,10,0);
            isolated.Begin(isolated.Last().First(),end.AddMinutes(-20),10);
            isolated.Finish(isolated.Active()!,end,50);
            var mine=isolated.Patterns("car",end.AddHours(1));
            Check(mine.Count==1 && mine.Average==20 && mine.Bonus(isolated.Last().First().Name)==2 &&
                isolated.Patterns("car",end.AddDays(91)).Count==0,"常停場站與 90 天範圍");
            Check(isolated.ReadTrips(end).Single().Paid==50 && isolated.ReadTrips(end.AddMonths(-1)).Count==0,"跨月支出歸入離場月份");
            Check(isolated.Active()==null && isolated.Stars().Count==0,"示範資料不含個人紀錄");
        }
        Showcase.Clean(demo);
        Check(!Directory.Exists(demo),"展示資料庫清理");
        if(args.Contains("--install-test"))
        {
            var stage=Directory.CreateTempSubdirectory("TainanSetupTest-").FullName;
            try
            {
                string link=Path.Combine(stage,"測試捷徑.lnk");
                foreach(string tag in args.SkipWhile(x=>x!="--install-test").Skip(1))
                {
                    var version=Releases.ParseTag(tag)!;
                    var official=await Distribution.Official(version);
                    var binary=await Distribution.Stage(official,stage);
                    Check(Distribution.Valid(binary,official) && !Distribution.Valid(binary,official with{Digest=new string('0',64)}),
                        tag+" 官方檔案與錯誤驗證值");
                    Distribution.Activate(binary,link);
                    Check(File.Exists(link) && Distribution.Valid(await Distribution.Stage(official,stage),official),tag+" 測試捷徑與重用已驗證版本");
                }
            }
            finally {Directory.Delete(stage,true);}
        }
        if(args.Contains("--bikes"))
        {
            var liveBikes=await Mobility.Bikes();
            Check(liveBikes.Any(x=>x.Availability(Lot.Now).Contains("可借")),$"臺北 YouBike 即時借還 {liveBikes.Length} 筆");
        }
        if(args.Contains("--cities"))
        {
            await Task.WhenAll(Taiwan.Cities.Select(async city=>{
                var data=await Taiwan.Load(city);
                var count=data.Count(x=>x.Fresh(Lot.Now));
                Check(data.All(x=>x.Region==city)&&data.Any(x=>x.Located)&&data.DistinctBy(x=>x.Code).Count()==data.Count,
                    $"{city} {data.Count} 筆，定位 {data.Count(x=>x.Located)} 場，含時間有效 {count} 場，最新 {data.Max(x=>x.Updated)}");
            }));
        }
        if (args.Contains("--live"))
        {
            var meteo=await Weather.Load();
            Check(meteo.Recent(Lot.Now) && meteo.Rain>=0,$"市區天氣 {meteo.Time:HH:mm} {meteo.Temp}°C");
            var live = await Feed.Fetch();
            Check(live.Any(x=>x.Fresh(Lot.Now) && x.Located), $"市府連線，回傳 {live.Count} 場");
        }
        Console.WriteLine($"{passed} checks passed");
    }
}
