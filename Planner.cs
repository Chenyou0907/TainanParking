using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using QRCoder;

namespace Parking;

public record Choice(Lot Site,double Distance,int? Price,double Points)
{
    public Walk? Path {get;init;}
    public string Walking=>Path?.ToString()??"—";
    public string Title => Site.Name + (Site.Name.Contains("地下") ? "  ·  推定地下" : "");
    public string Km => $"{Distance:0.00} km";
    public string Cost => Planner.Money(Price);
    public string Score => $"{Points:0.0}";
}

public static class Planner
{
    public static string Money(int? amount) => amount.HasValue ? $"NT$ {amount:N0}" : "待確認";

    // Only accept a complete, simple fee schedule. Never guess mixed tariffs.
    public static int? Price(string fee,string type,DateTime start,DateTime end)
    {
        if (end < start || (end-start).TotalDays>365) return null;
        string text=Regex.Replace(fee,@"\s+","");
        if (text.StartsWith("汽車") && text.Contains("機車"))
        {
            var split=text.Split("機車");
            if (split.Length!=2) return null;
            text=type switch { "car"=>split[0][2..].TrimEnd(',','，'), "moto"=>split[1], _=>"" };
        }
        else if (type!="car") return null;
        var m=Regex.Match(text,@"^(每半小時|每小時|1小時)([0-9]{1,4})元(?:[,，]?(?:當日|每日)(?:最高)?(?:上限)?([0-9]{1,5})元)?$");
        if (!m.Success) return null;
        int step=m.Groups[1].Value=="每半小時"?30:60, price=int.Parse(m.Groups[2].Value);
        int Units(DateTime a, DateTime b) => (int)Math.Ceiling((b-a).TotalMinutes/step)*price;
        if (!m.Groups[3].Success) return Units(start,end);
        int cap=int.Parse(m.Groups[3].Value), sum=0;
        while (start<end)
        {
            var until=start.Date==end.Date ? end : start.Date.AddDays(1);
            sum+=Math.Min(cap,Units(start,until));
            start=until;
        }
        return sum;
    }

    public static List<Choice> Rank(IEnumerable<Lot> lots,Lot origin,DateTime now,int minutes,
        int mode,bool wet,double radius,double distance=45,double vacancy=35,double price=20,Dictionary<string,FareTerms>? terms=null)
    {
        var options=lots.Where(l=>l.Code!=origin.Code && l.Vehicle==origin.Vehicle && l.Fresh(now)
            && l.Free>0 && l.Distance(origin)<=radius).Select(l=>{
                double km=l.Distance(origin);
                var cost=(terms?.GetValueOrDefault(l.Key)??FareTerms.Default).Bill(l.Fee,l.Vehicle,now,now.AddMinutes(minutes));
                double points=distance/(1+km)+vacancy*Math.Min(1,l.Free!.Value/30d)
                    +(cost.HasValue?price/(1+cost.Value/50d):0);
                if (wet && l.Name.Contains("地下")) points+=15;
                return new Choice(l,km,cost,points);
            });
        return (mode switch {
            1=>options.OrderBy(c=>c.Distance),
            2=>options.Where(c=>c.Price.HasValue).OrderBy(c=>c.Price),
            3=>options.OrderByDescending(c=>c.Site.Free),
            _=>options.OrderByDescending(c=>c.Points)
        }).ThenBy(c=>c.Distance).ThenByDescending(c=>c.Site.Free).ToList();
    }

    public static int[]? Predict(List<(DateTime Time,int Free)> history,Lot site,DateTime now,int[]? ahead=null)
    {
        if (!site.Fresh(now)) return null;
        var points=history.Where(p=>p.Time>=now.AddMinutes(-60) && p.Time<=now)
            .OrderBy(p=>p.Time).ToList();
        if (points.Count<4 || points[^1].Time<now.AddMinutes(-10) || points[^1].Time!=site.Updated
            || (points[^1].Time-points[0].Time).TotalMinutes<10 || points.Any(p=>p.Free>site.Total || p.Free<0))
            return null;
        double X(DateTime t)=>(t-now).TotalMinutes;
        double mx=points.Average(p=>X(p.Time)), my=points.Average(p=>p.Free);
        double slope=points.Sum(p=>(X(p.Time)-mx)*(p.Free-my))/points.Sum(p=>Math.Pow(X(p.Time)-mx,2));
        return (ahead??[15,30,60]).Select(h=>(int)Math.Clamp(Math.Round(my+slope*(h-mx)),0,site.Total!.Value)).ToArray();
    }

    public static byte[] Qr(Lot lot)
    {
        if (!lot.Located) throw new ArgumentException("缺少座標");
        return QrImage(lot.Route);
    }

    internal static byte[] QrImage(string url)
    {
        using var gen=new QRCodeGenerator();
        using var data=gen.CreateQrCode(url,QRCodeGenerator.ECCLevel.M);
        using var qr=new PngByteQRCode(data);
        return qr.GetGraphic(6);
    }
}

public record Weather(DateTime Time,double Temp,double Rain)
{
    const string Url="https://api.open-meteo.com/v1/forecast?latitude=22.99&longitude=120.20"
        +"&current=temperature_2m,precipitation&timezone=Asia%2FTaipei";
    static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(10)};
    public bool Recent(DateTime now)=>Time>=now.AddMinutes(-45) && Time<=now.AddMinutes(5);
    public static async Task<Weather> Load(double lat=22.99,double lon=120.20)
    {
        string payload;
        string url=Url.Replace("22.99&longitude=120.20",FormattableString.Invariant($"{lat:F3}&longitude={lon:F3}"));
        try {payload=await Client.GetStringAsync(url);}
        catch(HttpRequestException ex) when((int?)ex.StatusCode is 502 or 503 or 504)
        {
            await Task.Delay(1800);
            payload=await Client.GetStringAsync(url);
        }
        using var json=JsonDocument.Parse(payload);
        var c=json.RootElement.GetProperty("current");
        return new(c.GetProperty("time").GetDateTime(),c.GetProperty("temperature_2m").GetDouble(),
            c.GetProperty("precipitation").GetDouble());
    }
}
