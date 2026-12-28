using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Parking;

internal record Nation(List<Lot> Rows,string[] Failed)
{
    public Dictionary<string,string> Problems {get;init;}=[];
    public static string Reason(Exception ex)=>ex switch{
        TimeoutException or OperationCanceledException=>"連線逾時",
        System.Net.Http.HttpRequestException h when h.StatusCode!=null=>"HTTP "+(int)h.StatusCode,
        System.Net.Http.HttpRequestException=>"網路或連線錯誤",
        System.Text.Json.JsonException or System.Xml.XmlException=>"回應格式錯誤",
        _=>"無法讀取資料"};
    internal const string All="全臺";
    static readonly Lazy<Dictionary<string,List<Lot>>> Local=new(()=>Taiwan.Cities.ToDictionary(c=>c,Taiwan.Points));

    // The embedded index fills whole missing regions. Never append it to an official list.
    internal static List<Lot> Seed(IEnumerable<Lot> previous)
    {
        var existing=previous.Where(l=>l.Source!=Taiwan.Osm&&Taiwan.Sources.ContainsKey(l.Region)).ToLookup(l=>l.Region);
        return Taiwan.Cities.SelectMany(c=>existing.Contains(c)?existing[c]:Local.Value[c]).ToList();
    }
    internal static async Task<Nation> Fetch(List<Lot> previous,Func<string,Task<List<Lot>>>? read=null,Action<List<Lot>>? preview=null)
    {
        read??=Taiwan.Load;
        var groups=previous.ToLookup(x=>x.Region);
        var notes=new System.Collections.Concurrent.ConcurrentDictionary<string,string>();
        var tasks=Taiwan.Cities.Select(async city=>{
            if(!Taiwan.Online(city))return (city,rows:Local.Value[city],failed:false);
            try
            {
                var rows=await Task.Run(()=>read(city)).WaitAsync(TimeSpan.FromSeconds(35));
                if(rows.Count>0&&rows.All(l=>l.Region==city))return (city,rows,failed:false);
            }
            catch(Exception ex) {notes[city]=Reason(ex);}
            notes.TryAdd(city,"場站清單為空或區域不符");
            return (city,rows:groups.Contains(city)?groups[city].ToList():Local.Value[city],failed:true);
        }).ToArray();
        var complete=Task.WhenAll(tasks);
        if(preview!=null&&await Task.WhenAny(complete,Task.Delay(1700))!=complete)
        {
            var partial=tasks.Where(t=>t.IsCompletedSuccessfully&&!t.Result.failed)
                .ToDictionary(t=>t.Result.city,t=>t.Result.rows);
            preview(Taiwan.Cities.SelectMany(c=>partial.TryGetValue(c,out var r)?r:groups[c]).ToList());
        }
        var parts=await complete;
        return new(parts.SelectMany(x=>x.rows).ToList(),parts.Where(x=>x.failed).Select(x=>x.city).ToArray()){Problems=new(notes)};
    }
    internal static List<Lot> Weave(List<Lot> input)
    {
        var queues=input.GroupBy(x=>x.Region).Select(g=>new Queue<Lot>(g)).ToArray();
        List<Lot> output=new(input.Count);
        while(output.Count<input.Count)
            foreach(var q in queues)if(q.TryDequeue(out var l))output.Add(l);
        return output;
    }
}

