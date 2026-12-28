using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using Forms = System.Windows.Forms;

namespace SocksHub;

public sealed partial class Dashboard : Window
{
    readonly IHub hub;
    readonly string prefsPath = Path.Combine(Program.Folder, "preferences.json");
    Preferences prefs = new();
    Snapshot state = new(new(), false, [], [], [], []);
    readonly Forms.NotifyIcon tray = new();
    readonly Dictionary<string, System.Drawing.Icon> icons = [];
    readonly SemaphoreSlim serial = new(1);
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly StackPanel main = new();
    readonly double[] up = new double[61],
        down = new double[61];
    long oldUp,
        oldDown,
        last;
    int page;
    bool quitting,
        paused,
        busy;
    Action? update;

    string T(string zh, string en) => prefs.English ? en : zh;

    Brush B(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

    bool Dark =>
        prefs.Theme == 2
        || prefs.Theme == 0
            && Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",
                1
            )
                is 0;
    Brush Ink => B(Dark ? "#f1f5ff" : "#11182b");
    Brush Soft => B(Dark ? "#acbad3" : "#53617a");
    Brush Base => B(Dark ? "#151926" : "#fafbff");
    Brush Side => B(Dark ? "#20263a" : "#eaf0ff");
    Brush Line => B(Dark ? "#354059" : "#dbe1ed");
    Brush Blue => B(Dark ? "#75acff" : "#1764fa");
    Brush Green => B(Dark ? "#40d5ac" : "#009c70");
    string[] Names =>
        T(
                "仪表盘|用户管理|在线连接|流量统计|运行日志|设置",
                "Dashboard|Users|Connections|Traffic|Logs|Settings"
            )
            .Split('|');
    string Endpoint =>
        new System.Net.IPEndPoint(
            System.Net.IPAddress.Parse(state.Config.Host),
            state.Config.Port
        ).ToString();
    string Status => state.Running ? T("运行中", "Running") : T("已停止", "Stopped");

    TextBlock Label(string text, int size = 15, Brush? color = null, bool bold = false) =>
        new()
        {
            Text = text,
            FontSize = size,
            Foreground = color ?? Ink,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 5, 12, 5),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

    TextBlock Glyph(string code, Brush? color = null, int size = 20)
    {
        var t = Label(code, size, color);
        t.FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets");
        return t;
    }

    static StackPanel Stack(params UIElement[] items)
    {
        var s = new StackPanel();
        foreach (var i in items)
            s.Children.Add(i);
        return s;
    }

    static StackPanel Row(params UIElement[] items)
    {
        var s = Stack(items);
        s.Orientation = Orientation.Horizontal;
        return s;
    }

    static Grid Cols(params UIElement[] items)
    {
        var g = new Grid();
        foreach (var i in items)
        {
            g.ColumnDefinitions.Add(new());
            Grid.SetColumn(i, g.Children.Count);
            g.Children.Add(i);
        }
        return g;
    }

    static DockPanel Pair(UIElement left, UIElement right)
    {
        var d = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        d.Children.Add(right);
        d.Children.Add(left);
        return d;
    }

    Border Divider() =>
        new()
        {
            Height = 1,
            Background = Line,
            Margin = new Thickness(0, 12, 0, 12),
        };

    static readonly ControlTemplate ButtonSkin = (ControlTemplate)
        XamlReader.Parse(
            """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
            <Border Name="box" Background="{TemplateBinding Background}" CornerRadius="8" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" Padding="{TemplateBinding Padding}">
            <ContentPresenter VerticalAlignment="Center" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}"/></Border>
            <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="box" Property="BorderBrush" Value="#4388ff"/></Trigger>
            <Trigger Property="IsPressed" Value="True"><Setter TargetName="box" Property="Opacity" Value=".64"/></Trigger></ControlTemplate.Triggers></ControlTemplate>
            """
        );

