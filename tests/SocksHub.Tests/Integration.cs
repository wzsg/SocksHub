using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace SocksHub.Tests;

public class Integration : IDisposable
{
    readonly Store store = new(":memory:");
    readonly string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    static readonly IPAddress Local = IPAddress.Loopback;
    readonly Account user = new("alice");

    public Integration()
    {
        store.Save(user, secret, true);
    }

    public void Dispose() => store.Dispose();

    static async Task<byte[]> Get(Stream s, int n)
    {
        using var timeout = new CancellationTokenSource(5000);
        var b = new byte[n];
        await s.ReadExactlyAsync(b, timeout.Token);
        return b;
    }

    async Task<NetworkStream> Auth(TcpClient client, Server server, bool valid = true)
    {
        await client.ConnectAsync(Local, server.Port);
        var s = client.GetStream();
        await s.WriteAsync(new byte[] { 5, 1, 2 });
        Assert.Equal(new byte[] { 5, 2 }, await Get(s, 2));
        byte[] pass = System.Text.Encoding.UTF8.GetBytes(valid ? secret : "invalid");
        byte[] auth = [1, 5, .. "alice"u8.ToArray(), (byte)pass.Length, .. pass];
        await s.WriteAsync(auth);
        Assert.Equal(valid ? 0 : 1, (await Get(s, 2))[1]);
        return s;
    }

    static byte[] Request(byte cmd, int port) =>
        [5, cmd, 0, 1, 127, 0, 0, 1, (byte)(port >> 8), (byte)port];

    [Fact]
    public async Task RejectInvalid()
    {
        await using var server = new Server(new(Port: 0), store);
        server.Start();
        using var bad = new TcpClient();
        await Auth(bad, server, false);
        using var none = new TcpClient();
        await none.ConnectAsync(Local, server.Port);
        await none.GetStream().WriteAsync(new byte[] { 5, 1, 0 });
        Assert.Equal(255, (await Get(none.GetStream(), 2))[1]);
        Assert.Empty(server.Links());
    }

    [Fact]
    public async Task RejectPrivateAndDisabledUdp()
    {
        await using var server = new Server(new(Port: 0, Udp: false), store);
        server.Start();
        foreach (byte cmd in new byte[] { 1, 3 })
        {
            using var client = new TcpClient();
            var s = await Auth(client, server);
            await s.WriteAsync(Request(cmd, 1234));
            Assert.Equal(2, (await Get(s, 10))[1]);
        }
    }

    [Fact]
    public async Task TcpRoundtrip()
    {
        using var echo = new TcpListener(Local, 0);
        echo.Start();
        await using var server = new Server(new(Port: 0), store, IPAddress.IsLoopback);
        server.Start();
        using var client = new TcpClient();
        var s = await Auth(client, server);
        await s.WriteAsync(Request(1, ((IPEndPoint)echo.LocalEndpoint).Port));
        Assert.Equal(0, (await Get(s, 10))[1]);
        using var peer = await echo.AcceptTcpClientAsync();
        await s.WriteAsync("hello"u8.ToArray());
        await peer.GetStream().WriteAsync(await Get(peer.GetStream(), 5));
        Assert.Equal("hello"u8.ToArray(), await Get(s, 5));
        Assert.Equal(5, store.Stats().Single().Down);
        server.Disconnect("alice");
    }

    [Fact]
    public async Task UdpRoundtripAndClose()
    {
        using var echo = new UdpClient(new IPEndPoint(Local, 0));
        using var udp = new UdpClient(new IPEndPoint(Local, 0));
        await using var server = new Server(new(Port: 0), store, IPAddress.IsLoopback);
        server.Start();
        using var client = new TcpClient();
        var s = await Auth(client, server);
        await s.WriteAsync(Request(3, 0));
        var r = await Get(s, 10);
        Assert.Equal(0, r[1]);
        var relay = new IPEndPoint(Local, r[8] * 256 + r[9]);
        byte[] packet = [.. Request(0, ((IPEndPoint)echo.Client.LocalEndPoint!).Port), 42, 87];
        packet[0] = 0;
        await udp.SendAsync(packet, relay);
        var p = await echo.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await echo.SendAsync(p.Buffer, p.RemoteEndPoint);
        Assert.Equal(packet, (await udp.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5))).Buffer);
        Assert.Equal(2, store.Stats().Single().Up);
        client.Close();
        for (int i = 0; i < 100 && server.Links().Length > 0; i++)
            await Task.Delay(20);
        Assert.Empty(server.Links());
    }

    [Theory]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("fc00::1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700:4700::1111", true)]
    public void Targets(string address, bool ok) =>
        Assert.Equal(ok, Access.Public(IPAddress.Parse(address)));

    [Fact]
    public async Task Persistence()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var data = new Store(path))
            {
                data.Save(user, secret, true);
                await data.Charge(user, "TCP", true, 700, default);
            }
            using var again = new Store(path);
            Assert.Equal(700, again.Stats().Single().Up);
            Assert.NotNull(await again.Login(Local, user.Name, secret, default));
            again.Clear(user.Name, true);
            Assert.Empty(again.Stats());
            Assert.Empty(again.Users());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task RejectDisabledAndExpired()
    {
        foreach (
            var a in new[]
            {
                user with
                {
                    Enabled = false,
                },
                user with
                {
                    Until = DateTime.Now.AddDays(-1),
                },
                user with
                {
                    Sources = "192.168.0.0/16",
                },
            }
        )
        {
            store.Save(a, "", false);
            Assert.Null(await store.Login(Local, user.Name, secret, default));
        }
    }
}
