# Security policy

Report security issues privately using GitHub's private vulnerability reporting feature when available. Do not include live credentials, QR codes, database files or logs in public reports.

SocksHub is intended for trusted local use. SOCKS5 password negotiation, URI exports, QR codes and clipboard contents are sensitive and unencrypted. The account database stores independent PBKDF2-SHA256 hashes. The app does not provide a TLS tunnel or host-wide access controls. Use a private Windows account and keep the application directory and backups private. A person able to control the Windows session can change the proxy configuration.

The server refuses public interface binds in its configuration API, requires authentication, rejects private or special-use destination addresses after DNS resolution, and restricts UDP replies to recently contacted endpoints. These controls are not a substitute for an egress firewall. Windows service mode uses a local named pipe and a separate database. Do not grant write access to the service directory. No unsigned build should be installed against an antivirus warning.

This release has not received an independent security audit.
