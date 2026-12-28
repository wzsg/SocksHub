using System.Diagnostics;
using System.Security.Cryptography;
using QRCoder;

namespace SocksHub;

public sealed partial class Dashboard
{
    CheckBox Check(string label, bool value) =>
        new()
        {
            Content = label,
            IsChecked = value,
            Margin = new Thickness(6, 10, 8, 10),
            Foreground = Ink,
            VerticalContentAlignment = VerticalAlignment.Center,
        };

    UIElement Form(string caption, FrameworkElement input)
    {
        var title = Label(caption, 14, Soft);
        title.Width = 195;
        return Row(title, input);
    }

    void Accounts()
    {
        main.Children.Add(Divider());
        var filter = Field();
        var status = Choice(T("全部|启用|禁用", "All|Enabled|Disabled"));
        var table = Table(
            T("用户名|状态|连接数|累计流量|剩余额度|备注", "User|Status|Links|Total|Left|Note"),
            385
        );
        Account? Pick() => state.Users.FirstOrDefault(x => x.Name == Selected(table)?[^1]);
        void Act(string action)
        {
            if (Pick() is { } a && Confirm($"{a.Name} · {action} ?"))
                Run(new(action, a.Name));
        }
        main.Children.Add(
            Pair(
                Row(Label(T("搜索", "Search")), filter, status),
                Btn(T("＋ 新建用户", "＋ Create user"), () => Editor(null), true)
            )
        );
        main.Children.Add(table);
        table.MouseDoubleClick += (_, _) =>
        {
            if (Pick() is { } a)
                Editor(a);
        };
        main.Children.Add(Row(Btn(T("编辑 / 重置密码", "Edit / Reset"), () =>
                {
                    if (Pick() is { } a)
                        Editor(a);
                }), Btn(T("启用 / 禁用", "Toggle"), () =>
                {
                    if (Pick() is { } a)
                        Run(new("edit", User: a with { Enabled = !a.Enabled }));
                }), Btn(T("断开连接", "Drop"), () => Act("disconnect")), Btn(T("清零统计", "Clear"), () => Act("clear")), Btn(T("删除", "Delete"), () => Act("delete"))));
        main.Children.Add(
            Label(
                T(
                    "修改账号将断开该用户的现有连接。密码仅在创建或重置时显示。",
                    "Edits disconnect this user. Passwords are shown only once."
                ),
                14,
                Soft
            )
        );
        update = () =>
            Fill(
                table,
                state
                    .Users.Where(a =>
                        (a.Name + " " + a.Note).Contains(
                            filter.Text,
                            StringComparison.OrdinalIgnoreCase
                        ) && (status.SelectedIndex == 0 || a.Enabled == (status.SelectedIndex == 1))
                    )
                    .Select(a =>
                    {
                        var n = state.Links.Count(x => x.Name == a.Name);
                        long used = state
                            .Stats.Where(x => x.Name == a.Name)
                            .Sum(x => x.Up + x.Down);
                        return new[]
                        {
                            a.Name,
                            !a.Enabled ? T("禁用", "Disabled")
                            : a.Until <= DateTime.Now ? T("过期", "Expired")
                            : n > 0 ? T("● 在线", "Online")
                            : T("离线", "Offline"),
                            n.ToString(),
                            Size(used),
                            a.QuotaMB == 0 ? "∞" : Size(Math.Max(0, a.QuotaMB * 1048576 - used)),
                            a.Note,
                            a.Name,
                        };
                    })
            );
    }

    Window Dialog(string title, StackPanel content) =>
        new()
        {
            Title = title,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 575,
            SizeToContent = SizeToContent.Height,
            MaxHeight = SystemParameters.WorkArea.Height - 40,
            Background = Base,
            Foreground = Ink,
            FontSize = 15,
            FontFamily = FontFamily,
            Content = new ScrollViewer
            {
                Content = content,
                Padding = new Thickness(24),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            },
        };

