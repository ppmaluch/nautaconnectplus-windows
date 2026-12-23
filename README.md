# NautaConnectPlus for Windows

A small system-tray app that logs in and out of the ETECSA Nauta captive portal
(`secure.etecsa.net:8443`), shows the session time and the remaining account
time, and keeps working when a VPN or system proxy is active.

> **Fork notice.** This project is a Windows fork of
> [manuelernestog/nautaconnectplus-macos](https://github.com/manuelernestog/nautaconnectplus-macos)
> (NautaConnectPlus for macOS), which is itself a fork of
> [albertolicea00/nautaconnect-macos](https://github.com/albertolicea00/nautaconnect-macos).
> The portal protocol, the feature set, the interface strings, the test fixtures and the icon
> come from the macOS project. The code was rewritten in C# for Windows, so this repository
> does not share git history with it and is not a GitHub fork in the technical sense.
> All credit for the original design goes to the upstream authors.

Written in C# (WinForms, .NET Framework 4.8). The app is a single ~150 KB
`NautaConnectPlus.exe` with no dependencies, available with or without an installer: .NET Framework 4.8 ships with
Windows 10 (1903+) and Windows 11.

This is an unofficial tool. It is not affiliated with or endorsed by ETECSA.

## Status

Confirmed against the real portal: login, remaining time, logout, and reaching the
portal while a VPN tunnel is active. Not yet confirmed live: restoring the session
after restarting the app, and auto-reconnect (both are covered by the ported logic
and unit tests of the policy, not by a live run).

## Features

- A flyout above the tray icon with the session clock, the remaining account time,
  and one button to connect or disconnect. It follows the Windows light or dark theme.
- Session timer also in the tooltip and the right-click menu.
- The session survives app restarts, so you can always log out later.
- Auto-reconnect with periodic health checks (30 s to 5 min), also triggered on
  wake from sleep and on network changes.
- Disconnect timer: 5 min to 2 hours, or a custom duration.
- VPN and proxy bypass: portal traffic ignores system proxies and is pinned to
  the physical Wi-Fi/Ethernet adapter when a VPN tunnel owns the default route.
- English and Spanish interface.
- Optional start with Windows.
- Several Nauta accounts: save them once, then pick the one to connect with from the
  flyout, the menu or Settings.
- Passwords are stored only in Windows Credential Manager.

## Install

Download one of these from the Releases page, or [build](#build) them yourself:

- `NautaConnectPlus-Setup.exe`: installs for your user only, without admin rights, in
  `%LOCALAPPDATA%\Programs\NautaConnectPlus`, and adds a Start menu shortcut. Run a newer
  one to upgrade; your accounts and settings are kept.
- `NautaConnectPlus.exe`: portable. Put it in any folder and run it.

Quit the app before you upgrade or uninstall it.

- Requires Windows 10 version 1903 or later, or Windows 11.
- The files are not code-signed, so Windows SmartScreen may warn the first time;
  choose **More info**, then **Run anyway**.

## Use

1. Run `NautaConnectPlus.exe`. An icon appears in the notification area
   (it may be under the `^` overflow arrow; drag it to the taskbar to pin it).
2. Open **Settings…**, choose **Add account**, and enter your Nauta username
   (`user@nauta.com.cu`) and password. Add as many accounts as you need; the selected
   one is used to connect. Accounts are saved at once, without **Save**.
3. Click the icon and choose **Connect**. While disconnected, the account name in the
   flyout opens the list of saved accounts to switch between them.

Left click opens the flyout; right click opens a menu with the same actions.

Icon colors: dimmed = disconnected, solid = connected, amber = working or reconnecting.

If you are already logged in through the browser, log out there first; the portal
rejects a second login for the same account.

## Privacy and data

- The app talks only to `secure.etecsa.net:8443`. No telemetry, no update checks, no other hosts.
- Passwords: Windows Credential Manager, one entry `NautaConnectPlus:<username>` per saved
  account, encrypted by Windows for your user. Removing an account in Settings deletes its entry.
- Account names (no passwords) are kept with the settings.
- Settings and the tokens of the current session: `HKEY_CURRENT_USER\Software\NautaConnectPlus`.
- Start with Windows: value `NautaConnectPlus` under
  `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`.

To uninstall, exit the app and remove it from Windows **Settings > Apps**; this also removes
its **Start with Windows** entry. For the portable exe, disable **Start with Windows** in
Settings, exit the app and delete the file.

Both ways keep your saved accounts, passwords and settings. To leave no traces, remove the
accounts in the app's Settings before uninstalling, then delete the
`HKEY_CURRENT_USER\Software\NautaConnectPlus` registry key.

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

To build the installer, install [Inno Setup 6](https://jrsoftware.org/isinfo.php) and, after
the Release build, run:

```
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\NautaConnectPlus.iss
```

Output: `dist/NautaConnectPlus-Setup.exe`.

`tools/IconGen/make-icon.ps1` regenerates `assets/app.ico` from the glyph drawn in code.

## Releases

GitHub Actions (`.github/workflows/build.yml`) builds and tests every pull request to
`main` and attaches the exe and the installer to the workflow run. When a pull request is merged, the
same workflow publishes a release with both files. Versions are
`<major>.<minor>` from the project file plus the workflow run number. Changes that only
touch documentation or the workflow itself do not create a release.

## Layout

| Path | Contents |
| --- | --- |
| `src/NautaConnect.Core` | Portal protocol, HTTP wire codec, direct transport, reconnect policy, storage, strings |
| `src/NautaConnect.App` | Tray icon, menu, settings and dialogs (compiles the core sources into the exe) |
| `installer` | Inno Setup script for the installer |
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
  the time is in the flyout, the tooltip and the menu.
- Network changes also trigger a session check (macOS: wake only).
- The stored password is never loaded back into the settings window; leave the
  field empty to keep it.

## Contributing

Issues and pull requests are welcome. Code, comments and commits are in English;
interface strings must be added in both English and Spanish (`L10n.cs`, a test
enforces it). Never commit real credentials or unredacted portal captures.

Improvements to the portal protocol itself are best shared with the upstream
macOS project too, so both stay in step.

## License

MIT, the same license as the upstream project; see [LICENSE](LICENSE).
