using System.Text;
using System.Windows.Data;
using System.Windows.Shapes;

namespace SocksHub;

public sealed partial class Dashboard
{
    DataGrid Table(string headers, double height = 365)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserAddRows = false,
            CanUserReorderColumns = false,
            RowHeight = 38,
            FontSize = 14,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = Line,
            RowBackground = Base,
            Foreground = Ink,
            Background = Base,
            BorderThickness = new Thickness(0),
            Height = height,
            Margin = new Thickness(0, 10, 0, 0),
            SelectionMode = DataGridSelectionMode.Single,
        };
        var style = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        style.Setters.Add(new Setter(BackgroundProperty, Side));
        style.Setters.Add(new Setter(ForegroundProperty, Soft));
        style.Setters.Add(new Setter(PaddingProperty, new Thickness(8, 9, 0, 9)));
        grid.ColumnHeaderStyle = style;
        var cell = new Style(typeof(TextBlock));
        cell.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
        cell.Setters.Add(new Setter(MarginProperty, new Thickness(8, 0, 0, 0)));
        cell.Setters.Add(
            new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis)
        );
        foreach (var h in headers.Split('|'))
            grid.Columns.Add(
                new DataGridTextColumn
                {
                    Header = h,
                    Binding = new Binding($"[{grid.Columns.Count}]"),
                    ElementStyle = cell,
                    Width = new DataGridLength(
                        h.Contains("IP")
                        || h.Contains("地址")
                        || h.Contains("Target")
                        || h.Contains("时间")
                        || h == "Time"
                            ? 1.65
                            : 1,
                        DataGridLengthUnitType.Star
                    ),
                }
            );
        grid.SizeChanged += (_, _) =>
        {
            var weights = grid
                .Columns.Select(c => c.Header.ToString()!)
                .Select(h =>
                    h is "事件" or "Event" ? 3d
                    : h.Contains("IP")
                    || h.Contains("地址")
                    || h.Contains("Target")
                    || h.Contains("时间")
                    || h == "Time"
                        ? 1.65
                    : 1
                )
                .ToArray();
            for (int i = 0; i < weights.Length; i++)
                grid.Columns[i].Width = Math.Max(
                    40,
                    (grid.ActualWidth - 20) * weights[i] / weights.Sum()
                );
        };
        return grid;
    }

    static string[]? Selected(DataGrid table) => table.SelectedItem as string[];

    static void Fill(DataGrid grid, IEnumerable<string[]> rows)
    {
        var key = Selected(grid)?[^1];
        var data = rows.ToList();
        grid.ItemsSource = data;
        if (key != null)
            grid.SelectedItem = data.FirstOrDefault(r => r[^1] == key);
    }

    static void Export(DataGrid grid)
    {
        var d = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "SocksHub.csv" };
        if (d.ShowDialog() != true)
            return;
        static string Csv(string s) =>
            "\""
            + ("=+-@".Contains(s.FirstOrDefault()) ? "'" : "")
            + s.Replace("\"", "\"\"")
            + "\"";
        var lines = grid
            .Items.Cast<string[]>()
            .Select(r => string.Join(",", r.Take(grid.Columns.Count).Select(Csv)));
        File.WriteAllLines(
            d.FileName,
            lines.Prepend(string.Join(",", grid.Columns.Select(c => Csv(c.Header.ToString()!)))),
            Encoding.UTF8
        );
    }

    string Today =>
        DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    void Home()
    {
        var uptime = Label("", 13, Soft);
        var address = Row(
            Glyph("\uE968"),
            Label(Endpoint, 19, Ink, true),
            Btn(Glyph("\uE8C8", Soft, 15), () => Clipboard.SetText(Endpoint)),
            Label(state.Config.Udp ? "   TCP + UDP" : "   TCP", 14, Soft)
        );
        main.Children.Add(Pair(address, uptime));
        main.Children.Add(Divider());
        var online = Label("", 29, Ink, true);
        var count = Label("", 29, Ink, true);
        var total = Label("", 29, Ink, true);
        StackPanel Metric(string icon, string name, TextBlock val) =>
            Row(Glyph(icon, Blue, 27), Stack(Label(name, 15, Soft), val));
        main.Children.Add(
            Cols(
                Metric("\uE716", T("在线用户", "Online users"), online),
                Metric("\uE71B", T("活跃连接", "Connections"), count),
                Metric("\uE9D9", T("今日流量", "Today"), total)
            )
        );
        main.Children.Add(Divider());
        var dl = Label("", 15, Blue, true);
        var ul = Label("", 15, Green, true);
        main.Children.Add(
            Pair(
                Row(Glyph("\uE9D9"), Label(T("实时流量", "Live traffic"), 19, Ink, true)),
                Row(dl, ul)
            )
        );
        var canvas = new Canvas { Height = 202, Margin = new Thickness(0, 8, 10, 0) };
        main.Children.Add(canvas);
        main.Children.Add(Divider());
        main.Children.Add(
            Pair(
                Row(Glyph("\uE716"), Label(T("在线用户", "Online users"), 19, Ink, true)),
                Btn(T("查看连接  →", "Connections  →"), () => Navigate(2))
            )
        );
        var table = Table(T("用户名|来源 IP|连接数", "User|Source IP|Connections"), 155);
        main.Children.Add(table);
        void Plot()
        {
            canvas.Children.Clear();
            double w = canvas.ActualWidth - 92;
            if (w < 10)
                return;
            double peak = Math.Max(4096, Math.Max(up.Max(), down.Max()));
            double step = Math.Pow(2, Math.Ceiling(Math.Log2(peak))) / 4;
            void Caption(string text, double x, double y)
            {
                var label = Label(text, 12, Soft);
                Canvas.SetLeft(label, x);
                Canvas.SetTop(label, y);
                canvas.Children.Add(label);
            }
            for (int i = 0; i <= 4; i++)
            {
                var y = 12 + 39 * i;
                canvas.Children.Add(
                    new Line
                    {
                        X1 = 78,
                        X2 = 78 + w,
                        Y1 = y,
                        Y2 = y,
                        Stroke = this.Line,
                    }
                );
                Caption(Size((4 - i) * step) + "/s", 0, y - 13);
            }
            for (int i = 0; i <= 6; i++)
                Caption($"{10 * i - 60} s", 68 + w * i / 6, 171);
            void Draw(double[] values, Brush color)
            {
                PointCollection pts = new();
                for (int i = 0; i < 61; i++)
                    pts.Add(new(78 + w * i / 60, 168 - 39 * values[i] / step));
                var area = new PointCollection(pts) { new(78 + w, 168), new(78, 168) };
                canvas.Children.Add(
                    new Polygon
                    {
                        Points = area,
                        Fill = new LinearGradientBrush(
                            ((SolidColorBrush)color).Color,
                            Colors.Transparent,
                            90
                        ),
                        Opacity = .23,
                    }
                );
                canvas.Children.Add(
                    new Polyline
                    {
                        Points = pts,
                        Stroke = color,
                        StrokeThickness = 2.3,
                        StrokeLineJoin = PenLineJoin.Round,
                    }
                );
            }
            Draw(down, Blue);
            Draw(up, Green);
        }
        canvas.SizeChanged += (_, _) => Plot();
        update = () =>
        {
            var groups = state.Links.GroupBy(l => l.Name).ToList();
            online.Text = $"{groups.Count} / {state.Users.Length}";
            count.Text = state.Links.Length.ToString();
            total.Text = Size(state.Stats.Where(x => x.Day == Today).Sum(x => x.Up + x.Down));
            dl.Text = "↓ " + T("下载 ", "Download ") + Size(down[60]) + "/s";
            ul.Text = "↑ " + T("上传 ", "Upload ") + Size(up[60]) + "/s";
            var start = state.Logs.FirstOrDefault(x => x.Message == "Started");
            uptime.Text =
                state.Running && start != null
                    ? (DateTime.Now - start.Time).ToString(@"hh\:mm\:ss")
                    : "";
            Plot();
            Fill(
                table,
                groups.Select(g =>
                    new[]
                    {
                        g.Key,
                        string.Join(", ", g.Select(x => x.Source).Distinct()),
                        g.Count().ToString(),
                        g.Key,
                    }
                )
            );
        };
    }

    TextBox Field(string text = "", int width = 170) =>
        new()
        {
            Text = text,
            Width = width,
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(3),
            VerticalContentAlignment = VerticalAlignment.Center,
            Foreground = Ink,
            Background = Base,
            BorderBrush = Line,
        };

    ComboBox Choice(string values, int index = 0) =>
        new()
        {
            ItemsSource = values.Split('|'),
            SelectedIndex = index,
            MinWidth = 100,
            Padding = new Thickness(8),
            Margin = new Thickness(3),
            VerticalAlignment = VerticalAlignment.Center,
        };

    Button Pause()
    {
        Button? btn = null;
        btn = Btn(T("暂停", "Pause"), () =>
        {
            paused = !paused;
            btn!.Content = paused ? T("继续", "Resume") : T("暂停", "Pause");
        });
        return btn;
    }

    void Connections()
    {
        main.Children.Add(Divider());
        var search = Field();
        var type = Choice(T("全部|TCP|UDP", "All|TCP|UDP"));
        var grid = Table(
            T(
                "用户|来源 IP|协议|目标地址|时长|上传|下载|速度",
                "User|IP|Type|Target|Age|Up|Down|Speed"
            ),
            430
        );
        main.Children.Add(
            Pair(
                Row(Label(T("用户 / IP", "User / IP")), search, type),
                Row(Pause(), Btn(T("断开选中", "Disconnect"), () =>
                    {
                        if (Selected(grid) is { } r)
                            Run(new("disconnect", Id: long.Parse(r[^1])));
                    }), Btn(T("全部断开", "Drop all"), () =>
                    {
                        if (Confirm(T("断开所有连接？", "Disconnect all?")))
                            Run(new("disconnect"));
                    }))
            )
        );
        main.Children.Add(grid);
        main.Children.Add(Btn(T("阻止选中的来源 IP", "Block selected IP"), () =>
            {
                if (
                    Selected(grid) is { } r
                    && Confirm(r[1] + T(" 加入黑名单并重启？", " Block and restart?"))
                )
                    Run(
                        new(
                            "configure",
                            Settings: state.Config with
                            {
                                Block = (state.Config.Block + "," + r[1]).Trim(','),
                            }
                        )
                    );
            }));
        Dictionary<long, long> previous = [];
        long stamp = Environment.TickCount64;
        update = () =>
        {
            var now = Environment.TickCount64;
            Fill(
                grid,
                state
                    .Links.Where(l =>
                        (type.SelectedIndex == 0 || type.Text == l.Protocol)
                        && (l.Name + " " + l.Source).Contains(
                            search.Text,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    .Select(l =>
                        new[]
                        {
                            l.Name,
                            l.Source,
                            l.Protocol,
                            l.Target,
                            (DateTime.Now - l.Since).ToString(@"hh\:mm\:ss"),
                            Size(l.Up),
                            Size(l.Down),
                            Size(
                                (l.Up + l.Down - previous.GetValueOrDefault(l.Id, l.Up + l.Down))
                                    * 1000d
                                    / Math.Max(1, now - stamp)
                            ) + "/s",
                            l.Id.ToString(),
                        }
                    )
            );
            previous = state.Links.ToDictionary(l => l.Id, l => l.Up + l.Down);
            stamp = now;
        };
    }

    void Traffic()
    {
        main.Children.Add(Divider());
        var period = Choice(
            T("今日|昨日|近 7 天|近 30 天|本月|全部", "Today|Yesterday|7 days|30 days|Month|All"),
            2
        );
        var grid = Table(
            T("用户|上传|下载|连接数|最后在线时间", "User|Up|Down|Sessions|Time"),
            230
        );
        var summary = Label("", 18, Ink, true);
        var chart = new StackPanel();
        main.Children.Add(
            Pair(Row(period, summary), Btn(T("导出 CSV", "Export CSV"), () => Export(grid)))
        );
        main.Children.Add(grid);
        main.Children.Add(Divider());
        main.Children.Add(chart);
        update = () =>
        {
            var today = DateTime.Today;
            var first = period.SelectedIndex switch
            {
                0 => today,
                1 => today.AddDays(-1),
                2 => today.AddDays(-6),
                3 => today.AddDays(-29),
                4 => today.AddDays(1 - today.Day),
                _ => DateTime.MinValue,
            };
            var rows = state
                .Stats.Where(x =>
                    DateTime.ParseExact(
                        x.Day,
                        "yyyy-MM-dd",
                        System.Globalization.CultureInfo.InvariantCulture
                    ) >= first
                    && (period.SelectedIndex != 1 || x.Day != Today)
                )
                .ToArray();
            long sum = rows.Sum(x => x.Up + x.Down),
                tcp = rows.Where(x => x.Protocol == "TCP").Sum(x => x.Up + x.Down);
            summary.Text =
                "  ↑ "
                + Size(rows.Sum(x => x.Up))
                + "     ↓ "
                + Size(rows.Sum(x => x.Down))
                + "     Σ "
                + Size(sum);
            var ranks = rows.GroupBy(x => x.Name).OrderByDescending(g => g.Sum(x => x.Up + x.Down));
            Fill(
                grid,
                ranks.Select(g =>
                    new[]
                    {
                        g.Key,
                        Size(g.Sum(x => x.Up)),
                        Size(g.Sum(x => x.Down)),
                        g.Sum(x => x.Count).ToString(),
                        g.Max(x => x.Last).ToString("yyyy-MM-dd HH:mm"),
                        g.Key,
                    }
                )
            );
            chart.Children.Clear();
            void Bar(string title, long amount, long max, Brush color)
            {
                var text = Label(title, 14);
                text.Width = 110;
                var value = Label(Size(amount), 14);
                value.Width = 110;
                chart.Children.Add(
                    Pair(
                        text,
                        Row(
                            new ProgressBar
                            {
                                Maximum = Math.Max(1, max),
                                Value = amount,
                                Width = 420,
                                Height = 10,
                                Background = Side,
                                Foreground = color,
                                BorderThickness = new Thickness(0),
                                Margin = new Thickness(8),
                            },
                            value
                        )
                    )
                );
            }
            Bar("TCP", tcp, sum, Blue);
            Bar("UDP", sum - tcp, sum, Green);
            chart.Children.Add(Label(T("用户流量占比", "User share"), 17, Ink, true));
            foreach (var g in ranks)
                Bar(g.Key, g.Sum(x => x.Up + x.Down), sum, Blue);
            chart.Children.Add(Label(T("每日流量", "Daily traffic"), 17, Ink, true));
            var daily = rows.GroupBy(x => x.Day)
                .OrderByDescending(g => g.Key)
                .Select(g => (g.Key, N: g.Sum(x => x.Up + x.Down)))
                .ToList();
            var peak = daily.Count == 0 ? 0 : daily.Max(d => d.N);
            foreach (var g in daily)
                Bar(g.Key, g.N, peak, Green);
        };
    }

    void Logs()
    {
        main.Children.Add(Divider());
        var search = Field();
        var type = Choice(T("全部|Info|Warn|Error", "All|Info|Warn|Error"));
        var date = new DatePicker { Width = 150, Margin = new Thickness(4) };
        var grid = Table(T("时间|级别|用户|事件", "Time|Level|User|Event"), 485);
        grid.Columns[3].Width = new DataGridLength(3, DataGridLengthUnitType.Star);
        main.Children.Add(
            Pair(
                Row(Label(T("搜索", "Search")), search, type, date),
                Row(Pause(), Btn(T("导出 CSV", "Export CSV"), () => Export(grid)))
            )
        );
        main.Children.Add(grid);
        update = () =>
            Fill(
                grid,
                state
                    .Logs.Where(x =>
                        (type.SelectedIndex == 0 || type.Text == x.Kind)
                        && (date.SelectedDate == null || date.SelectedDate == x.Time.Date)
                        && (x.User + " " + x.Message).Contains(
                            search.Text,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    .Select(x =>
                        new[]
                        {
                            x.Time.ToString("MM-dd HH:mm:ss"),
                            x.Kind,
                            x.User,
                            x.Message,
                            x.Time.Ticks.ToString(),
                        }
                    )
            );
    }
}
