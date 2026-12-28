using System.Diagnostics;

namespace SocksHub;

public sealed partial class Dashboard
{
    static string BuildVersion => typeof(Dashboard).Assembly.GetName().Version!.ToString(3);
    void SavePrefs(Preferences p)
    {
        prefs = p;
        File.WriteAllText(prefsPath, JsonSerializer.Serialize(p));
    }

    async void CheckVersion()
    {
        try
        {
            using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SocksHub/1.0");
            using var json = JsonDocument.Parse(
                await client.GetStringAsync(
                    "https://api.github.com/repos/wzsg/SocksHub/releases/latest"
                )
            );
            Alert(
                T($"当前版本 v{BuildVersion}，最新版本 ", $"Installed v{BuildVersion}, latest ")
                    + json.RootElement.GetProperty("tag_name").GetString()
            );
        }
        catch (Exception e)
        {
            Alert(e.Message);
        }
    }

    void Settings()
    {
        main.Children.Add(Divider());
        var o = state.Config;
        var host = Field(o.Host, 226);
        var port = Field(o.Port.ToString());
        var allow = Field(o.Allow, 340);
        var block = Field(o.Block, 340);
        var max = Field(o.Max.ToString());
        var timeout = Field(o.Timeout.ToString());
        var idle = Field(o.Idle.ToString());
        var days = Field(o.Days.ToString());
        var udp = Check(T("允许 UDP", "Enable UDP"), o.Udp);
        var auto = Check(T("启动时运行代理", "Start proxy on launch"), o.Start);
        var trayClose = Check(T("关闭到托盘", "Close to tray"), prefs.Tray);
        var hide = Check(T("启动时隐藏", "Start hidden"), prefs.Minimized);
        var theme = Choice(T("跟随系统|浅色|深色", "System|Light|Dark"), prefs.Theme);
        var lang = Choice("简体中文|English", prefs.English ? 1 : 0);
        var ips = System
            .Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(x => x.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
            .SelectMany(x => x.GetIPProperties().UnicastAddresses)
            .Where(x => Access.Private(x.Address) || System.Net.IPAddress.IsLoopback(x.Address))
            .ToArray();
        var nic = Choice(string.Join("|", ips.Select(x => x.Address.ToString())), -1);
        nic.SelectionChanged += (_, _) =>
        {
            if (nic.SelectedIndex >= 0)
                host.Text = ips[nic.SelectedIndex].Address.ToString();
        };
        main.Children.Add(
            Stack(
                Label(T("网络与访问", "Network and access"), 19, Ink, true),
                Form(T("监听地址 / 网卡", "Bind address / IP"), Row(host, nic)),
                Form(T("监听端口", "Port"), port),
                Form(T("来源白名单", "Allow sources"), allow),
                Form(T("黑名单", "Deny sources"), block),
                Label(
                    T(
                        "局域网需指定私网地址和来源 IP/CIDR，多个用英文逗号分隔。SOCKS5 不加密。",
                        "LAN requires a private IP and comma-separated source IPs/CIDRs. SOCKS5 is unencrypted."
                    ),
                    13,
                    Soft
                ),
                Row(udp, auto),
                Form(T("全局连接数", "Max connections"), max),
                Form(T("连接超时（秒）", "Connect timeout (s)"), timeout),
                Form(T("空闲超时（秒）", "Idle timeout (s)"), idle),
                Form(T("日志保存天数", "Log days"), days),
                Divider(),
                Label(T("外观与启动", "Appearance & startup"), 19, Ink, true),
                Row(trayClose, hide),
                Form(T("主题 / 语言", "Theme / Language"), Row(theme, lang))
            )
        );
        main.Children.Add(
            Row(
                Btn(
                    T("保存设置", "Save settings"),
                    async () =>
                    {
                        try
                        {
                            var next = new Options(
                                host.Text.Trim(),
                                int.Parse(port.Text),
                                udp.IsChecked == true,
                                int.Parse(max.Text),
                                int.Parse(timeout.Text),
                                int.Parse(idle.Text),
                                allow.Text.Trim(),
                                block.Text.Trim(),
                                int.Parse(days.Text),
                                auto.IsChecked == true
                            );
                            if (
                                next != o
                                && state.Running
                                && !Confirm(
                                    T(
                                        "将重启代理并断开现有连接，继续？",
                                        "Restart and disconnect current sessions?"
                                    )
                                )
                            )
                                return;
                            if (next != o && !await Refresh(new("configure", Settings: next), true))
                                return;
                            SavePrefs(
                                new(
                                    lang.SelectedIndex == 1,
                                    theme.SelectedIndex,
                                    trayClose.IsChecked == true,
                                    hide.IsChecked == true
                                )
                            );
                            Navigate(5);
                        }
                        catch (Exception e)
                        {
                            Alert(e.Message);
                        }
                    },
                    true
                ),
                Btn(T("检查更新", "Check updates"), CheckVersion),
                Btn(T("复制更新地址", "Copy URL"), () =>
                    Clipboard.SetText("https://github.com/wzsg/SocksHub/releases/latest")
                ),
                Label(
                    $"   v{BuildVersion} · MIT · "
                        + (
                            Program.Service ? "Service"
                            : Program.Portable ? "Portable"
                            : "Desktop"
                        ),
                    13,
                    Soft
                )
            )
        );
    }
}
