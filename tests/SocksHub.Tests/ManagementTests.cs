using System.Net;
using System.Security.Cryptography;

namespace SocksHub.Tests;

public class ManagementTests
{
    static string Password() => Convert.ToHexString(RandomNumberGenerator.GetBytes(20));

    [Fact]
    public async Task ClosedByDefault()
    {
        await using var hub = new Engine(":memory:");
        Assert.False((await hub.Call(new("start"))).Running);
        foreach (
            var opt in new[]
            {
                new Options("0.0.0.0"),
                new Options("192.168.1.2"),
                new Options("::"),
                new Options(Port: 65536),
                new Options(Block: "127.0.0.1,xyz"),
            }
        )
        {
            var result = await hub.Call(new("configure", Settings: opt));
            Assert.NotEmpty(result.Error);
            Assert.Equal(new Options(), result.Config);
        }
    }

    [Fact]
    public async Task QuotaAndRollback()
    {
        using var db = new Store(":memory:");
        var a = new Account("demo", QuotaMB: 1);
        db.Save(a, Password(), true);
        await Assert.ThrowsAsync<IOException>(() =>
            db.Charge(a, "TCP", true, 32768, default, () => throw new IOException()).AsTask()
        );
        Assert.Empty(db.Stats());
        await db.Charge(a, "TCP", true, 1048576, default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            db.Charge(a, "UDP", false, 1, default).AsTask()
        );
        db.Clear(a.Name, false);
        Assert.Empty(db.Stats());
        await db.Charge(a, "UDP", false, 123, default);
        Assert.Equal(123, db.Stats().Single().Down);
    }

    [Fact]
    public async Task PasswordRotation()
    {
        using var db = new Store(":memory:");
        var a = new Account("demo");
        string old = Password(),
            next = Password();
        db.Save(a, old, true);
        db.Save(a, next, false);
        Assert.Null(await db.Login(IPAddress.Loopback, a.Name, old, default));
        Assert.NotNull(await db.Login(IPAddress.Loopback, a.Name, next, default));
        Assert.DoesNotContain(db.Logs(), x => x.Message.Contains(next) || x.Message.Contains(old));
    }

    [Fact]
    public void AllowDeny()
    {
        var o = new Options(Allow: "192.168.1.0/24", Block: "192.168.1.3");
        Assert.True(Access.Source(o, IPAddress.Parse("192.168.1.2")));
        Assert.False(Access.Source(o, IPAddress.Parse("192.168.1.3")));
        Assert.False(Access.Source(o, IPAddress.Parse("192.168.2.3")));
    }
}
