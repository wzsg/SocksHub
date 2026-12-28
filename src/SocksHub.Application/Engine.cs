using System.Net;
using System.Text.RegularExpressions;

namespace SocksHub;

public record Request(
    string Action = "status",
    string Name = "",
    long Id = 0,
    Account? User = null,
    string Password = "",
    Options? Settings = null
);

public record Snapshot(
    Options Config,
    bool Running,
    Account[] Users,
    Link[] Links,
    Usage[] Stats,
    Entry[] Logs,
    string Error = "",
    DateTime? Started = null
);

public interface IHub : IAsyncDisposable
{
    Task<Snapshot> Call(Request request);
}

public sealed class Engine : IHub
{
    readonly Store db;
    readonly SemaphoreSlim mutex = new(1);
    readonly CancellationTokenSource exit = new();
    readonly Task timer;
    Server? server;
    DateTime? started;

    public Engine(string path)
    {
        db = new(path);
        if (db.Config.Start)
            try
            {
                Start();
            }
            catch (Exception ex)
            {
                db.Event("Error", "", ex.Message);
            }
        timer = Task.Run(Periodic);
    }

    async Task Periodic()
    {
        using var tick = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await tick.WaitForNextTickAsync(exit.Token))
            {
                try
                {
                    foreach (var a in db.Users())
                        if (a.Until <= DateTime.Now)
                            server?.Disconnect(a.Name);
                    db.Flush();
                }
                catch (Exception e)
                {
                    db.Event("Error", "", e.Message);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    void Start()
    {
        if (server != null)
            return;
        if (!db.Users().Any(a => a.Enabled && !(a.Until <= DateTime.Now)))
            throw new InvalidOperationException(
                "请先创建有效账号 / Create an active account first"
            );
        var next = new Server(db.Config, db);
        next.Start();
        server = next;
        started = DateTime.Now;
        db.Event("Info", "", "Started");
    }

    async Task Stop()
    {
        if (server != null)
        {
            await server.DisposeAsync();
            server = null;
            started = null;
            db.Event("Info", "", "Stopped");
            db.Flush();
        }
    }

    public async Task<Snapshot> Call(Request r)
    {
        await mutex.WaitAsync();
        try
        {
            string error = "";
            try
            {
                switch (r.Action)
                {
                    case "start":
                        Start();
                        break;
                    case "stop":
                        await Stop();
                        break;
                    case "restart":
                        await Stop();
                        Start();
                        break;
                    case "disconnect":
                        server?.Disconnect(r.Name, r.Id);
                        break;
                    case "delete":
                    case "clear":
                        server?.Disconnect(r.Name);
                        db.Clear(r.Name, r.Action == "delete");
                        break;
                    case "create":
                    case "edit":
                        var a = r.User!;
                        if (
                            !Regex.IsMatch(a.Name, @"\A[A-Za-z0-9_.-]{1,48}\z")
                            || a.Note.Length > 128
                            || a.Max is < 1 or > 10000
                            || a.QuotaMB is < 0 or > 1000000000
                            || a.UpKB < 0
                            || a.DownKB < 0
                        )
                            throw new ArgumentException("Invalid account / 账号或限额无效");
                        Access.Matches(a.Sources, IPAddress.None);
                        ValidateList(a.Sources);
                        db.Save(a, r.Password, r.Action == "create");
                        server?.Disconnect(a.Name);
                        break;
                    case "configure":
                        var o = r.Settings!;
                        var ip = IPAddress.Parse(o.Host);
                        ValidateList(o.Allow);
                        ValidateList(o.Block);
                        if (
                            o.Port is < 1 or > 65535
                            || o.Max is < 1 or > 10000
                            || o.Timeout is < 1 or > 600
                            || o.Idle is < 1 or > 86400
                            || o.Days is < 1 or > 365
                            || (
                                !IPAddress.IsLoopback(ip)
                                && (!Access.Private(ip) || string.IsNullOrWhiteSpace(o.Allow))
                            )
                        )
                            throw new ArgumentException(
                                "检查监听地址、白名单和范围 / Check address, allowlist and ranges"
                            );
                        var running = server != null;
                        await Stop();
                        db.Configure(o);
                        if (running)
                            Start();
                        break;
                    case "status":
                        break;
                    default:
                        throw new ArgumentException();
                }
                if (r.Action is not ("status" or "start" or "stop" or "restart"))
                    db.Event("Info", r.User?.Name ?? r.Name, r.Action);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                db.Event("Error", "", error);
            }
            return new(
                db.Config,
                server != null,
                db.Users(),
                server?.Links() ?? [],
                db.Stats(),
                db.Logs(),
                error,
                started
            );
        }
        finally
        {
            mutex.Release();
        }
    }

    static void ValidateList(string list)
    {
        foreach (
            var x in list.Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
        )
            Access.Matches(x, IPAddress.None);
    }

    public async ValueTask DisposeAsync()
    {
        exit.Cancel();
        await timer;
        await Stop();
        db.Dispose();
        exit.Dispose();
        mutex.Dispose();
    }
}
