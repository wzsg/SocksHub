# SocksHub

[English](README.md) · [下载](https://github.com/wzsg/SocksHub/releases/latest)

Windows 10/11 x64 的 SOCKS5 桌面服务，支持账号认证、TCP、UDP、限速、配额、在线会话、流量统计、CSV 和系统托盘。安装包自带 .NET 运行环境，未做代码签名。

![模拟数据仪表盘](docs/dashboard.png)

## 快速使用

1. 安装 Setup 或把便携版解压到只有自己可写的目录。安装前核对 SHA256SUMS。
2. 在「用户管理」中新建账号，用户名使用英文、数字、点、下划线或短横线。妥善保存仅显示一次的密码或二维码。
3. 点击启动服务。在客户端选择 SOCKS5，填入 127.0.0.1 和端口 1080，使用刚创建的凭证。浏览器建议启用代理 DNS。UDP 需要客户端支持 UDP ASSOCIATE 且保持控制连接。
4. 关闭窗口默认最小化到托盘。桌面模式退出程序会停止代理。需要自启时在安装器选择登录自启，并在设置启用「启动时运行代理」。

## 配置与限制

认证没有传输加密，仅限本机或可信私网。局域网使用时选择具体私网 IP，来源白名单填允许的 IP 或 CIDR，英文逗号分隔。可选防火墙规则仅适用于专用网络本地子网、指定程序、TCP 1080 和 UDP 动态端口。不会改变 Windows 的网络类别。禁止公网监听和代理访问私网目标。不支持 BIND 和 UDP 分片，使用系统 DNS。

桌面数据保存在 %LOCALAPPDATA%\SocksHub，便携版保存在程序旁 Data 目录。为所有用户安装到默认位置时可选 Windows 服务，使用 LocalService 独立数据库，仅安装管理员可管理。卸载默认保留服务数据。升级前退出程序，停服后备份。不要转发已经用过的便携目录。

修改账号会断开该用户的连接。删除账号同时清除流量。日志默认保留七天，上限五万条，界面显示最近一千条。流量按 1024 换算，按本机日期汇总。

## 构建

需要 .NET 10 SDK、PowerShell 7 和 Inno Setup 6.7.3。运行 `dotnet test`、`dotnet run --project src/SocksHub.Desktop`、`pwsh -File scripts/publish.ps1`。发布文件位于 artifacts/release。
