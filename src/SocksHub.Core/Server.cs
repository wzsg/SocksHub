using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SocksHub;

public sealed class Server(
    Options options,
    IAccess access,
    Func<IPAddress, bool>? destinationPolicy = null
) : IAsyncDisposable
{
    readonly TcpListener listener = new(IPAddress.Parse(options.Host), options.Port);
    readonly CancellationTokenSource closing = new();
    readonly Dictionary<long, Session> sessions = [];
    readonly HashSet<Task> workers = [];
    long serial;
    Task? loop;

    sealed class Session(
        long id,
        string user,
        string ip,
        string protocol,
        CancellationTokenSource stop
    )
    {
        public readonly CancellationTokenSource Stop = stop;
        public readonly string User = user;
        public string Target = "—";
        public long Up,
            Down;
        readonly DateTime since = DateTime.Now;

        public Link Snapshot() =>
            new(
                id,
                User,
                ip,
                protocol,
                Target,
                since,
                Interlocked.Read(ref Up),
                Interlocked.Read(ref Down)
            );
    }

    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public void Start()
    {
        listener.Start();
        loop = Accept();
    }

    public Link[] Links()
    {
        lock (sessions)
            return sessions.Values.Select(x => x.Snapshot()).ToArray();
    }

    public void Disconnect(string name = "", long id = 0)
    {
        lock (sessions)
            foreach (var (key, s) in sessions)
                if ((name == "" || s.User == name) && (id == 0 || key == id))
                    s.Stop.Cancel();
    }

    async Task Accept()
    {
        var ct = closing.Token;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(ct);
                }
                catch (SocketException ex) when (!ct.IsCancellationRequested)
                {
                    access.Event("Warn", "", ex.SocketErrorCode.ToString());
                    await Task.Delay(250, ct);
                    continue;
                }
                var ip = Access.Normalize(((IPEndPoint)client.Client.RemoteEndPoint!).Address);
                lock (workers)
                {
                    if (!Access.Source(options, ip) || workers.Count >= options.Max)
                    {
                        client.Dispose();
                        continue;
                    }
                    var task = Task.Run(() => Handle(client, ip, ct));
                    workers.Add(task);
                    _ = task.ContinueWith(
                        t =>
                        {
                            lock (workers)
                                workers.Remove(t);
                        },
                        TaskScheduler.Default
                    );
                }
            }
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        closing.Cancel();
        listener.Stop();
        if (loop != null)
            await loop;
        Task[] pending;
        lock (workers)
            pending = workers.ToArray();
        await Task.WhenAll(pending);
        closing.Dispose();
    }

    static async Task<byte[]> Read(Stream s, int len, CancellationToken ct)
    {
        var buf = new byte[len];
        await s.ReadExactlyAsync(buf, ct);
        return buf;
    }

    static async Task<string> Text(Stream s, CancellationToken ct)
    {
        int len = (await Read(s, 1, ct))[0];
        if (len == 0)
            throw new InvalidDataException();
        return new UTF8Encoding(false, true).GetString(await Read(s, len, ct));
    }

    static async Task<(string Host, int Port)> Address(Stream s, int type, CancellationToken ct)
    {
        string host = type switch
        {
            1 => new IPAddress(await Read(s, 4, ct)).ToString(),
            4 => new IPAddress(await Read(s, 16, ct)).ToString(),
            3 => await Text(s, ct),
            _ => throw new InvalidDataException(),
        };
        return (host, BinaryPrimitives.ReadUInt16BigEndian(await Read(s, 2, ct)));
    }

    async Task<IPEndPoint> Resolve(string host, int port, CancellationToken ct)
    {
        var choices = IPAddress.TryParse(host, out var ip)
            ? new[] { ip }
            : await Dns.GetHostAddressesAsync(host, ct);
        var chosen = choices
            .Select(Access.Normalize)
            .FirstOrDefault(destinationPolicy ?? Access.Public);
        if (chosen == null || port == 0)
            throw new UnauthorizedAccessException();
        return new(chosen, port);
    }

    static byte[] Frame(IPEndPoint ep, byte version = 0, byte code = 0)
    {
        var addr = Access.Normalize(ep.Address).GetAddressBytes();
        return
        [
            version,
            code,
            0,
            (byte)(addr.Length == 4 ? 1 : 4),
            .. addr,
            (byte)(ep.Port >> 8),
            (byte)ep.Port,
        ];
    }

    static ValueTask Error(Stream s, byte code, CancellationToken ct) =>
        s.WriteAsync(Frame(new(IPAddress.Any, 0), 5, code), ct);

    async Task Handle(TcpClient client, IPAddress ip, CancellationToken parent)
    {
        using var owner = client;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(parent);
        stop.CancelAfter(TimeSpan.FromSeconds(options.Timeout));
        var ct = stop.Token;
        long id = Interlocked.Increment(ref serial);
        string name = "";
        try
        {
            var stream = client.GetStream();
            var hello = await Read(stream, 2, ct);
            if (hello[0] != 5)
                return;
            if (!(await Read(stream, hello[1], ct)).Contains((byte)2))
            {
                await stream.WriteAsync(new byte[] { 5, 255 }, ct);
                return;
            }
            await stream.WriteAsync(new byte[] { 5, 2 }, ct);
            if ((await Read(stream, 1, ct))[0] != 1)
                return;
            var user = await access.Login(ip, await Text(stream, ct), await Text(stream, ct), ct);
            await stream.WriteAsync(new byte[] { 1, (byte)(user == null ? 1 : 0) }, ct);
            if (user == null)
                return;
            var req = await Read(stream, 4, ct);
            if (req[0] != 5 || req[2] != 0)
                return;
            if (req[1] != 1 && req[1] != 3)
            {
                await Error(stream, 7, ct);
                return;
            }
            if (req[3] is not (1 or 3 or 4))
            {
                await Error(stream, 8, ct);
                return;
            }
            var (host, port) = await Address(stream, req[3], ct);
            bool udp = req[1] == 3;
            if (udp && (!options.Udp || !user.Udp))
            {
                await Error(stream, 2, ct);
                return;
            }
            var session = new Session(id, user.Name, ip.ToString(), udp ? "UDP" : "TCP", stop);
            lock (sessions)
            {
                if (sessions.Values.Count(x => x.User == user.Name) < user.Max)
                {
                    name = user.Name;
                    sessions.Add(id, session);
                }
            }
            if (name == "")
            {
                await Error(stream, 2, ct);
                return;
            }
            await access.Charge(user, udp ? "UDP" : "TCP", true, 0, ct);
            access.Event("Info", name, (udp ? "UDP " : "TCP ") + ip);
            if (udp)
            {
                await RelayUdp(
                    stream,
                    (IPEndPoint)client.Client.LocalEndPoint!,
                    ip,
                    port,
                    user,
                    session
                );
                return;
            }
            using var target = new TcpClient();
            try
            {
                var ep = await Resolve(host, port, ct);
                await target.ConnectAsync(ep, ct);
                session.Target = ep.ToString();
            }
            catch (UnauthorizedAccessException)
            {
                await Error(stream, 2, ct);
                return;
            }
            catch (SocketException)
            {
                await Error(stream, 5, ct);
                return;
            }
            await stream.WriteAsync(Frame((IPEndPoint)target.Client.LocalEndPoint!, 5), ct);
            stop.CancelAfter(TimeSpan.FromSeconds(options.Idle));
            async Task Pump(TcpClient from, TcpClient to, bool up)
            {
                var buf = ArrayPool<byte>.Shared.Rent(32768);
                try
                {
                    while (true)
                    {
                        var n = await from.GetStream().ReadAsync(buf.AsMemory(0, 32768), ct);
                        if (n == 0)
                        {
                            to.Client.Shutdown(SocketShutdown.Send);
                            stop.CancelAfter(TimeSpan.FromSeconds(options.Idle));
                            break;
                        }
                        await access.Charge(user, "TCP", up, n, ct, () =>
                            to.GetStream().WriteAsync(buf.AsMemory(0, n), ct)
                        );
                        stop.CancelAfter(TimeSpan.FromSeconds(options.Idle));
                        if (up)
                            Interlocked.Add(ref session.Up, n);
                        else
                            Interlocked.Add(ref session.Down, n);
                    }
                }
                catch
                {
                    stop.Cancel();
                    throw;
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buf, true);
                }
            }
            await Task.WhenAll(Pump(client, target, true), Pump(target, client, false));
        }
        catch (Exception e)
            when (e is OperationCanceledException or EndOfStreamException or ObjectDisposedException
            )
        { }
        catch (Exception e)
        {
            access.Event("Warn", name, e.GetType().Name);
        }
        finally
        {
            lock (sessions)
                sessions.Remove(id);
            if (name != "")
                access.Event("Info", name, "Disconnected");
        }
    }

    async Task RelayUdp(
        NetworkStream control,
        IPEndPoint local,
        IPAddress ip,
        int port,
        Account user,
        Session session
    )
    {
        var stop = session.Stop;
        var ct = stop.Token;
        using var front = new UdpClient(new IPEndPoint(local.Address, 0));
        using var v4 = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        using var v6 = Socket.OSSupportsIPv6
            ? new UdpClient(new IPEndPoint(IPAddress.IPv6Any, 0))
            : null;
        IPEndPoint? peer = null;
        var allowed = new Dictionary<IPEndPoint, long>();
        void Touch() => stop.CancelAfter(TimeSpan.FromSeconds(options.Idle));
        await control.WriteAsync(Frame((IPEndPoint)front.Client.LocalEndPoint!, 5), ct);
        Touch();
        async Task Send()
        {
            while (true)
            {
                var p = await front.ReceiveAsync(ct);
                var b = p.Buffer;
                if (
                    !p.RemoteEndPoint.Address.Equals(ip)
                    || (port != 0 && port != p.RemoteEndPoint.Port)
                    || (peer != null && !peer.Equals(p.RemoteEndPoint))
                    || b.Length < 7
                    || b[0] != 0
                    || b[1] != 0
                    || b[2] != 0
                )
                    continue;
                using var ms = new MemoryStream(b) { Position = 4 };
                IPEndPoint dst;
                try
                {
                    var a = await Address(ms, b[3], ct);
                    dst = await Resolve(a.Host, a.Port, ct);
                }
                catch (Exception e)
                    when (e
                            is IOException
                                or InvalidDataException
                                or SocketException
                                or ArgumentException
                                or UnauthorizedAccessException
                    )
                {
                    continue;
                }
                var socket = dst.AddressFamily == AddressFamily.InterNetwork ? v4 : v6;
                if (socket == null)
                    continue;
                var data = b.AsMemory((int)ms.Position);
                if (data.Length == 0)
                    continue;
                peer ??= p.RemoteEndPoint;

                lock (allowed)
                {
                    if (allowed.Count >= 256 && !allowed.ContainsKey(dst))
                        allowed.Remove(allowed.MinBy(x => x.Value).Key);
                    allowed[dst] = Environment.TickCount64;
                }
                await access.Charge(user, "UDP", true, data.Length, ct, async () =>
                {
                    await socket.SendAsync(data, dst, ct);
                });
                session.Target = dst.ToString();
                Interlocked.Add(ref session.Up, data.Length);
                Touch();
            }
        }
        async Task Receive(UdpClient socket)
        {
            while (true)
            {
                var p = await socket.ReceiveAsync(ct);
                lock (allowed)
                    if (
                        !allowed.TryGetValue(p.RemoteEndPoint, out var when)
                        || Environment.TickCount64 - when > options.Idle * 1000L
                    )
                        continue;
                if (peer == null || p.Buffer.Length > 65480 || p.Buffer.Length == 0)
                    continue;

                byte[] reply = [.. Frame(p.RemoteEndPoint), .. p.Buffer];
                await access.Charge(user, "UDP", false, p.Buffer.Length, ct, async () =>
                {
                    await front.SendAsync(reply, peer, ct);
                });
                Interlocked.Add(ref session.Down, p.Buffer.Length);
                Touch();
            }
        }
        var tasks = new List<Task>
        {
            control.ReadAsync(new byte[1], ct).AsTask(),
            Send(),
            Receive(v4),
        };
        if (v6 != null)
            tasks.Add(Receive(v6));
        await Task.WhenAny(tasks);
        stop.Cancel();
        await Task.WhenAll(tasks);
    }
}
