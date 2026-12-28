using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SocksHub;

// The network path updates memory only. Flush changed counters in one transaction.
public sealed class Store : IAccess, IDisposable
{
    readonly object gate = new();
    readonly SqliteConnection db;
    readonly Dictionary<string, Credential> users = [];
    readonly Dictionary<string, Usage> stats = [];
    readonly Dictionary<string, long> totals = [];
    readonly Dictionary<string, long> resets = [];
    readonly HashSet<string> dirty = [];
    readonly Dictionary<(string, bool), long> due = [];
    readonly Dictionary<IPAddress, (long Time, int Count)> attempts = [];
    readonly SemaphoreSlim hashing = new(4);
    readonly List<Entry> logs = [];
    readonly List<Entry> pending = [];
    public Options Config { get; private set; } = new();

    public Store(string path)
    {
        db = new(
            new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()
        );
        db.Open();
        Sql(
            "CREATE TABLE IF NOT EXISTS kv(k TEXT PRIMARY KEY,v TEXT); CREATE TABLE IF NOT EXISTS logs(t INTEGER, v TEXT)"
        );
        using var c = db.CreateCommand();
        c.CommandText = "SELECT k,v FROM kv";
        using (var r = c.ExecuteReader())
            while (r.Read())
            {
                var k = r.GetString(0);
                var v = r.GetString(1);
                if (k == "options")
                    Config = JsonSerializer.Deserialize<Options>(v)!;
                if (k.StartsWith("u:"))
                    users[k[2..]] = JsonSerializer.Deserialize<Credential>(v)!;
                if (k.StartsWith("s:"))
                {
                    var row = JsonSerializer.Deserialize<Usage>(v)!;
                    stats[k] = row;
                    totals[row.Name] = totals.GetValueOrDefault(row.Name) + row.Up + row.Down;
                }
            }
        c.CommandText = "SELECT v FROM logs ORDER BY rowid DESC LIMIT 1000";
        using var reader = c.ExecuteReader();
        while (reader.Read())
            logs.Add(JsonSerializer.Deserialize<Entry>(reader.GetString(0))!);
    }

    void Sql(string sql, object? k = null, object? v = null, SqliteTransaction? tx = null)
    {
        using var c = db.CreateCommand();
        c.Transaction = tx;
        c.CommandText = sql;
        if (k != null)
            c.Parameters.AddWithValue("@k", k);
        if (v != null)
            c.Parameters.AddWithValue("@v", JsonSerializer.Serialize(v));
        c.ExecuteNonQuery();
    }

    const string Put = "INSERT OR REPLACE INTO kv VALUES(@k,@v)";

    public void Configure(Options o)
    {
        lock (gate)
        {
            Sql(Put, "options", o);
            Config = o;
        }
    }

    public Account[] Users()
    {
        lock (gate)
            return users.Values.Select(c => c.User).ToArray();
    }

    public Usage[] Stats()
    {
        lock (gate)
            return stats.Values.ToArray();
    }

    public Entry[] Logs()
    {
        lock (gate)
            return logs.ToArray();
    }

    public void Save(Account a, string password, bool create)
    {
        lock (gate)
        {
            bool exists = users.TryGetValue(a.Name, out var old);
            if (exists == create)
                throw new InvalidOperationException("Check username");
            var c =
                exists && password == "" ? old! with { User = a } : Credential.Create(a, password);
            Sql(Put, "u:" + a.Name, c);
            users[a.Name] = c;
            due.Remove((a.Name, true));
            due.Remove((a.Name, false));
        }
    }

    public void Clear(string name, bool delete)
    {
        lock (gate)
        {
            using var tx = db.BeginTransaction();
            if (delete)
                Sql("DELETE FROM kv WHERE k=@k", "u:" + name, null, tx);
            var keys = stats.Where(x => x.Value.Name == name).Select(x => x.Key).ToArray();
            foreach (var k in keys)
                Sql("DELETE FROM kv WHERE k=@k", k, null, tx);
            tx.Commit();
            if (delete)
                users.Remove(name);
            foreach (var k in keys)
            {
                dirty.Remove(k);
                stats.Remove(k);
            }
            totals.Remove(name);
            resets[name] = resets.GetValueOrDefault(name) + 1;
            due.Remove((name, true));
            due.Remove((name, false));
        }
    }

    public void Event(string kind, string user, string message)
    {
        lock (gate)
        {
            var entry = new Entry(DateTime.Now, kind, user, message);
            if (logs.Count >= 1000)
                logs.RemoveAt(logs.Count - 1);
            logs.Insert(0, entry);
            if (pending.Count < 5000)
                pending.Add(entry);
        }
    }

