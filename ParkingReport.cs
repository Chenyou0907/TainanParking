using SkiaSharp;
using System.IO;

namespace Parking;

public static class ParkingReport
{
    public static void Save(string file,Lot[] sites,DateTime when)
    {
        if(sites.Length==0)throw new ArgumentException("範圍內沒有場站");

        bool multi=sites.Any(l=>l.Region!=sites[0].Region);
        var valid=sites.Where(l=>l.Fresh(when)).ToArray();
        int total=valid.Sum(x=>x.Total!.Value), free=valid.Sum(x=>x.Free!.Value);
        string usage=total==0?"—":$"{1-(double)free/total:P1}";
        using var ink=new SKPaint{Color=new SKColor(18,43,67),IsAntialias=true};
        using var green=new SKPaint{Color=new SKColor(0,112,94),IsAntialias=true};
        using var soft=new SKPaint{Color=new SKColor(236,245,246)};
        var folder=Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        using var normal=SKTypeface.FromFile(Path.Combine(folder,"msjh.ttc"),0)
            ??SKFontManager.Default.MatchCharacter('臺')??throw new InvalidOperationException("需要繁體中文字型");
        using var bold=SKTypeface.FromFile(Path.Combine(folder,"msjhbd.ttc"),0);
        using var regular=new SKFont(normal,10);
        using var strong=new SKFont(bold??normal,12);
        using var title=new SKFont(bold??normal,21);
        using var output=new MemoryStream();
        using var doc=SKDocument.CreatePdf(output);
        int pages=(sites.Length+19)/20;
        for(int n=0;n<pages;n++)
        {
            var g=doc.BeginPage(595,842);
            void Text(string text,int x,int y,SKFont? font=null,SKPaint? brush=null,double width=520)
            {
                var f=font??regular;
                if(f.MeasureText(text)>width)
                {
                    while(text.Length>0 && f.MeasureText(text+"…")>width)text=text[..^1];
                    text+="…";
                }
                g.DrawText(text,x,y,SKTextAlign.Left,f,brush??ink);
            }
            Text((multi?Nation.All:sites[0].Region)+"停車分析",38,54,title);
            Text($"{when:yyyy/MM/dd HH:mm}　{sites[0].Kind}",365,52,regular,green);
            Text($"篩選 {sites.Length} 場　有效 {valid.Length} 場　剩餘 {(total>0?free.ToString("N0"):"—")} 格　有效容量 {total:N0} 格　使用率 {usage}",38,88,strong);
            g.DrawRect(38,106,518,8,soft);
            if(total>free)g.DrawRect(38,106,518f*(total-free)/total,8,green);
            Text("停車場",45,146,strong);Text(multi?"縣市":"行政區",265,146,strong);
            Text("剩餘 / 總數",332,146,strong);Text("狀態",422,146,strong);Text("回報時間",470,146,strong);
            int row=0;
            foreach(var l in sites.Skip(n*20).Take(20))
            {
                int y=174+row*29;
                if(row++%2==0)g.DrawRect(38,y-17,518,26,soft);
                Text(l.Name,45,y,width:207);
                Text(multi?l.Region:l.Zone,265,y,width:62);
                Text(l.Space,332,y,width:84);
                Text(l.State(when),422,y,regular,l.Fresh(when)?green:ink);
                Text(l.TimeText,470,y);
            }
            Text("資料來源　"+(multi?"各縣市政府及 © OpenStreetMap contributors · ODbL 1.0":sites[0].Source),38,771);
            Text("過期及異常不列入統計。格數以場站回報為準。",38,793);
            Text($"{Releases.Tag}　{n+1} / {pages}",460,793,regular,green);
            doc.EndPage();
        }
        doc.Close();
        File.WriteAllBytes(file,output.ToArray());
    }
}
