<p align="center"><img src="docs/icon.png" width="96" alt=""></p>
<h1 align="center">NetDeck</h1>
<p align="center"><b>The devices on your network, watched from the tray.</b></p>
<p align="center">
  <a href="https://github.com/athathin/NetDeck/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/athathin/NetDeck?label=release&color=7C5CFF"></a>
  <img alt="Windows 10 and 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-2B2F3A">
  <a href="LICENSE"><img alt="License" src="https://img.shields.io/github/license/athathin/NetDeck?color=2B2F3A"></a>
</p>
<p align="center">
  <a href="https://github.com/athathin/NetDeck/releases/latest/download/NetDeck-win-x64.exe"><b>Download NetDeck</b></a> ·
  <a href="https://github.com/athathin/NetDeck/releases">All releases</a> ·
  <a href="#build-from-source">Build from source</a> ·
  <a href="https://github.com/athathin/AppDeck#the-deck-apps">The Deck apps</a>
</p>

![NetDeck](docs/screenshots/devices.png)

NetDeck shows everything on your network (names, makers, kinds, whether they are online and how fast they answer) and keeps watching it from the tray: a card when a device never seen before joins, alerts when a chosen one comes or goes, the health of your Wi-Fi and router, and the tools you reach for when something is off. It only ever talks to devices on your own network (and to GitHub, to look for its own updates).

## Show, Don't Tell

| Feature | Preview |
| :-- | :-- |
| **Devices**<br>Everything on the network with its name, maker and kind, online or not, and its ping. Click a device's services to open them: its web page, Remote Desktop, shared folders, SSH, FTP. | <a href="docs/screenshots/devices.png"><img src="docs/screenshots/devices.png" width="460" alt="Devices"></a> |
| **Health**<br>Wi-Fi signal, link speed and channel, and how the router answers (time, lost pings, jitter), every minute, with charts from 6 hours to 7 days and a plain verdict. | <a href="docs/screenshots/health.png"><img src="docs/screenshots/health.png" width="460" alt="Health"></a> |
| **Tools**<br>Wake-on-LAN (one computer or a saved group), continuous ping, traceroute, port scan, name lookup, subnet calculator and this PC's network details. | <a href="docs/screenshots/tools.png"><img src="docs/screenshots/tools.png" width="460" alt="Tools"></a> |
| **Settings and updates**<br>How often to scan, which alerts to show, how long to keep history, and the Updates card: install new versions by themselves, check now, release notes. | <a href="docs/screenshots/settings.png"><img src="docs/screenshots/settings.png" width="460" alt="Settings and updates"></a> |

## Everything it does

