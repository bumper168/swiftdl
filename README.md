# SwiftDL

**A single-file download manager for Windows, Linux and macOS — with browser media sniffing, HLS/DASH merging, BitTorrent, a local REST API, and 8 UI languages.**

一款跨平台（Windows / Linux / macOS）单文件下载器：浏览器媒体嗅探、HLS/DASH 自动合并、BT 磁力、本地 REST API，界面支持 8 种语言。

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
![Platform](https://img.shields.io/badge/Platform-Windows%20%7C%20Linux%20%7C%20macOS-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)

> Function ideas are inspired by [Mister Download Manager](https://github.com/anefzaoui/misterdownloadmanager) (GPL-3.0). SwiftDL is an independent implementation and contains none of its source code.
> 部分功能思路参考 Mister Download Manager（GPL-3.0），代码为独立实现，未包含其任何源码。

---

![SwiftDL main window](docs/screenshot-main.png)

---

## Features / 功能

| | |
|---|---|
| **Multi-threaded HTTP** | Up to **128 connections per task**, idle connections steal the tail of the largest unfinished segment (straggler recovery). |
| **Browser sniffing** | Chrome/Edge extension watches every request and lists `.m3u8 / .mpd / .mp4 / .webm / .mp3 …`, forwarding the real **Cookie / Referer / Origin / UA** so protected streams still work. |
| **HLS / DASH** | Master playlist parsing, quality picking, concurrent segment download, ordered merge into `.ts` or `.mp4` (fMP4 init handled). |
| **Web video (yt-dlp)** | Paste a page URL (YouTube, Bilibili, …), pick a quality, and SwiftDL fetches `yt-dlp` on demand and downloads it (ffmpeg is fetched automatically when audio/video must be merged). |
| **BitTorrent** | `.torrent` and magnet links, public tracker acceleration, optional seeding after completion. |
| **Categories & inspector** | Sidebar categories with live counts, search box, per-task quality/priority, and a per-connection **segment map** window. |
| **Local REST API** | `127.0.0.1:18765` with token auth — any script or tool can queue tasks and query progress. |
| **8 languages** | 简体中文 · English · Русский · Français · Deutsch · العربية (RTL) · Español · Português. |
| **4 themes** | Light · Dark · Midnight · Sand. |
| **Self-update** | Checks GitHub Releases on startup (and every 24 h), verifies the package, then installs it. |

**Deliberately not supported / 明确不支持**: DRM-protected content, cracked clients, live streams without an end tag, and anything that bypasses a provider's own transfer protocol. / DRM 内容、破解客户端、无结束标记的直播流，以及绕过服务商私有传输协议的做法。

---

## Install / 安装

1. Download `SwiftDL-<version>-win-x64.zip` from [Releases](https://github.com/bumper168/swiftdl/releases).
2. Unzip anywhere (it is a single self-contained `SwiftDL.App.exe`, no .NET runtime needed) and run it.
3. SmartScreen may warn because the exe is unsigned — choose **More info → Run anyway**.

Data lives in `%APPDATA%\SwiftDL` (`settings.json`, `endpoint.json`, `swiftdl.db`); downloads are non-destructive.

### Linux / macOS (0.7.0+)

The 0.7.0 line adds a cross-platform Avalonia UI sharing the same download engine. Every release tag is built automatically for Linux and macOS by GitHub Actions.

![SwiftDL on Linux](docs/screenshot-linux.png)

**Linux (x64)**

```bash
tar -xzf SwiftDL-<version>-linux-x64.tar.gz
cd SwiftDL-<version>-linux-x64
chmod +x SwiftDL.Desktop
./SwiftDL.Desktop
```

Ubuntu/Debian runtime libraries if the window does not start: `sudo apt install libx11-6 libxrandr2 libxkbcommon0 libgl1 libfontconfig1`.

**macOS (Apple Silicon / Intel)**

Unzip `SwiftDL-<version>-macos-arm64.zip` (or `-macos-x64`), drag `SwiftDL.app` into Applications. The build is unsigned, so on first launch use right-click → **Open**, or run:

```bash
xattr -dr com.apple.quarantine /Applications/SwiftDL.app
```

**Headless CLI (Linux servers / scripts)**

```bash
./SwiftDL.Desktop --download https://example.com/file.iso --dir /srv/downloads --wait 600
```

Progress is printed to stdout; exit code 0 means the file finished. This is the same engine as the GUI, so multi-connection downloading and resume work identically.

Data lives in `~/.config/SwiftDL` on Linux and `~/Library/Application Support/SwiftDL` on macOS.

**Cross-platform scope**: the desktop UI covers categories, search, add/batch links, pause-resume-cancel, open file/folder, settings (folder, concurrency, connections per task, speed limit, language, theme, update check). Still Windows-only: browser-extension push + local REST API host, yt-dlp video parsing window, tray icon, torrent picker UI, auto-updater.

---

## Browser extension / 浏览器扩展

1. Open `chrome://extensions` (or `edge://extensions`) and enable **Developer mode**.
2. Click **Load unpacked** and select the `extension` folder from the zip.
3. Play a video in the browser — click the extension icon to open the side panel and see captured media. Pick one and press **Send to SwiftDL**.

Pairing is automatic: the extension asks the local client for a token (`POST /api/pair`), and only extension origins are accepted. Browser downloads are also intercepted and handed to SwiftDL.

---

## Local API / 本地接口

All endpoints except `/api/pair` require the header `X-SwiftDL-Token`, printed in the app sidebar ("扩展配对码").

| Method | Path | Body / notes |
|---|---|---|
| GET | `/api/ping` | health check |
| POST | `/api/pair` | extension pairing, returns `{ token }` |
| GET | `/api/tasks` | task list |
| GET | `/api/tasks/{id}` | single task |
| POST | `/api/tasks/{id}/pause` \| `/resume` \| `/cancel` | — |
| POST | `/api/tasks/{id}/priority` | `{"priority":1}` (1 high … 5 low) |
| POST | `/api/download` | `{"url","fileName","headers","autoStart","priority","connectionLimit"}` |
| POST | `/api/torrent` | torrent file / magnet |

Example:

```powershell
$token = (Get-Content "$env:APPDATA\SwiftDL\endpoint.json" -Raw | ConvertFrom-Json).Token
Invoke-RestMethod -Method Post -Uri http://127.0.0.1:18765/api/download `
  -Headers @{ "X-SwiftDL-Token" = $token } -ContentType application/json `
  -Body '{"url":"https://example.com/big.iso","autoStart":true}'
```

---

## Build / 构建

Requires .NET 10 SDK on Windows.

```powershell
dotnet build SwiftDL.slnx -c Release
dotnet test  tests\SwiftDL.Core.Tests\SwiftDL.Core.Tests.csproj -c Release

# single-file publish
dotnet publish src\SwiftDL.App\SwiftDL.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o dist\SwiftDL-win-x64
```

Layout: `src/SwiftDL.Core` (engine: HTTP ranges, HLS/DASH, torrent, updater, yt-dlp), `src/SwiftDL.App` (WPF UI, tray, local API), `tests/SwiftDL.Core.Tests` (61 tests), `extension` (Chrome/Edge MV3).

---

## FAQ / 常见问题

- **Why is it slower than the official client on Baidu Netdisk?** Baidu throttles per account and its official client uses a private protocol. Multi-connection range requests cannot bypass that; no downloader can without patching the client.
- **Does it support YouTube?** Yes, through the yt-dlp path (first use downloads `yt-dlp.exe`, merging downloads `ffmpeg`). DRM sites are not supported.
- **ffmpeg download is slow or blocked.** Unpack `ffmpeg.exe` from any FFmpeg build into `%APPDATA%\SwiftDL\tools\`; SwiftDL reuses it. `yt-dlp.exe` can be placed there the same way.
- **Where are settings stored?** `%APPDATA%\SwiftDL\settings.json`.

---

## Privacy / 隐私

No telemetry. The only outbound request made by the app itself is to the GitHub Releases API for update checks (can be disabled in Settings), plus the URLs you ask it to download.

## License / 许可

MIT — see [LICENSE](LICENSE).