    Button Btn(object title, Action action, bool accent = false)
    {
        var b = new Button
        {
            Template = ButtonSkin,
            Background = accent ? B("#1664fa") : Base,
            Foreground = accent ? Brushes.White : Ink,
            BorderBrush = accent ? Brushes.Transparent : Line,
            Padding = new Thickness(14, 8, 14, 8),
            Content = title,
            Margin = new Thickness(3),
            Cursor = Cursors.Hand,
            FontSize = 14,
        };
        b.Click += (_, _) =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Alert(e.Message);
            }
        };
        return b;
    }

    void Alert(string s) => MessageBox.Show(this, s, "SocksHub");

    bool Confirm(string s) =>
        MessageBox.Show(this, s, "SocksHub", MessageBoxButton.YesNo, MessageBoxImage.Question)
        == MessageBoxResult.Yes;

    public Dashboard(IHub hub)
    {
        this.hub = hub;
        if (File.Exists(prefsPath))
            try
            {
                prefs = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(prefsPath))
                    ?? new();
            }
            catch (JsonException) { }
        Title = "SocksHub";
        Width = 1180;
        Height = 790;
        MinWidth = 1000;
        MinHeight = 650;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new("Segoe UI, Microsoft YaHei UI");
        FontSize = 15;
        UseLayoutRounding = true;
        foreach (var name in new[] { "Running", "Stopped", "Busy", "Error" })
        {
            using var stream = Application
                .GetResourceStream(
                    new Uri("/SocksHub;component/Icons/" + name + ".ico", UriKind.Relative)
                )
                .Stream;
            icons[name] = new System.Drawing.Icon(stream, 32, 32);
        }
        tray.Icon = icons["Busy"];
        tray.Visible = true;
        tray.DoubleClick += (_, _) => Restore();
        tray.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Right)
                Menu();
        };
        Closing += (_, e) =>
        {
            if (!quitting && prefs.Tray)
            {
                e.Cancel = true;
                Hide();
            }
        };
        Closed += (_, _) =>
        {
            quitting = true;
            tick.Stop();
            tray.Dispose();
            foreach (var icon in icons.Values)
                icon.Dispose();
        };
        tick.Tick += async (_, _) =>
        {
            if (!busy && serial.CurrentCount > 0)
                await Refresh(new());
        };
        Loaded += async (_, _) =>
        {
            if (prefs.Minimized)
                Hide();
            await Refresh(new(), true);
            tick.Start();
        };
        Shell();
    }

    void Restore()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    void Quit()
    {
        quitting = true;
        Close();
    }

    void Menu()
    {
        var m = new Forms.ContextMenuStrip();
        void Item(string name, Action fn) =>
            m.Items.Add(name, null, (_, _) => Dispatcher.InvokeAsync(fn));
        m.Items.Add(Status + "   " + Endpoint).Enabled = false;
        m.Items.Add($"{state.Links.Length} " + Names[2]).Enabled = false;
        m.Items.Add(new Forms.ToolStripSeparator());
        Item(T("打开主窗口", "Open"), Restore);
        Item(T("复制代理地址", "Copy address"), () => Clipboard.SetText(Endpoint));
        foreach (int index in new[] { 1, 2, 5 })
            Item(Names[index], () =>
            {
                Restore();
                Navigate(index);
            });
        m.Items.Add(new Forms.ToolStripSeparator());
        Item(state.Running ? T("停止服务", "Stop") : T("启动服务", "Start"), Toggle);
        Item(T("重启服务", "Restart"), () => Run(new("restart")));
        Item(T("关闭到托盘", "Close to tray") + (prefs.Tray ? " ✓" : ""), () =>
            SavePrefs(prefs with { Tray = !prefs.Tray })
        );
        Item(T("退出 SocksHub", "Exit SocksHub"), Quit);
        m.Closed += (_, _) => Dispatcher.BeginInvoke(() => m.Dispose());
        m.Show(Forms.Cursor.Position);
    }

    void Toggle()
    {
        if (!state.Running && !state.Users.Any())
        {
            Restore();
            Navigate(1);
            Editor(null);
            return;
        }
        Run(new(state.Running ? "stop" : "start"));
    }

    async void Run(Request r) => await Refresh(r, true);

    async Task<bool> Refresh(Request r, bool redraw = false)
    {
        await serial.WaitAsync();
        busy = true;
        try
        {
            if (r.Action != "status")
                tray.Icon = icons["Busy"];
            var data = await Task.Run(() => hub.Call(r));
            if (quitting)
                return false;
            bool changed = state.Running != data.Running || state.Config != data.Config;
            state = data;
            var now = Environment.TickCount64;
            var secs = (now - last) / 1000d;
            if (last == 0 || secs >= .8)
            {
                long u = data.Stats.Sum(s => s.Up),
                    d = data.Stats.Sum(s => s.Down);
                Array.Copy(up, 1, up, 0, 60);
                Array.Copy(down, 1, down, 0, 60);
                up[60] = last == 0 ? 0 : Math.Max(0, u - oldUp) / secs;
                down[60] = last == 0 ? 0 : Math.Max(0, d - oldDown) / secs;
                last = now;
                oldUp = u;
                oldDown = d;
            }
            tray.Icon = icons[state.Running ? "Running" : "Stopped"];
            tray.Text =
                $"SocksHub · {Status}\n{Endpoint} · {data.Links.Select(x => x.Name).Distinct().Count()} / {data.Links.Length}\n↑ {Size(up[60])}/s   ↓ {Size(down[60])}/s";
            if (data.Error != "")
            {
                Alert(data.Error);
                if (!changed)
                    return false;
            }
            if (redraw || changed)
                Navigate(page);
            else if (!paused && IsVisible)
                update?.Invoke();
            return data.Error == "";
        }
        catch (Exception e)
        {
            if (!quitting)
            {
                tray.Icon = icons["Error"];
                if (redraw)
                    Alert(e.Message);
            }
            return false;
        }
        finally
        {
            busy = false;
            serial.Release();
        }
    }

    void Navigate(int index)
    {
        page = index;
        paused = false;
        Shell();
    }

    void Shell()
    {
        Background = Base;
        Foreground = Ink;
        var left = new DockPanel { Width = 195, Background = Side };
        string[] icons = ["\uE9D2", "\uE716", "\uE71B", "\uE9D9", "\uE9F9", "\uE713"];
        Button Nav(int i)
        {
            var fg = i == page ? Brushes.White : Ink;
            var b = Btn(
                Row(Glyph(icons[i], fg), Label(Names[i], 16, fg, i == page)),
                () => Navigate(i),
                i == page
            );
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Margin = new Thickness(12, 4, 12, 4);
            b.Height = 48;
            if (i != page)
            {
                b.Background = Brushes.Transparent;
                b.BorderBrush = Brushes.Transparent;
            }
            return b;
        }
        var settings = Nav(5);
        DockPanel.SetDock(settings, Dock.Bottom);
        left.Children.Add(settings);
        var nav = new StackPanel { Margin = new Thickness(0, 18, 0, 15) };
        left.Children.Add(nav);
        for (int i = 0; i < 5; i++)
            nav.Children.Add(Nav(i));
        var root = new DockPanel();
        root.Children.Add(left);
        if (main.Parent is ScrollViewer previous)
            previous.Content = null;
        main.Margin = new Thickness(30, 20, 30, 10);
        main.Children.Clear();
        update = null;
        root.Children.Add(
            new ScrollViewer
            {
                Content = main,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            }
        );
        Content = root;
        var title = Row(
            Label(Names[page], 28, Ink, true),
            Label("●  " + Status, 16, state.Running ? Green : Soft, true)
        );
        main.Children.Add(
            Pair(
                title,
                Row(
                    Btn(T("重启", "Restart"), () => Run(new("restart"))),
                    Btn(
                        state.Running ? T("停止服务", "Stop") : T("启动服务", "Start"),
                        Toggle,
                        !state.Running
                    )
                )
            )
        );
        switch (page)
        {
            case 0:
                Home();
                break;
            case 1:
                Accounts();
                break;
            case 2:
                Connections();
                break;
            case 3:
                Traffic();
                break;
            case 4:
                Logs();
                break;
            default:
                Settings();
                break;
        }
        update?.Invoke();
    }

    static string Size(double bytes)
    {
        int i = 0;
        while (bytes >= 1024 && i < 4)
        {
            i++;
            bytes /= 1024;
        }
        return $"{bytes:0.##} {new[] { "B", "KB", "MB", "GB", "TB" }[i]}";
    }
}
