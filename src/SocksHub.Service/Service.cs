using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text.Json;

namespace SocksHub;

sealed class Host : ServiceBase
{
    static void Main() => Run(new Host { ServiceName = "SocksHub" });

    readonly CancellationTokenSource exit = new();
    Task? worker;

    protected override void OnStart(string[] args)
    {
        var owner = (SecurityIdentifier)
            new NTAccount(Environment.GetCommandLineArgs()[1]).Translate(
                typeof(SecurityIdentifier)
            );
        var acl = new PipeSecurity();
        acl.AddAccessRule(
            new(
                new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl,
                AccessControlType.Deny
            )
        );
        acl.AddAccessRule(new(owner, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        acl.AddAccessRule(
            new(
                WindowsIdentity.GetCurrent().User!,
                PipeAccessRights.FullControl,
                AccessControlType.Allow
            )
        );
        var pipe = NamedPipeServerStreamAcl.Create(
            "SocksHub.Control.v1",
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance,
            16384,
            16384,
            acl
        );
        var dir = Directory.CreateDirectory(
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SocksHub"
            )
        );
        var hub = new Engine(Path.Combine(dir.FullName, "service.db"));
        worker = Task.Run(() => Serve(hub, pipe, exit.Token));
    }

    static async Task Serve(Engine hub, NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using var instance = hub;
        using var channel = pipe;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await pipe.WaitForConnectionAsync(ct);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(10000);
                using var reader = new StreamReader(pipe, leaveOpen: true);
                await using var writer = new StreamWriter(pipe, leaveOpen: true);
                var line = await reader.ReadLineAsync(timeout.Token);
                if (line != null && line.Length < 65536)
                {
                    var snapshot = await hub.Call(JsonSerializer.Deserialize<Request>(line)!);
                    await writer.WriteLineAsync(
                        JsonSerializer.Serialize(snapshot).AsMemory(),
                        timeout.Token
                    );
                    await writer.FlushAsync(timeout.Token);
                    // Keep the pipe open until the client consumes the response.
                    await reader.ReadLineAsync(timeout.Token);
                }
            }
            catch (Exception e)
                when (e is IOException or JsonException or OperationCanceledException)
            { }
            finally
            {
                try
                {
                    pipe.Disconnect();
                }
                catch (InvalidOperationException) { }
            }
        }
    }

    protected override void OnStop()
    {
        exit.Cancel();
        worker?.GetAwaiter().GetResult();
    }
}
