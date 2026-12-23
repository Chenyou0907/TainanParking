using Microsoft.Data.Sqlite;
using System.IO;

namespace Parking;

public record CarNote(string Level,string Area,string Space,string Memo,byte[]? Photo);
public record Bookmark(long Id,string Name,double Latitude,double Longitude)
{
    public override string ToString()=>Name;
}
public sealed partial class Store
{
    public void Put(string id,string value)
    {
        using var cmd=Command("INSERT OR REPLACE INTO settings VALUES($k,$v)");
        cmd.Parameters.AddWithValue("$k",id);
        cmd.Parameters.AddWithValue("$v",value);
        cmd.ExecuteNonQuery();
    }
    public int Value(string id,int fallback=0)
    {
        using var cmd=Command("SELECT value FROM settings WHERE id=$k");
        cmd.Parameters.AddWithValue("$k",id);
        return int.TryParse(cmd.ExecuteScalar() as string,out var n) ? n:fallback;
    }
    public void Note(long trip,CarNote item)
    {
        using var cmd=Command("INSERT OR REPLACE INTO notes VALUES($t,$l,$a,$s,$m,$p)");
        cmd.Parameters.AddWithValue("$t",trip);
        cmd.Parameters.AddWithValue("$l",item.Level);
        cmd.Parameters.AddWithValue("$a",item.Area);
        cmd.Parameters.AddWithValue("$s",item.Space);
        cmd.Parameters.AddWithValue("$m",item.Memo);
        cmd.Parameters.AddWithValue("$p",(object?)item.Photo??DBNull.Value);
        cmd.ExecuteNonQuery();
    }
    public CarNote Note(long trip)
    {
        using var cmd=Command("SELECT level,area,space,memo,photo FROM notes WHERE trip=$t");
        cmd.Parameters.AddWithValue("$t",trip);
        using var r=cmd.ExecuteReader();
        if(!r.Read()) return new("","","","",null);
        return new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.IsDBNull(4)?null:(byte[])r[4]);
    }
    public List<Bookmark> Places()
    {
        using var cmd=Command("SELECT id,label,lat,lon FROM places ORDER BY id DESC");
        using var r=cmd.ExecuteReader();
        var rows=new List<Bookmark>();
        while(r.Read())rows.Add(new(r.GetInt64(0),r.GetString(1),r.GetDouble(2),r.GetDouble(3)));
        return rows;
    }
    public void SavePlace(Place item)
    {
        using var cmd=Command("INSERT INTO places(label,lat,lon) VALUES($n,$a,$o)");
        cmd.Parameters.AddWithValue("$n",item.Name);
        cmd.Parameters.AddWithValue("$a",item.Lat);
        cmd.Parameters.AddWithValue("$o",item.Lon);
        cmd.ExecuteNonQuery();
    }
    public void Forget(long id)
    {
        using var cmd=Command("DELETE FROM places WHERE id=$i");
        cmd.Parameters.AddWithValue("$i",id);
        cmd.ExecuteNonQuery();
    }
    public void Backup(string file)
    {
        if (File.Exists(file))throw new IOException("請使用新的備份檔名");
        using var target=new SqliteConnection(new SqliteConnectionStringBuilder{
            DataSource=file,Pooling=false}.ToString());
        target.Open();
        db.BackupDatabase(target);
    }
    public string Restore(string file)
    {
        if(Path.GetFullPath(file).Equals(Path.GetFullPath(db.DataSource),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("請使用備份檔");
        using var src=new SqliteConnection(new SqliteConnectionStringBuilder{
            DataSource=file,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
        src.Open();
        using var check=src.CreateCommand();
        check.CommandText="PRAGMA quick_check";
        if(check.ExecuteScalar() as string!="ok")throw new InvalidDataException("檔案完整性錯誤");
        const string schema="SELECT type,name,sql FROM sqlite_master WHERE type IN ('table','trigger','view') ORDER BY name";
        static string Describe(SqliteConnection connection)
        {
            using var q=connection.CreateCommand();
            q.CommandText=schema;
            using var rows=q.ExecuteReader();
            var lines=new List<string>();
            while(rows.Read())lines.Add(rows.GetString(2));
            return string.Join("\n",lines);
        }
        if(Describe(src)!=Describe(db))throw new InvalidDataException("版本或資料表結構不符");
        check.CommandText="SELECT payload FROM snapshot WHERE id=1";
        if(check.ExecuteScalar() is string payload)
            System.Text.Json.JsonSerializer.Deserialize<List<Lot>>(payload);
        var safety=Path.Combine(Path.GetDirectoryName(db.DataSource)!,$"還原前_{DateTime.Now:yyyyMMdd_HHmmss_fff}.db");
        Backup(safety);
        src.BackupDatabase(db);
        return safety;
    }
}
