using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace SocksHub;

public record Options(
    string Host = "127.0.0.1",
    int Port = 1080,
    bool Udp = true,
    int Max = 1000,
    int Timeout = 15,
    int Idle = 120,
    string Allow = "",
    string Block = "",
    int Days = 7,
    bool Start = false
);

public record Account(
    string Name,
    string Note = "",
    bool Enabled = true,
    bool Udp = true,
    int Max = 100,
    int UpKB = 0,
    int DownKB = 0,
    long QuotaMB = 0,
    string Sources = "",
    DateTime? Until = null
);

public record Credential(Account User, string Salt, string Hash)
{
    public static Credential Create(Account user, string password)
    {
        if (password.Length < 12 || Encoding.UTF8.GetByteCount(password) > 255)
            throw new ArgumentException("Password: 12–255 bytes");
        var salt = RandomNumberGenerator.GetBytes(16);
        return new(user, Convert.ToBase64String(salt), Convert.ToBase64String(Key(password, salt)));
    }

    static byte[] Key(string p, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(p, salt, 600000, HashAlgorithmName.SHA256, 32);

    public bool Verify(string p) =>
        CryptographicOperations.FixedTimeEquals(
            Key(p, Convert.FromBase64String(Salt)),
            Convert.FromBase64String(Hash)
        );
}

public record Usage(
    string Day,
    string Name,
    string Protocol,
    long Up,
    long Down,
    long Count,
    DateTime Last
);

public record Link(
    long Id,
    string Name,
    string Source,
    string Protocol,
    string Target,
    DateTime Since,
    long Up,
    long Down
);

public record Entry(DateTime Time, string Kind, string User, string Message);

public static class Access
{
    public static IPAddress Normalize(IPAddress a) => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;

    public static bool Matches(string list, IPAddress a) =>
        list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(x =>
                IPNetwork.TryParse(x, out var net) ? net.Contains(a) : IPAddress.Parse(x).Equals(a)
            );

    public static bool Private(IPAddress a) =>
        Matches("10.0.0.0/8,172.16.0.0/12,192.168.0.0/16,fc00::/7", Normalize(a));

    public static bool Public(IPAddress address)
    {
        var a = Normalize(address);
        if (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            return Matches("2000::/3", a) && !Matches("2001::/23,2001:db8::/32,2002::/16", a);
        return !Private(a)
            && !Matches(
                "0.0.0.0/8,100.64.0.0/10,127.0.0.0/8,169.254.0.0/16,192.0.0.0/24,192.0.2.0/24,192.88.99.0/24,198.18.0.0/15,198.51.100.0/24,203.0.113.0/24,224.0.0.0/3,168.63.129.16",
                a
            );
    }

    public static bool Source(Options o, IPAddress ip) =>
        !Matches(o.Block, ip) && (IPAddress.IsLoopback(ip) || Private(ip) && Matches(o.Allow, ip));
}

public interface IAccess
{
    Task<Account?> Login(IPAddress ip, string name, string password, CancellationToken token);
    ValueTask Charge(
        Account user,
        string protocol,
        bool up,
        int bytes,
        CancellationToken token,
        Func<ValueTask>? send = null
    );
    void Event(string kind, string user, string message);
}
