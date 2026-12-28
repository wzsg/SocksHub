# SocksHub

[![CI](https://github.com/wzsg/SocksHub/actions/workflows/ci.yml/badge.svg)](https://github.com/wzsg/SocksHub/actions/workflows/ci.yml) · [简体中文](README.zh-CN.md) · [Downloads](https://github.com/wzsg/SocksHub/releases/latest)

A Windows x64 SOCKS5 server with a bilingual WPF dashboard, tray controls, per-user traffic accounting and authenticated TCP CONNECT and UDP ASSOCIATE. Built with C# and .NET 10. MIT licensed.

![Dashboard with synthetic data](docs/dashboard.png)

### First run

1. Install the self-contained setup or extract the portable archive into a writable private folder. Compare the SHA256SUMS file before installing. Builds are unsigned.
2. Open Users → Create user. Choose an ASCII account name. Save the generated password or QR code securely. There is no default account or password recovery.
3. Start the server. In the client choose SOCKS5 at 127.0.0.1 port 1080, enter the account and enable proxy DNS. A browser generally only exercises TCP. UDP needs a SOCKS5 UDP-capable client and a persistent control connection.
4. Exiting stops the desktop server. Closing minimizes to the tray by default. Use Settings to enable startup of the proxy, then choose sign-in startup during installation if desired.

### Access and data

SOCKS5 authentication is unencrypted. Use loopback or a trusted private network only. For LAN use bind a specific private IP and specify approved client IPs or CIDRs separated by commas. Public listeners and private destinations are blocked. The optional installer firewall rules are limited to the private profile, local subnet, selected executable, TCP 1080 and dynamically assigned UDP ports. Do not expose the service via port forwarding. BIND and fragmented UDP are unsupported. System DNS is used.

Desktop data lives under %LOCALAPPDATA%\SocksHub. Portable mode uses Data next to the executable. All-users setup at the default path optionally installs a LocalService host. Its database is separate under the LocalService profile and is retained on uninstall. Only the installing administrator can use its management pipe. Enable proxy startup in Settings for unattended service starts. Close the app before upgrade. Back up data with the server stopped. Never distribute a used portable folder.

Traffic units use 1024. Daily totals use the host clock. Logs retain at most 50,000 entries, 7 days by default, with the most recent 1,000 shown. Deleting a user removes their counters. Changing credentials ends active sessions. See [security](SECURITY.md).

### Development

Windows, .NET SDK 10 and Inno Setup 6.7.3. Run `dotnet test`, `dotnet run --project src/SocksHub.Desktop`, then `pwsh -File scripts/publish.ps1`. Release artifacts are written under artifacts/release. The packaging script verifies the upstream Inno translation by SHA-256. See [architecture](docs/architecture.md).
