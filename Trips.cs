namespace Parking;

public record Trip(long Id,string Name,string Kind,DateTime Start,string Fee,int Alarm,
    DateTime? Stop=null,int? Paid=null,int? Estimate=null)
{
    public string Vehicle => Lot.Types[Kind];
    public string Period => $"{Start:MM/dd HH:mm}  –  {Stop:MM/dd HH:mm}";
    public string Length => (Stop!.Value-Start).TotalMinutes<1 ? "未滿 1 分" :
        $"{Math.Ceiling((Stop.Value-Start).TotalMinutes):N0} 分";
    public string Cost => Paid.HasValue ? Planner.Money(Paid) : Estimate.HasValue ? "估 "+Planner.Money(Estimate) : "待確認";
    public int? Calculate(DateTime now){
        var m=Meter.Read(this);
        return m.Terms.Bill(m.Fee,Kind,Start,now);
    }
    public bool Due(DateTime now)=>now>=Start.AddMinutes(Alarm);
}

public sealed partial class Store
{
    public bool Light
    {
        get
        {
            using var cmd=Command("SELECT value FROM settings WHERE id='light'");
            return cmd.ExecuteScalar() as string=="1";
        }
        set
        {
            using var cmd=Command("INSERT OR REPLACE INTO settings VALUES('light',$value)");
            cmd.Parameters.AddWithValue("$value",value?"1":"0");
            cmd.ExecuteNonQuery();
        }
    }

    public void Begin(Lot site,DateTime now,int minutes)
    {
        if (minutes is <1 or >1440) throw new ArgumentOutOfRangeException(nameof(minutes));
        using var cmd=Command("INSERT INTO trips(name,kind,start,fee,alarm) VALUES($n,$k,$s,$f,$a)");
        cmd.Parameters.AddWithValue("$n",site.Name);
        cmd.Parameters.AddWithValue("$k",site.Vehicle);
        cmd.Parameters.AddWithValue("$s",now.Ticks);
        var terms=Fares().GetValueOrDefault(site.Key,FareTerms.Default);
        cmd.Parameters.AddWithValue("$f",new Meter(site.Fee,terms,site.Key,site.Lat,site.Lon).Pack());
        cmd.Parameters.AddWithValue("$a",minutes);
        cmd.ExecuteNonQuery();
    }
    public bool Finish(Trip trip,DateTime now,int? paid)
    {
        if (now<trip.Start || paid<0) return false;
        using var cmd=Command("UPDATE trips SET stop=$t,paid=$p,estimate=$e WHERE id=$id AND stop IS NULL");
        cmd.Parameters.AddWithValue("$id",trip.Id);
        cmd.Parameters.AddWithValue("$t",now.Ticks);
        cmd.Parameters.AddWithValue("$p",(object?)paid??DBNull.Value);
        cmd.Parameters.AddWithValue("$e",(object?)trip.Calculate(now)??DBNull.Value);
        return cmd.ExecuteNonQuery()==1;
    }
    public Trip? Active()=>ReadTrips(null).SingleOrDefault();
    // Completed sessions belong to the month of checkout.
    public List<Trip> ReadTrips(DateTime? month)
    {
        using var cmd=Command("SELECT id,name,kind,start,fee,alarm,stop,paid,estimate FROM trips WHERE "+
            (month==null?"stop IS NULL":"stop >= $from AND stop < $to ORDER BY stop DESC"));
        if (month is DateTime value)
        {
            var first=new DateTime(value.Year,value.Month,1);
            cmd.Parameters.AddWithValue("$from",first.Ticks);
            cmd.Parameters.AddWithValue("$to",first.AddMonths(1).Ticks);
        }
        using var reader=cmd.ExecuteReader();
        var list=new List<Trip>();
        while(reader.Read()) list.Add(new(reader.GetInt64(0),reader.GetString(1),reader.GetString(2),
            new DateTime(reader.GetInt64(3)),reader.GetString(4),reader.GetInt32(5),
            reader.IsDBNull(6)?null:new DateTime(reader.GetInt64(6)),
            reader.IsDBNull(7)?null:reader.GetInt32(7),reader.IsDBNull(8)?null:reader.GetInt32(8)));
        return list;
    }
}