    static string Secret() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    void Editor(Account? old)
    {
        var a = old ?? new Account("");
        var name = Field(a.Name, 290);
        name.IsReadOnly = old != null;
        var note = Field(a.Note, 290);
        var password = new PasswordBox
        {
            Width = 204,
            Padding = new Thickness(6),
            Margin = new Thickness(3),
            Password = old == null ? Secret() : "",
        };
        var enabled = Check(T("启用账号", "Enabled"), a.Enabled);
        var udp = Check(T("允许 UDP", "Allow UDP"), a.Udp);
        var expires = new DatePicker
        {
            SelectedDate = a.Until?.AddDays(-1),
            Width = 190,
            Margin = new Thickness(3),
        };
        var max = Field(a.Max.ToString());
        var upload = Field(a.UpKB.ToString());
        var download = Field(a.DownKB.ToString());
        var quota = Field(a.QuotaMB.ToString());
        var sources = Field(a.Sources, 290);
        string title = old == null ? T("新建用户", "New account") : T("编辑用户", "Edit account");
        var body = Stack(
            Label(title, 23, Ink, true),
            Form(T("用户名", "Username"), name),
            Form(T("备注", "Note"), note),
            Form(
                T("密码", "Password"),
                Row(password, Btn(T("随机", "New"), () => password.Password = Secret()))
            ),
            Label(
                T(
                    "至少 12 个字符，编辑时留空保留原密码。",
                    "12+ characters. Leave blank on edit to keep password."
                ),
                13,
                Soft
            ),
            Row(enabled, udp),
            Form(T("有效至（留空永久）", "Valid through"), expires),
            Form(T("允许来源 IP / CIDR", "Source IP / CIDR"), sources),
            Form(T("并发上限", "Connection limit"), max),
            Divider(),
            Label(T("以下限额填 0 表示不限", "Zero means unlimited"), 14, Soft),
            Form(T("上传 KB/s", "Upload KB/s"), upload),
            Form(T("下载 KB/s", "Download KB/s"), download),
            Form(T("流量配额 MB", "Quota MB"), quota)
        );
        var dlg = Dialog(title, body);
        var save = Btn(
            T("保存账号", "Save"),
            async () =>
            {
                try
                {
                    var u = new Account(
                        name.Text.Trim(),
                        note.Text,
                        enabled.IsChecked == true,
                        udp.IsChecked == true,
                        int.Parse(max.Text),
                        int.Parse(upload.Text),
                        int.Parse(download.Text),
                        long.Parse(quota.Text),
                        sources.Text.Trim(),
                        expires.SelectedDate?.AddDays(1)
                    );
                    string pass = password.Password;
                    body.IsEnabled = false;
                    if (
                        await Refresh(
                            new(old == null ? "create" : "edit", User: u, Password: pass),
                            true
                        )
                    )
                    {
                        dlg.Close();
                        if (pass != "")
                            Credentials(u.Name, pass);
                    }
                }
                catch (Exception e)
                {
                    MessageBox.Show(dlg, e.Message);
                }
                finally
                {
                    body.IsEnabled = true;
                }
            },
            true
        );
        body.Children.Add(save);
        dlg.ShowDialog();
    }

    void Credentials(string name, string pass)
    {
        var uri = $"socks5://{name}:{Uri.EscapeDataString(pass)}@{Endpoint}";
        using var data = QRCodeGenerator.GenerateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        using var qr = new PngByteQRCode(data);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.StreamSource = new MemoryStream(qr.GetGraphic(6));
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.EndInit();
        var text = Field(pass, 308);
        text.IsReadOnly = true;
        var body = Stack(
            Label(T("凭证仅显示一次", "Save these credentials now"), 21, Ink, true),
            Label(name + "  ·  " + Endpoint),
            Form(T("密码", "Password"), text),
            new Image
            {
                Source = bmp,
                Height = 225,
                Margin = new Thickness(10),
            },
            Row(
                Btn(T("复制密码", "Copy password"), () => Clipboard.SetText(pass)),
                Btn(T("复制完整 URI", "Copy full URI"), () => Clipboard.SetText(uri), true)
            ),
            Label(
                T("二维码含密码，请妥善保管。", "QR includes your password. Keep it private."),
                14,
                Soft
            )
        );
        Dialog("SocksHub", body).ShowDialog();
    }
}
