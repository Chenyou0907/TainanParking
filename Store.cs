using Microsoft.Data.Sqlite;
using System.IO;
using System.Text.Json;

namespace Parking;

public sealed partial class Store : IDisposable
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TainanParking");
    readonly SqliteConnection db;
    public Store(string folder)
    {
        Directory.CreateDirectory(folder);
        db = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = Path.Combine(folder,"parking.db"), Pooling = false, DefaultTimeout = 2
        }.ToString());
        db.Open();
        using var init = Command("""
            CREATE TABLE IF NOT EXISTS notes(trip INTEGER PRIMARY KEY,level TEXT,area TEXT,space TEXT,memo TEXT,photo BLOB);
            CREATE TABLE IF NOT EXISTS places(id INTEGER PRIMARY KEY,label TEXT NOT NULL,lat REAL,lon REAL);
            CREATE TABLE IF NOT EXISTS settings(id TEXT PRIMARY KEY,value TEXT);
            CREATE TABLE IF NOT EXISTS trips(id INTEGER PRIMARY KEY,name TEXT,kind TEXT,
                start INTEGER,stop INTEGER,fee TEXT,alarm INTEGER,paid INTEGER,estimate INTEGER);
            CREATE UNIQUE INDEX IF NOT EXISTS one_active ON trips((1)) WHERE stop IS NULL;
            CREATE TABLE IF NOT EXISTS favorites(code TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS observations(code TEXT,stamp INTEGER,free INTEGER,PRIMARY KEY(code,stamp));
            CREATE INDEX IF NOT EXISTS time_index ON observations(stamp);
            CREATE TABLE IF NOT EXISTS snapshot(id INTEGER PRIMARY KEY,payload TEXT);
            """);
        init.ExecuteNonQuery();
    }

    SqliteCommand Command(string sql)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        return cmd;
    }
    public List<Lot> Last()
    {
        using var q = Command("SELECT payload FROM snapshot WHERE id=1");
        return JsonSerializer.Deserialize<List<Lot>>(q.ExecuteScalar() as string ?? "[]") ?? [];
    }

    public void Save(List<Lot> lots, DateTime now)
    {
        using var tx = db.BeginTransaction();
        using var cmd = Command("INSERT OR REPLACE INTO observations VALUES ($key,$time,$free)");
        cmd.Transaction = tx;
        cmd.Parameters.Add("$key",SqliteType.Text);
        cmd.Parameters.Add("$time",SqliteType.Integer);
        cmd.Parameters.Add("$free",SqliteType.Integer);
        foreach (var raw in lots)
        foreach (var kind in Lot.Types.Keys)
        {
            if (raw.As(kind) is not Lot lot || !lot.Fresh(now)) continue;
            cmd.Parameters[0].Value = lot.Key;
            cmd.Parameters[1].Value = lot.Updated!.Value.Ticks;
            cmd.Parameters[2].Value = lot.Free!.Value;
            cmd.ExecuteNonQuery();
        }
        using var save = Command("""
            INSERT OR REPLACE INTO snapshot VALUES (1,$json);
            DELETE FROM observations WHERE stamp < $cut;
            """);
        save.Transaction = tx;
        save.Parameters.AddWithValue("$json",JsonSerializer.Serialize(lots));
        save.Parameters.AddWithValue("$cut",now.AddDays(-30).Ticks);
        save.ExecuteNonQuery();
        tx.Commit();
    }

    public HashSet<string> Stars()
    {
        using var q = Command("SELECT code FROM favorites");
        using var r = q.ExecuteReader();
        var stars = new HashSet<string>();
        while (r.Read()) stars.Add(r.GetString(0));
        return stars;
    }
    public void Star(string code, bool add)
    {
        using var q = Command(add ? "INSERT OR IGNORE INTO favorites VALUES ($key)" :
                                    "DELETE FROM favorites WHERE code=$key");
        q.Parameters.AddWithValue("$key",code);
        q.ExecuteNonQuery();
    }
    public List<(DateTime Time,int Free)> History(string code, DateTime now)
    {
        using var q = Command("SELECT stamp,free FROM observations WHERE code=$key AND stamp >= $cut ORDER BY stamp");
        q.Parameters.AddWithValue("$key",code);
        q.Parameters.AddWithValue("$cut",now.AddHours(-24).Ticks);
        using var r = q.ExecuteReader();
        var rows = new List<(DateTime,int)>();
        while (r.Read()) rows.Add((new DateTime(r.GetInt64(0)),r.GetInt32(1)));
        return rows;
    }
    public void Dispose() => db.Dispose();
}