- **Devices**: name, address, MAC, maker and kind (phone, TV, printer, ...), online or not, ping time; its services open with a click (web page, Remote Desktop, shared folders, SSH, FTP).
- **Watching**: a scan every few minutes from the tray, and a card when a device never seen before joins.
- **UPnP names and models**: TVs, speakers, printers, routers and NAS boxes say what they are.
- **Favorites and names**: your own names and kinds; favorites stay on top and are checked every minute.
- **Alerts** when a chosen device comes online or goes offline, and **security warnings** (the router's MAC changing, a known device offering a new service, another device taking this PC's address).
- **People**: say whose phone is whose and see who's home and since when; a card when someone arrives or leaves.
- **History**: each device's last 24 hours and 7 days, a **Week** page (devices seen and new, time online, busiest hours), CSV export, and a Monday-morning summary.
- **Health**: Wi-Fi signal, link speed and channel, router answer time, lost pings and jitter, with charts and the Wi-Fi networks around (with channel advice).
- **Tools**: wake-on-LAN, ping, traceroute, port scan, name lookup, subnet calculator.
- **Tags and icons**, each network (home Wi-Fi, a phone's hotspot) with its own devices, and **Ctrl+Alt+I** to open NetDeck from any app.

## Downloads

- [**NetDeck-win-x64.exe**](https://github.com/athathin/NetDeck/releases/latest/download/NetDeck-win-x64.exe): the latest version for 64-bit Windows 10 and 11.
  One file, nothing to install first (.NET is built in). Put it in a folder of its own and start it.
- [All releases and their notes](https://github.com/athathin/NetDeck/releases).
- Windows may say it "protected your PC" the first time, because the file isn't signed: choose **More info › Run anyway**.

## Updates

NetDeck keeps itself up to date from this page's releases (**Settings › System**, on by default): when it starts, and once a day while it waits in the tray, it installs the latest release. A new version that fails to start is swapped back for the one before. After an update the **release notes** show what changed, once (*Don't show again* turns that off; Settings shows them any time). [Report a bug, request a feature, or share a thought](https://github.com/athathin/NetDeck/issues/new/choose).

## Build from source

With the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```powershell
git clone https://github.com/athathin/NetDeck
cd NetDeck
dotnet publish NetDeck/NetDeck.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o out
```

Releases are built and signed on the developer's PC. The app only installs an update with that signature (`<file>.sig`, checked in `Signing.cs`), whoever put it on GitHub.

## The Deck apps

NetDeck is one of the Deck apps: small Windows (and Android) apps that work offline, in the same look. [AppDeck](https://github.com/athathin/AppDeck) installs and updates all of them.

| | App | What it's for |
| :-: | :-- | :-- |
| <img src="https://raw.githubusercontent.com/athathin/AppDeck/main/docs/icon.png" width="32" alt=""> | [AppDeck](https://github.com/athathin/AppDeck) | One place for all the Deck apps: open, install, update and remove them, PC and phone. |
| <img src="https://raw.githubusercontent.com/athathin/BarDeck/main/docs/icon.png" width="32" alt=""> | [BarDeck](https://github.com/athathin/BarDeck) | A floating bar in place of the Windows 11 taskbar, with its own Start, search, Alt+Tab and quick settings. |
| <img src="https://raw.githubusercontent.com/athathin/ChatDeck/main/docs/icon.png" width="32" alt=""> | [ChatDeck](https://github.com/athathin/ChatDeck) | Offline AI chat on your own PC (Ollama), with a Code mode and a memory. |
| <img src="https://raw.githubusercontent.com/athathin/CleanDeck/main/docs/icon.png" width="32" alt=""> | [CleanDeck](https://github.com/athathin/CleanDeck) | Uninstaller that also removes the leftovers, with a backup of everything it removes. |
| <img src="https://raw.githubusercontent.com/athathin/DiskDeck/main/docs/icon.png" width="32" alt=""> | [DiskDeck](https://github.com/athathin/DiskDeck) | Shows what fills your drives as a map of blocks, with clean-up and duplicates. |
| <img src="https://raw.githubusercontent.com/athathin/FileDeck/main/docs/icon.png" width="32" alt=""> | [FileDeck](https://github.com/athathin/FileDeck) | File manager with tabs, two folders side by side, instant search, previews and fast copying. |
| <img src="https://raw.githubusercontent.com/athathin/GameDeck/main/GameDeck/Assets/icon.png" width="32" alt=""> | [GameDeck](https://github.com/athathin/GameDeck) · [for Android](https://github.com/athathin/GameDeck-Android) | Every PC game launcher in one library, with a controller-driven Big Picture mode. |
| <img src="https://raw.githubusercontent.com/athathin/MusicDeck/main/docs/icon.png" width="32" alt=""> | [MusicDeck](https://github.com/athathin/MusicDeck) · [for Android](https://github.com/athathin/MusicDeck-Android) | Music player for your own files, plus streaming from YouTube, SoundCloud and Bandcamp. |
| <img src="https://raw.githubusercontent.com/athathin/NetDeck/main/docs/icon.png" width="32" alt=""> | **NetDeck** | The devices on your network, watched from the tray, with alerts, health and tools. |
| <img src="https://raw.githubusercontent.com/athathin/PackDeck/main/docs/icon.png" width="32" alt=""> | [PackDeck](https://github.com/athathin/PackDeck) | Archive tool on 7-Zip: open, extract and create .zip, .7z, .rar and more from the right-click menu. |
| <img src="https://raw.githubusercontent.com/athathin/PlanDeck/main/docs/icon.png" width="32" alt=""> | [PlanDeck](https://github.com/athathin/PlanDeck) · [for Android](https://github.com/athathin/PlanDeck-Android) | Notes, tasks, calendar and reminders, with desktop sticky notes and a phone app. |
| <img src="https://raw.githubusercontent.com/athathin/SenseDeck/main/docs/icon.png" width="32" alt=""> | [SenseDeck](https://github.com/athathin/SenseDeck) | Hardware monitor: temperatures, loads, fans, battery and drive health, with history and alerts. |
| <img src="https://raw.githubusercontent.com/athathin/SpecDeck/main/docs/icon.png" width="32" alt=""> | [SpecDeck](https://github.com/athathin/SpecDeck) | Everything that's in your PC, part by part, with upgrade advice and reports that are safe to share. |
| <img src="https://raw.githubusercontent.com/athathin/SyncDeck/main/docs/icon.png" width="32" alt=""> | [SyncDeck](https://github.com/athathin/SyncDeck) · [for Android](https://github.com/athathin/SyncDeck-Android) | Keeps folders in step between your PC and phone over Wi-Fi, plus phone notifications and calls on the PC. |
| <img src="https://raw.githubusercontent.com/athathin/TapDeck/main/docs/icon.png" width="32" alt=""> | [TapDeck](https://github.com/athathin/TapDeck) · [for Android](https://github.com/athathin/TapDeck-Android) | Turns your phone into a button panel for your PC: programs, games, keys and more, one tap each. |
| <img src="https://raw.githubusercontent.com/athathin/TidyDeck/main/docs/icon.png" width="32" alt=""> | [TidyDeck](https://github.com/athathin/TidyDeck) | Boxes on your desktop that keep its files and shortcuts in order. |

## License

[MIT](LICENSE). Copyright (c) 2026 athathin.