    public void Flush()
    {
        lock (gate)
        {
            var cutoff = DateTime.Now.AddDays(-Config.Days);
            logs.RemoveAll(x => x.Time < cutoff);
            using var tx = db.BeginTransaction();
            foreach (var key in dirty)
                Sql(Put, key, stats[key], tx);
            foreach (var entry in pending)
                Sql("INSERT INTO logs VALUES(@k,@v)", entry.Time.Ticks, entry, tx);
            Sql(
                "DELETE FROM logs WHERE t<@k OR rowid<=(SELECT MAX(rowid)-50000 FROM logs)",
                cutoff.Ticks,
                null,
                tx
            );
            tx.Commit();
            dirty.Clear();
            pending.Clear();
        }
    }

    bool Valid(Account a) =>
        a.Enabled
        && !(a.Until <= DateTime.Now)
        && (a.QuotaMB == 0 || totals.GetValueOrDefault(a.Name) < a.QuotaMB * 1048576);

    public async Task<Account?> Login(
        IPAddress ip,
        string name,
        string password,
        CancellationToken token
    )
    {
        Credential? c;
        lock (gate)
        {
            long now = Environment.TickCount64;
            var f = attempts.GetValueOrDefault(ip);
            if (now - f.Time > 60000 || f.Count == 0)
                f = (now, 0);
            if (f.Count >= 8)
                return null;
            if (attempts.Count >= 4096 && !attempts.ContainsKey(ip))
            {
                foreach (
                    var key in attempts
                        .Where(x => now - x.Value.Time > 60000)
                        .Select(x => x.Key)
                        .ToArray()
                )
                    attempts.Remove(key);
                if (attempts.Count >= 4096)
                    return null;
            }
            attempts[ip] = (f.Time, f.Count + 1);
            users.TryGetValue(name, out c);
        }
        if (c != null)
        {
            await hashing.WaitAsync(token);
            try
            {
                if (c.Verify(password))
                    lock (gate)
                    {
                        if (
                            users.GetValueOrDefault(name) == c
                            && Valid(c.User)
                            && Access.Source(Config, ip)
                            && (c.User.Sources == "" || Access.Matches(c.User.Sources, ip))
                        )
                        {
                            attempts.Remove(ip);
                            Event("Info", name, "Authenticated " + ip);
                            return c.User;
                        }
                    }
            }
            finally
            {
                hashing.Release();
            }
        }
        Event("Warn", "", "Authentication failed " + ip);
        return null;
    }

    public async ValueTask Charge(
        Account user,
        string protocol,
        bool up,
        int bytes,
        CancellationToken token,
        Func<ValueTask>? send = null
    )
    {
        long wait = 0;
        long generation;
        lock (gate)
        {
            var name = user.Name;
            if (
                !users.TryGetValue(name, out var c)
                || !ReferenceEquals(c.User, user)
                || !Valid(user)
            )
                throw new UnauthorizedAccessException();
            generation = resets.GetValueOrDefault(name);
            long total = totals.GetValueOrDefault(name) + bytes;
            if (user.QuotaMB > 0 && total > user.QuotaMB * 1048576)
            {
                Event("Warn", name, "Quota exceeded");
                throw new UnauthorizedAccessException();
            }
            totals[name] = total;
            var rate = up ? user.UpKB : user.DownKB;
            if (rate > 0 && bytes > 0)
            {
                long now = Environment.TickCount64;
                long next =
                    Math.Max(now, due.GetValueOrDefault((name, up)))
                    + (long)Math.Ceiling(bytes * 1000d / (1024d * rate));
                due[(name, up)] = next;
                wait = next - now;
            }
        }
        try
        {
            if (wait > 0)
                await Task.Delay((int)Math.Min(wait, int.MaxValue), token);
            token.ThrowIfCancellationRequested();
            if (send != null)
                await send();
        }
        catch
        {
            lock (gate)
            {
                if (
                    generation == resets.GetValueOrDefault(user.Name)
                    && totals.ContainsKey(user.Name)
                )
                    totals[user.Name] = Math.Max(0, totals[user.Name] - bytes);
            }
            throw;
        }
        lock (gate)
        {
            string name = user.Name;
            if (generation != resets.GetValueOrDefault(name) || !users.ContainsKey(name))
                return;
            string day = DateTime.Now.ToString(
                "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture
            );
            string key = $"s:{name}:{day}:{protocol}";
            var s = stats.GetValueOrDefault(key)
                ?? new Usage(day, name, protocol, 0, 0, 0, DateTime.Now);
            stats[key] = s with
            {
                Up = s.Up + (up ? bytes : 0),
                Down = s.Down + (up ? 0 : bytes),
                Count = s.Count + (bytes == 0 ? 1 : 0),
                Last = DateTime.Now,
            };
            dirty.Add(key);
        }
    }

    public void Dispose()
    {
        Flush();
        db.Dispose();
        hashing.Dispose();
    }
}