public partial class MainWindow
{
    string[] failures=[];
    readonly Dictionary<string,System.Windows.Shapes.Path> countyShapes=[];
    readonly Dictionary<string,Button> countyButtons=[];
    List<Lot>? drawnFeed;
    string drawnVehicle="";
    DateTime drawnMinute;
    void GoNation(object sender,RoutedEventArgs e)
    {
        if(Showcase.Enabled)return;
        if(wide)ToggleFull(this,e);
        if(!National)RegionBox.SelectedItem=Nation.All;
        else if(VehicleBox.SelectedIndex!=0)VehicleBox.SelectedIndex=0;
        Home.IsChecked=true;
        OpenAreaFilter(this,e);
    }
    void OpenAreaFilter(object sender,RoutedEventArgs e)
    {
        ClearFilters();Display();
    }
    void OpenNationalMap(object sender,RoutedEventArgs e)
    {
        if(current==null)return;
        var code=current.Code;
        if(destination!=null)SetPlace(null);
        MapTab.IsChecked=true;
        Display(code);
        CenterMap(this,e);
    }
    void FilterCounty(string city)
    {
        if(!National)return;
        District.SelectedItem=(string?)District.SelectedItem==city?"全部縣市":city;
    }
    void CreateCountryMap()
    {
        Point ProjectCounty(double[] p)=>new((p[0]-118.05)*68,(26.52-p[1])*75);
        foreach(var name in Taiwan.Cities.OrderBy(c=>c is "臺北市" or "嘉義市"))
        {
            var path=new StreamGeometry();
            using(var ctx=path.Open())
            foreach(var ring in Atlas.Shapes[name])
            {
                ctx.BeginFigure(ProjectCounty(ring[0]),true,true);
                ctx.PolyLineTo(ring.Skip(1).Select(ProjectCounty).ToArray(),true,false);
            }
            path.Freeze();
            var shape=new System.Windows.Shapes.Path{Data=path,StrokeThickness=.9,Cursor=Cursors.Hand};
            shape.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Base");
            shape.MouseLeftButtonUp+=(_,_)=>FilterCounty(name);
            Island.Children.Add(shape);countyShapes.Add(name,shape);
        }
        foreach(var (name,x,y) in new[]{("連江縣",119.94,26.16),("金門縣",118.35,24.45),("澎湖縣",119.56,23.57)})
        {
            var pt=ProjectCounty([x,y]);
            var label=new TextBlock{Text=name,FontSize=14,FontWeight=FontWeights.SemiBold,Cursor=Cursors.Hand};
            label.MouseLeftButtonUp+=(_,_)=>FilterCounty(name);
            Canvas.SetLeft(label,Math.Max(2,pt.X-22));Canvas.SetTop(label,pt.Y+17);
            Island.Children.Add(label);
        }
        foreach(var name in Taiwan.Cities)
        {
            var b=new Button{Tag=name,Padding=new(3,5,3,5),Margin=new(2),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            b.Click+=(_,_)=>FilterCounty(name);
            CountyButtons.Children.Add(b);countyButtons.Add(name,b);
        }
    }
    void RenderNation()
    {
        if(countyButtons.Count==0)CreateCountryMap();
        var now=Lot.Now;
        if(drawnFeed!=feed||drawnVehicle!=Vehicle||now-drawnMinute>=TimeSpan.FromMinutes(1))
        {
            drawnFeed=feed;drawnVehicle=Vehicle;drawnMinute=now;
            var groups=lots.ToLookup(l=>l.Region);
            int live=0;
            foreach(var name in Taiwan.Cities)
            {
                var group=groups[name];
                int count=group.Count(),valid=group.Count(l=>l.Fresh(now));
                var b=countyButtons[name];
                var part=new DockPanel();
                var number=new TextBlock{Text=$"{count:N0}",Margin=new(3,0,0,0),FontSize=12,HorizontalAlignment=HorizontalAlignment.Right};
                var caption=new TextBlock{Text=name,FontSize=13,Width=41};
                if(valid>0){live++;caption.SetResourceReference(TextBlock.ForegroundProperty,"Mint");}
                DockPanel.SetDock(number,Dock.Right);
                part.Children.Add(number);part.Children.Add(caption);
                b.Content=part;
                b.ToolTip=countyShapes[name].ToolTip=$"{name}　{count:N0} 筆　有效 {valid:N0} 場\n"+(group.FirstOrDefault()?.Source??"無此類車位");
                countyShapes[name].Tag=valid>0;
            }
            CountryTitle.Text=$"全臺 {Taiwan.Cities.Length} 縣市";
            CountrySummary.Text=$"{Lot.Types[Vehicle]}　共 {lots.Count:N0} 筆　·　{live} 縣市提供有效回報";
        }
        foreach(var (name,b) in countyButtons)
        {
            bool selected=District.SelectedItem as string==name;
            b.SetResourceReference(Control.BackgroundProperty,selected?"Select":"Input");
            b.BorderThickness=new(selected?1:0);b.SetResourceReference(Control.BorderBrushProperty,"Mint");
            var shape=countyShapes[name];
            shape.Fill=(Brush)new BrushConverter().ConvertFromString(selected?"#FFB652":shape.Tag is true?"#23CFA8":light?"#94BCD4":"#427392")!;
        }
        ChosenLot.Text=current==null?"請調整篩選條件":current.Region+"　"+current.Name;
        ChosenSource.Text=current==null?"":current.State(now)+"　"+current.Source;
        OpenNationalLot.IsEnabled=current?.Located==true;
    }
}
