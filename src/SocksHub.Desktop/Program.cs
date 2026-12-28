global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Text.Json;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using System.Windows.Media.Imaging;
global using System.Windows.Threading;
global using Microsoft.Win32;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace SocksHub;

sealed class Remote : IHub
{
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);

    public async Task<Snapshot> Call(Request request)
    {
        using var pipe = new NamedPipeClientStream(
            ".",
            "SocksHub.Control.v1",
            PipeDirection.InOut,
            PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification
        );
        await pipe.ConnectAsync(2500);
        if (
            !GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid)
            || System.Diagnostics.Process.GetProcessById((int)pid).SessionId != 0
        )
            throw new IOException("Invalid service");
        using var w = new StreamWriter(pipe) { AutoFlush = true };
        using var reader = new StreamReader(pipe);
        await w.WriteLineAsync(JsonSerializer.Serialize(request));
        var response = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(12));
        return JsonSerializer.Deserialize<Snapshot>(response!)!;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

record Preferences(bool English = false, int Theme = 0, bool Tray = true, bool Minimized = false);

static class Program
{
    public static readonly bool Portable = File.Exists(
        Path.Combine(AppContext.BaseDirectory, "portable.flag")
    );
    public static readonly string Folder = Portable
        ? Path.Combine(AppContext.BaseDirectory, "Data")
        : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SocksHub"
        );
    public static readonly bool Service =
        !Portable
        && Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SocksHub") != null;

    [STAThread]
    static void Main(string[] args)
    {
        using var single = new Mutex(true, @"Local\SocksHub.Desktop", out var created);
        if (!created)
        {
            MessageBox.Show(
                "SocksHub 已在运行，请查看通知栏。\nAlready running. Check the notification area."
            );
            return;
        }
        try
        {
            Directory.CreateDirectory(Folder);
            var app = new System.Windows.Application();
            IHub hub = Service ? new Remote() : new Engine(Path.Combine(Folder, "hub.db"));
            var window = new Dashboard(hub);
            app.Run(window);
            Task.Run(async () => await hub.DisposeAsync()).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, "SocksHub");
            Environment.ExitCode = 1;
        }
    }
}
