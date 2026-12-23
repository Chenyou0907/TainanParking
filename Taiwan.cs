using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Parking;

internal static class Taiwan
{
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string,bool> Enabled=new();
    public static bool Online(string city)=>Sources.ContainsKey(city)||Enabled.ContainsKey(city);
    public const string Osm="© OpenStreetMap contributors · ODbL 1.0";
    public static readonly string[] Cities=["臺北市","新北市","桃園市","臺中市","臺南市","高雄市",
        "基隆市","新竹市","新竹縣","苗栗縣","彰化縣","南投縣","雲林縣","嘉義市","嘉義縣",
        "屏東縣","宜蘭縣","花蓮縣","臺東縣","澎湖縣","金門縣","連江縣"];
    public static readonly Dictionary<string,int> Sources=new(){
        ["臺北市"]=128435,["新北市"]=122955,["桃園市"]=25940,["臺南市"]=102772,["高雄市"]=46944};
    public static string Link(string city)=>Sources.TryGetValue(city,out var id)?
        "https://data.gov.tw/dataset/"+id:"https://www.openstreetmap.org/copyright";
    static readonly HttpClient Http=new(){Timeout=TimeSpan.FromSeconds(30)};
    internal static T Resource<T>(string key)
    {
        using var s=typeof(Taiwan).Assembly.GetManifestResourceStream("Parking."+key)!;
        return JsonSerializer.Deserialize<T>(s)!;
    }
    static readonly Lazy<Dictionary<string,JsonElement>> index=new(()=>Resource<Dictionary<string,JsonElement>>("Places"));
    public static int PointCount(string city)=>index.Value[city].GetArrayLength();
    public static string Coverage(string city)=>city switch{
        "臺北市" or "臺南市" or "桃園市"=>"含回報時間",
        "高雄市"=>"登記資料","新北市"=>"無回報時間",_=>"位置索引"};
    public static List<Lot> Points(string city)
    {
        if(!index.Value.TryGetValue(city,out var items))return [];
        return items.EnumerateArray().Select(p=>new Lot("OSM-"+p[0],
            p[3].ToString().Length>0?p[3].ToString():"停車場 "+p[0],city,p[4].ToString(),"",
            null,null,null,p[1].GetDouble(),p[2].GetDouble()){Region=city,Source=Osm,StaticOnly=true}).ToList();
    }
    public static async Task<List<Lot>> Load(string city)
    {
        if(Enabled.ContainsKey(city))
        {
            var extended=await Network.Parking(city);
            if(extended.Any(l=>l.Fresh(Lot.Now)&&l.Located))return extended;
            throw new InvalidDataException("TDX 無有效回報");
        }
        List<Lot> rows=city switch{
            "臺南市"=>await Feed.Fetch(),
            "臺北市"=>await Taipei(),
            "新北市"=>await NewTaipei(),
            "桃園市"=>Taoyuan(await Http.GetStringAsync("https://opendata.tycg.gov.tw/api/dataset/f4cc0b12-86ac-40f9-8745-885bddc18f79/resource/0daad6e6-0632-44f5-bd25-5e1de1e9146f/download")),
            "高雄市"=>Kaohsiung(await Http.GetStringAsync("https://openapi.kcg.gov.tw/Api/Service/Get/30c58c88-4f53-45a0-8393-e655feaaa65b")),
            _=>Points(city)};
        var result=rows.Where(x=>x.Name.Length>0&&!x.Code.EndsWith('-')).DistinctBy(x=>x.Code).ToList();
        return result.Count>0?result:throw new InvalidDataException("查無可解析場站");
    }
    static int? Num(string s)=>int.TryParse(s,out var n)&&n>=0?n:null;
    static double? Coord(string s)=>double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out var d)&&double.IsFinite(d)?d:null;
    static string Field(JsonElement o,string k)=>o.TryGetProperty(k,out var v)?v.ToString().Trim():"";
    static string Field(XElement o,string k)=>o.Element(k)?.Value.Trim()??"";
    static DateTime? Stamp(string? text,string format)=>DateTime.TryParseExact(text,format,CultureInfo.InvariantCulture,
        DateTimeStyles.AllowWhiteSpaces,out var t)?t:null;
    internal static List<Lot> Taoyuan(string xml)
    {
        var root=XElement.Parse(xml);
        var t=Stamp((string?)root.Attribute("updatetime"),"yyyy-MM-dd HH:mm:ss");
        return root.Elements("parkingLot").Select(o=>{
            string F(string k)=>Field(o,k);
            return new Lot("TY-"+F("parkId"),F("parkName"),F("areaName"),F("address"),F("payGuide"),
                Num(F("surplusSpace")),Num(F("totalSpace")),t,Coord(F("wgsX")),Coord(F("wgsY")))
                {Region="桃園市",Source="桃園市 · 25940",Charging=Num(F("chargingSpaces"))};
        }).ToList();
    }
    static List<Lot> Kaohsiung(string json)
    {
        using var doc=JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("data").EnumerateArray().Where(o=>Field(o,"場名")!="-").Select(o=>{
            string F(string k)=>Field(o,k);
            var id=Encoding.UTF8.GetBytes(F("場名")+"|"+F("緯度")+"|"+F("經度"));
            return new Lot("KH-"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(id))[..16],
                F("場名"),F("行政區"),F("位置"),F("收費標準"),null,Num(F("小車")),null,Coord(F("緯度")),Coord(F("經度")))
                {Region="高雄市",Source="高雄市 · 46944",StaticOnly=true,Spaces=new(){["moto"]=new(null,Num(F("機車")))}};
        }).ToList();
    }
    // TWD97 / TM2 zone 121 (EPSG:3826), inverse transverse Mercator series.
    internal static (double?,double?) Wgs(double? east,double? north)
    {
        if(east is not (>100000 and <400000)||north is not (>2300000 and <3000000))return (null,null);
        const double a=6378137,e=0.00669438002290,k=.9999,p=e/(1-e);
        double u=north.Value/k/(a*(1-e/4-3*e*e/64-5*e*e*e/256)),b=(1-Math.Sqrt(1-e))/(1+Math.Sqrt(1-e));
        double f=u+(1.5*b-27*Math.Pow(b,3)/32)*Math.Sin(2*u)+(21*b*b/16-55*Math.Pow(b,4)/32)*Math.Sin(4*u)
            +151*Math.Pow(b,3)/96*Math.Sin(6*u)+1097*Math.Pow(b,4)/512*Math.Sin(8*u);
        double t=Math.Pow(Math.Tan(f),2),c=p*Math.Pow(Math.Cos(f),2),n=a/Math.Sqrt(1-e*Math.Pow(Math.Sin(f),2));
        double d=(east.Value-250000)/(k*n),q=d*d;
        var lat=f-Math.Tan(f)*(1+c)*(q/2-(5+3*t+10*c-4*c*c-9*p)*q*q/24+(61+90*t+298*c+45*t*t-252*p-3*c*c)*q*q*q/720);
        var lon=(d-(1+2*t+c)*d*q/6+(5-2*c+28*t-3*c*c+8*p+24*t*t)*d*q*q/120)/Math.Cos(f);
        return (lat*180/Math.PI,121+lon*180/Math.PI);
    }
    static Lot North(Func<string,string> f,(int? Car,int? Moto) spaces,DateTime? time,bool tp)
    {
        var (lat,lon)=Wgs(Coord(f("TW97X")),Coord(f("TW97Y")));
        return new((tp?"TP-":"NT-")+f("ID"),f("NAME"),f("AREA"),f("ADDRESS"),f("PAYEX"),
            spaces.Car,Num(f("TOTALCAR")),time,lat,lon){
            Charging=tp?Num(f("ChargingStation")):null,Region=tp?"臺北市":"新北市",Source=tp?"臺北市 · 128435":"新北市 · 122955 / 122902",
            Spaces=new(){["moto"]=new(spaces.Moto,Num(f("TOTALMOTOR")))}};
    }
    static async Task<List<Lot>> Taipei()
    {
        const string host="https://tcgbusfs.blob.core.windows.net/blobtcmsv/TCMSV_";
        var files=await Task.WhenAll(Http.GetStringAsync(host+"alldesc.xml"),Http.GetStringAsync(host+"allavailable.xml"));
        var updates=XElement.Parse(files[1]);
        var time=Stamp(Field(updates,"UPDATETIME"),"ddd MMM d HH:mm:ss 'CST' yyyy");
        var free=updates.Elements("PARK").DistinctBy(o=>Field(o,"ID")).ToDictionary(o=>Field(o,"ID"),
            o=>(Num(Field(o,"AVAILABLECAR")),Num(Field(o,"AVAILABLEMOTOR"))));
        return XElement.Parse(files[0]).Elements("PARK").Select(o=>
            North(k=>Field(o,k),free.GetValueOrDefault(Field(o,"ID"),(null,null)),time,true)).ToList();
    }
    static async Task<List<Lot>> NewTaipei()
    {
        async Task<List<JsonElement>> Read(string id)
        {
            List<JsonElement> rows=[];
            for(int i=0;i<8;i++)
            {
                var url=$"https://data.ntpc.gov.tw/api/datasets/{id}/json?page={i}&size=1000";
                var page=JsonSerializer.Deserialize<JsonElement[]>(await Http.GetStringAsync(url))!;
                rows.AddRange(page);
                if(page.Length<1000)return rows;
            }
            throw new InvalidDataException("分頁未完成");
        }
        var parts=await Task.WhenAll(Read("b1464ef0-9c7c-4a6f-abf7-6bdf32847e68"),Read("e09b35a5-a738-48cc-b0f5-570b67ad9c78"));
        var free=parts[1].DistinctBy(o=>Field(o,"ID")).ToDictionary(o=>Field(o,"ID"),o=>Num(Field(o,"AVAILABLECAR")));
        return parts[0].Select(o=>North(k=>Field(o,k),new(free.GetValueOrDefault(Field(o,"ID")),null),null,false)).ToList();
    }
}
