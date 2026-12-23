using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace Parking;

public record Capacity(int? Free,int? Total);

public sealed record Lot(string Code, string Name, string Zone, string Address, string Fee,
    int? Free, int? Total, DateTime? Updated, double? Lat, double? Lon)
{
    public static readonly Dictionary<string,string> Types = new() {
        ["car"]="一般小型車", ["moto"]="一般機車", ["carDis"]="身障小型車",
        ["carWoman"]="婦幼小型車", ["carGreen"]="綠能小型車",
        ["largeCar"]="大型車", ["motoDis"]="身障機車"
    };
    public Dictionary<string,Capacity> Spaces { get; init; } = [];
    public string Vehicle { get; init; } = "car";
    public string Key => Vehicle=="car" ? Code : Vehicle+":"+Code;
    public string Kind => Types[Vehicle];
    public string Route => FormattableString.Invariant(
        $"https://www.google.com/maps/dir/?api=1&destination={Lat},{Lon}&travelmode=driving");
    public Lot? As(string type)
    {
        if (Vehicle==type) return this;
        if (!Spaces.TryGetValue(type,out var pair) || !(pair.Total>0)) return null;
        return this with { Vehicle=type, Free=pair.Free, Total=pair.Total };
    }
    public static DateTime Now => Showcase.Enabled?Showcase.When:DateTime.UtcNow.AddHours(8);
    public string Region {get;init;}="臺南市";
    public string Source {get;init;}="臺南市 · 102772";
    public int? Charging {get;init;}
    public bool StaticOnly {get;init;}
    public bool Located => Lat is >=21.5 and <=26.5 && Lon is >=117.9 and <=122.2;
    public string TimeText => Updated?.ToString("MM/dd HH:mm") ?? "未知";
    public string Label => $"{Zone} / {Name}";
    public string Space => ValidNumbers ? $"{Free:N0} / {Total:N0}" : "—";
    public bool Conflicting=>Vehicle.StartsWith("car") && Name.Contains("機車停車場") && !Name.Contains("汽機車");
    public bool ValidNumbers => Total > 0 && Free >= 0 && Free <= Total;
    public string State(DateTime now)
    {
        if(StaticOnly)return "僅位置";
        if(Free==null && Region!="臺南市")return "未回報";
        if(ValidNumbers && Updated==null && Region!="臺南市")return "未標時";
        if (!ValidNumbers || Updated == null || Updated > now.AddMinutes(5)) return "異常";
        if (Updated < now.AddMinutes(-30)) return "過期";
        if (Free == 0) return "已滿";
        return Free <= 5 || Free <= 0.1 * Total ? "偏少" : "充足";
    }
    public bool Fresh(DateTime now) => State(now) is "充足" or "偏少" or "已滿";
    public double Distance(Lot destination)
    {
        if (!Located || !destination.Located) return double.PositiveInfinity;
        const double rad = Math.PI / 180;
        var a = Math.Pow(Math.Sin((Lat!.Value - destination.Lat!.Value) * rad / 2), 2)
              + Math.Cos(Lat.Value * rad) * Math.Cos(destination.Lat.Value * rad)
              * Math.Pow(Math.Sin((Lon!.Value - destination.Lon!.Value) * rad / 2), 2);
        return 12742 * Math.Asin(Math.Sqrt(a));
    }

    public static IEnumerable<Lot> Nearby(IEnumerable<Lot> lots, Lot origin, DateTime now) =>
        lots.Where(x => x.Code != origin.Code && x.Located && origin.Located && x.Fresh(now) && x.Free > 0)
            .OrderBy(x => x.Distance(origin)).ThenByDescending(x => x.Free).Take(3);

    public static string[] Alerts(IEnumerable<Lot> before, IEnumerable<Lot> after,
        HashSet<string> stars, DateTime now)
    {
        var full = before.Where(x => stars.Contains(x.Key) && x.State(now) == "已滿")
                         .Select(x => x.Key).ToHashSet();
        return after.Where(x => full.Contains(x.Key) && x.Fresh(now) && x.Free > 0)
            .Select(x => $"{x.Name}（{x.Kind}）").ToArray();
    }
}

public static class Feed
{
    public const string Url = "https://soa.tainan.gov.tw/Api/Service/Get/91073f40-d251-42cc-9f4c-88e8937c9911";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };
    public static async Task<List<Lot>> Fetch() => Parse(await Client.GetStringAsync(Url).ConfigureAwait(false));
    public static List<Lot> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("未收到停車場清單");
        var lots = new List<Lot>();
        var codes = new HashSet<string>();
        foreach (var item in data.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            string Read(string key) => item.TryGetProperty(key, out var value) ? value.ToString().Trim() : "";
            int? Num(string key) => int.TryParse(Read(key), out var n) ? n : null;
            var code = Read("code");
            if (code.Length == 0 || Read("name").Length == 0 || !codes.Add(code)) continue;
            var coords = Read("lnglat").Split(',', '，');
            double? Coord(int i) => double.TryParse(coords.ElementAtOrDefault(i),
                NumberStyles.Float,CultureInfo.InvariantCulture,out var v) && double.IsFinite(v) ? v : null;
            DateTime? updated = DateTime.TryParseExact(Read("update_time"), "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture,DateTimeStyles.None,out var dt) ? dt : null;
            lots.Add(new(code, Read("name"), Read("zone"), Read("address"), Read("chargeFee"),
                         Num("car"), Num("car_total"), updated, Coord(0), Coord(1)) {
                Spaces=Lot.Types.Keys.ToDictionary(k=>k,k=>new Capacity(Num(k),Num(k+"_total")))
            });
        }
        if (!lots.Any(x => x.ValidNumbers && x.Updated != null))
            throw new InvalidDataException("沒有可辨識的車位資料");
        return lots;
    }
}

public static class Export
{
    private static string Quote(string text)
    {
        if ("=+-@".Contains(text.TrimStart().FirstOrDefault())) text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    public static void Write(string file, IEnumerable<Lot> source, HashSet<string> selected, DateTime time)
    {
        var rows = source.Where(x => selected.Contains(x.Code)).ToArray();
        if (rows.Length == 0) throw new InvalidOperationException("請先勾選停車場");
        if (Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            File.WriteAllText(file, JsonSerializer.Serialize(rows.Select(x => new {
                x.Code, x.Kind, x.Name, x.Zone, x.Address, x.Free, x.Total, x.Updated,
                Status = x.State(time), x.Lat, x.Lon, x.Fee, x.Region, x.Source, x.Charging
            }), new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) }));
            return;
        }
        using var stream = new StreamWriter(file, false, new UTF8Encoding(true));
        stream.WriteLine("代碼,車位類別,場名,行政區,地址,剩餘格位,總格位,更新時間,狀態,緯度,經度,費率,縣市,資料來源,充電設施登記數");
        foreach (var x in rows)
        {
            string[] fields = [x.Code,x.Kind,x.Name,x.Zone,x.Address,x.Free.ToString() ?? "",x.Total.ToString() ?? "",
                x.Updated?.ToString("yyyy-MM-dd HH:mm:ss") ?? "", x.State(time),
                x.Lat?.ToString(CultureInfo.InvariantCulture) ?? "",x.Lon?.ToString(CultureInfo.InvariantCulture) ?? "",x.Fee,x.Region,x.Source,x.Charging?.ToString()??""];
            stream.WriteLine(string.Join(",",fields.Select(Quote)));
        }
    }
}
