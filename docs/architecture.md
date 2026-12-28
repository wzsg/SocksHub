# Components

- Core implements asynchronous SOCKS5 negotiation, authenticated TCP streams, endpoint-pinned UDP associations and cancellation. Hostnames resolve once per request before checking the numeric destination. Integration tests inject a loopback-only destination policy.
- Infrastructure serializes access to SQLite and maintains in-memory daily per-user protocol counters. Dirty records are flushed every five seconds and on shutdown. Abrupt power loss may discard the latest interval.
- Application exposes validated commands and snapshots. Desktop mode talks directly to this layer. Windows service mode uses a local ACL-protected pipe between the WPF client and a LocalService process.
- Desktop contains the WPF shell, native tray menu, live plots, account dialogs and CSV exporters. Charts and navigation are implemented with WPF primitives.
- Service runs independently of the desktop. The Windows installer registers it only if the administrator selects the corresponding task.

Release builds are self-contained x64. The single-process portable layout includes portable.flag. The desktop and service builds use separate runtime folders. The release workflow checks the version tag, tests, packages, verifies checksums, attests artifacts and publishes them.
