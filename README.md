# NautaConnectPlus for Windows

A small system-tray app that logs in and out of the ETECSA Nauta captive portal
(`secure.etecsa.net:8443`), shows the session time and the remaining account
time, and keeps working when a VPN or system proxy is active.

It is a Windows port of
[NautaConnectPlus for macOS](https://github.com/manuelernestog/nautaconnectplus-macos),
written in C# (WinForms, .NET Framework 4.8). The release is a single ~110 KB
`NautaConnectPlus.exe` with no dependencies: .NET Framework 4.8 ships with
Windows 10 (1903+) and Windows 11.

## Features

- Connect and disconnect from the tray icon (left or right click).
- Session timer in the tooltip and menu; remaining account time on demand.
- The session survives app restarts, so you can always log out later.
- Auto-reconnect with periodic health checks (30 s to 5 min), also triggered on
  wake from sleep and on network changes.
- Disconnect timer: 5 min to 2 hours, or a custom duration.
- VPN and proxy bypass: portal traffic ignores system proxies and is pinned to
  the physical Wi-Fi/Ethernet adapter when a VPN tunnel owns the default route.
- English and Spanish interface.
- Optional start with Windows.
- The password is stored only in Windows Credential Manager.

## Use

1. Run `NautaConnectPlus.exe`. An icon appears in the notification area
   (it may be under the `^` overflow arrow; drag it to the taskbar to pin it).
2. Open **Settings…**, enter your Nauta username (`user@nauta.com.cu`) and password, and save.
3. Click the icon and choose **Connect**.

Icon colors: dimmed = disconnected, solid = connected, amber = working or reconnecting.

## VPN notes

With a VPN running, the app talks to the portal directly through the Wi-Fi or
Ethernet adapter, so you can log in, check time and log out without stopping
the VPN. If the VPN's kill switch refuses that direct connection, the app falls
back to the normal system route. A kill switch that blocks all local traffic
will still prevent reaching the portal; allow local network access in the VPN
client in that case.

## Build

Requires the .NET SDK (6 or later) and the .NET Framework 4.8 targeting pack.

```
dotnet build -c Release
dotnet test
```

Output: `src/NautaConnect.App/bin/Release/net48/NautaConnectPlus.exe`.

`tools/IconGen/make-icon.ps1` regenerates `assets/app.ico` from the glyph drawn in code.

## Layout

| Path | Contents |
| --- | --- |
| `src/NautaConnect.Core` | Portal protocol, HTTP wire codec, direct transport, reconnect policy, storage, strings |
| `src/NautaConnect.App` | Tray icon, menu, settings and dialogs (compiles the core sources into the exe) |
| `tests/NautaConnect.Core.Tests` | xunit tests with anonymized portal fixtures |

## Portal protocol

| Step | Request | Success signal |
| --- | --- | --- |
| Tokens | `GET /` | Hidden inputs `CSRFHW`, `wlanuserip`, `loggerId` |
| Login | `POST //LoginServlet` (form) | Body contains `ATTRIBUTE_UUID=<hex>`; otherwise the portal's `alert(...)` text is shown as is |
| Time left | `POST /EtecsaQueryServlet` with `op=getLeftTime` | `HH:MM:SS` |
| Logout | `GET /LogoutServlet?...&remove=1` | Body contains `SUCCESS` |

TLS certificate validation is never disabled. Settings and the session tokens
live under `HKEY_CURRENT_USER\Software\NautaConnectPlus`; the password does not.

## Differences from the macOS app

- No "show time in menu bar" option: a Windows tray icon cannot show text, so
  the time is in the tooltip and the menu.
- Network changes also trigger a session check (macOS: wake only).
- The stored password is never loaded back into the settings window; leave the
  field empty to keep it.

## License

MIT, same as the upstream project. The glyph comes from the upstream icon.
