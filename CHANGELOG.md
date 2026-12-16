# Changelog

## 0.6.8 (未发布)

**更新检查现在按系统和 CPU 架构挑包，Windows 客户端不会再被塞一个 macOS/Linux 的包。**

### Fixed
- **跨平台混发时选错更新包**：`UpdateChecker.SelectAsset` 以前只按「有 setup.exe 就先用，否则拿第一个 zip」的规则抓资产，遇到同一个 Release 里同时有 Windows / macOS / Linux 包的版本（比如 0.7.0），Windows 客户端会把 macOS 的 zip 当更新包下载，接着验签或解压必然失败。现在先按当前系统和架构过滤：文件名里明确写了别的系统（`macos` / `osx` / `darwin` / `linux`，mac/Linux 上反过来排除 `windows` / `win-`）或别的架构（`arm64` / `aarch64` 与 `x64` / `x86_64` 互斥）的资产直接跳过；`.sig` 也不会被当成安装包；没写平台标识的老资产照旧可用。
- 新增 3 个单元测试：跨平台混发只挑本平台、只有别的平台时返回 null、签名文件不参与选择。

### 说明
- 这一版只有代码和测试，**没有重新打包发布**；下一次发版时生效。

## 0.6.7 (2026-12-16)

**Windows: the status column no longer sticks on "排队中" while the app is busy connecting, and a dead connection can't block the queue forever.**

### Fixed
- **慢链接上一直显示「排队中」**：任务其实早就离开队列去连服务器了，但 `DownloadManager.RunTaskAsync` 把状态改成 `Downloading` 之后没有立即通知界面；而真正开始接收数据前还要先探测 URL（等服务器响应头），这段期间没有任何进度回调，界面就一直停在入队时的「排队中」。现在状态一变就立刻通知，列表马上刷新。
- **探测响应头加了 60 秒上限**：以前等响应头没有超时，遇到只握手、不返回数据的服务器，任务会无限挂着，同时一直占着所在磁盘的并发名额，之后新加的任务就会真的排队而且永远排不到。现在超时即按失败退出，把名额让出来。

### Added
- **新增「连接中」状态**：已经离开队列、但还没收到第一个字节（等响应头 / 取种子元数据）时显示「连接中」，不再和真正的排队混在一起；同步补了 8 种语言的文案。
- 开发自检开关 `--render-main=<png>`：离屏渲染主窗口，改完界面配色或状态文案可以直接出图核对。

### Changed
- 状态列文案改走 `L10n`，切界面语言时状态列也会跟着变（以前固定中文）。

### Verified
- `dotnet build` 0 warnings / 0 errors；`dotnet test` 105/105 pass。
- 午夜蓝主题离屏渲染核对：「连接中」与其它状态文案清晰可见。

## 0.6.6 (2026-12-13)

**Windows: downloads now queue per physical disk, and the app reports its own version correctly.**

### Added
- **按物理磁盘限流（`Core/Scheduling/VolumeGate.cs`）**：以前只限制全局并发数，同一块盘上的多个任务照抢不误。现在用 `IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS` 把盘符映射到**物理磁盘号**（C/D/E/F 是同一块 SSD 时算一块盘），再用 `StorageDeviceSeekPenaltyProperty` 判断是否机械盘：机械盘 / U 盘 / 网络盘 → 同盘同时只跑 1 个任务；固态盘 → 不限流。识别失败一律按「不限」处理，不会因为查不到就限制用户。
- **队列不会再被一块盘堵死**：`TakeNext()` 会跳过已排满的磁盘，先挑别的盘上的任务；队列里还有任务但盘都排满时，调度器让出全局名额等 200ms 再试，而不是空转。
- 新增 8 个 `VolumeGate` 单元测试（同卷轮流、跨盘符共用物理盘额度、识别失败回退、非法路径不抛异常等）。

### Fixed
- **程序自报版本号永远是 0.6.4**：`CurrentVersion` 读的是 `AssemblyVersion`，而 csproj 把它写死成 `0.6.4.0`，`publish.ps1` 的 `-p:Version=` 覆盖不到。后果是发了新版之后程序仍认为自己在旧版本上，会无限提示更新。现在 `AssemblyVersion` / `FileVersion` 都从 `$(Version)` 派生，发布时只改一处即可。

### Verified
- `dotnet build` 0 warnings / 0 errors；`dotnet test` 105/105 pass。
- 本机实测：C/D/E/F 四个盘符均映射到物理盘 #0，`IncursSeekPenalty=false`（正确识别为固态盘，因此不触发限流）。

## 0.6.5 (2026-12-13)

**Windows: update packages are now signature-checked before running, and the task list refreshes in one batch.**

### Added
- **更新包签名校验（`Core/Updates/UpdateTrust.cs`）**：发布脚本用本机 ECDSA P-256 私钥对安装包的 SHA-256 摘要签名，产出 `<包名>.sig`；客户端内嵌公钥，下载后验签，取不到签名或验不过一律删文件并拒绝执行。这样即使 Release 被换成别的 exe，没有私钥也签不出能通过的包。
- **下载地址白名单**：更新包只接受 `https` 且主机为 `github.com` / `objects.githubusercontent.com` / `release-assets.githubusercontent.com` 等 GitHub 发布域名，防止被引到第三方主机。
- **文件名消毒**：Release 资产名先经 `SafeFileName` 去掉目录与非法字符，避免 `..\..\` 这类名字把文件写到程序目录之外。

### Changed
- **任务列表合并刷新**：进度事件原来每来一次就 `Dispatcher.InvokeAsync` 进 UI 线程整行重绑再全表重算统计；现在改为登记 + 80ms 定时泵，一批刷一次。多任务高并发时滚动明显更跟手。

### Verified
- 签名链路实测：原文件验签 `True`，改动一个字节后 `False`。
- `dotnet test`：79 → 103 通过（新增 `UpdateTrustTests`）。

## 0.6.4 (2026-12-07)

**Windows (WPF): settings window is readable in Dark and Midnight again.**

### Fixed
- **深色 / 午夜蓝下设置页的复选框文字是黑的**：`CheckBox` 默认模板的文字取系统黑色（不跟随窗口前景），在深色底上等于看不见——「启动时自动恢复上次未完成的任务」「BT 公共 Tracker 加速」「下载安装包时提醒捆绑软件风险」等整行都是暗的。现在全局重绘 `CheckBox`：文字用主题 `TextPrimary`，勾选框用 `ControlBg`/`ControlBorder`，选中时填充强调色并画主题色对勾，悬停高亮，禁用半透明。同样的问题也存在于 `DownloadConfirmWindow` 与 `LinkGrabberWindow`，一并修好。
- **次要说明文字太暗**：深色主题 `TextMuted` `#8B94A8 → #A9B3C7`，午夜蓝 `#7E8CA8 → #A3B0CC`，`0 表示不限速…`、`示例：http://127.0.0.1:7890…`、底部说明这类灰字现在能看清，但仍弱于正文。
- **「打开所在文件夹」再补一层兜底**：路径先去掉首尾空格与引号，相对路径补成绝对路径再判断，避免 `explorer.exe` 把相对路径解析到「文档」；工具栏的「打开文件夹」也改走同一套逻辑，不再可能悄悄跳到别处。

### Verified
- `dotnet build SwiftDL.slnx -c Release` — 0 warnings, 0 errors；`dotnet test` 79/79 pass。
- 离屏渲染 `SettingsWindow`：Dark 与 Midnight 两套主题下复选框标签最亮像素均为 `rgb(233,236,243)` / `rgb(230,236,250)`（= `TextPrimary`），说明文字为 `TextMuted` 提亮后的值，正文/说明/复选框/下拉框全部可读。

### Notes
- Windows only; the Avalonia build (`SwiftDL.Desktop`, 0.7.x) does not have this yet.

## 0.6.3 (2026-12-07)

**Windows (WPF): bundled-software warning for installer downloads.**

### Added
- **Pre-download check (`InstallerAdvisor.AnalyzeUrl`)**: the URL host is matched against a built-in list of 26 third-party download portals (华军软件园, 太平洋下载中心, ZOL, 天空下载, 下载吧, 非凡软件站, 2345, Softonic, Download.com, CNET, FileHippo, Softpedia, Uptodown, MajorGeeks, FileHorse …). A hit raises a `Warning`/`ThirdPartyPortal` report and `开始下载` asks for confirmation (default button is **否**) before anything is queued.
- **Post-download check (`InstallerAdvisor.AnalyzeFile`)**: after the file lands it is inspected — `LooksLikeInstaller` (exe/msi/zip), Authenticode presence from the PE certificate table, `FileVersionInfo` company/product name, a 64 MB scan in both UTF-16LE and UTF-8 for 20 groups of known bundled-software names (2345 series, hao123, 360, 金山/猎豹, 驱动精灵/驱动人生, 百度, 腾讯管家/QQ 浏览器, 搜狗, 爱奇艺, 优酷, 搜狐视频, 暴风, 迅雷, 快压/好压, WPS, 中华万年历, Ask Toolbar, McAfee, Norton …) with the file's own brand excluded, and for zip archives the number of inner installers (≥2 → `MultipleInstallers`).
- **Merge + escalation (`InstallerAdvisor.Merge`)**: evidence is unioned, level is the maximum; "portal + unsigned" upgrades to `Danger` (`UnsignedFromPortal`), a bundled-name hit is always `Danger`, several installers at least `Warning`. `DownloadManager` runs it again when the task completes and raises `InstallerRiskDetected` once per task; the window then offers to open the containing folder.
- **UI**: a new 64 px `安全` column between `状态` and `操作` (green 安全 / grey 提示 / orange 风险 / red 危险, tooltip lists the evidence), a settings switch `下载安装包时提醒捆绑软件风险` (`AppSettings.WarnBundledSoftware`, default on), and 22 new `risk_*` localization keys in all 8 languages.

### Fixed
- **「打开所在文件夹」跳到了「文档」**：`explorer.exe /select,` 遇到不存在的路径时会退回系统默认文件夹，看起来像是打开了错误位置。现在先判断路径：文件在就选中文件，文件没了但目录还在就打开目录，两者都不存在则明确提示「文件已经不在了」，不再默默跳到别处。
- **深色 / 午夜蓝主题下设置页下拉框文字看不见**：默认 `ComboBox` 模板的下拉弹层用系统白色背景，而选项文字继承了窗口的浅色前景，展开后就是白底白字。现在下拉框按主题重绘（深色底 + 主题文字 + 悬停/选中高亮），浅色主题不受影响。

### Verified
- `dotnet build SwiftDL.slnx -c Release` — 0 warnings, 0 errors; `dotnet test` 79/79 pass (9 new `InstallerAdvisorTests`).
- Live UI run: a `onlinedown.net` link pops the pre-download warning, accepting it shows `风险` in the `安全` column; the settings switch renders checked; the settings file keeps the value.
- Settings window rendered offscreen under the Dark theme: every label, checkbox and both combo boxes now read as light text on the dark background.

### Notes
- Windows only; the Avalonia build (`SwiftDL.Desktop`, 0.7.x) does not have this yet.

## 0.6.2 (2026-12-04)

**Windows (WPF): the task list renders every column again.**

### Fixed
- The task-row style replaced the `ListViewItem` template with a plain `ContentPresenter`, which bypassed `GridView` cell rendering: every row showed only `SwiftDL.App.TaskItemViewModel` and the icon, file name, progress bar, speed, remaining time, connections, priority, status pill and action buttons were all blank. The template now uses `GridViewRowPresenter` bound to `GridView.ColumnCollection`, so the columns render again.

### Added
- The current version (`v0.6.2`) is shown next to the `SwiftDL` brand name in the header, read from the assembly's informational version so it always matches the build.

### Verified
- Built and launched on Windows; screenshot shows icons, file names (`opencv_contrib_python-4.10.0…`, `paddlepaddle-3.3.1…`, `1.pdf`…), progress bars with `100.0%`, status pills and Open / Resume / Cancel buttons for the 7 restored tasks.

## 0.7.0 (2026-11-27)

**Cross-platform desktop app: Linux and macOS (Apple Silicon + Intel).**

### Added
- **`SwiftDL.Desktop`**: Avalonia 11 UI that reuses the whole Core engine (multi-connection HTTP, resume, HLS/DASH, BT). Main window with brand header, live total speed, search, category sidebar (all / downloading / queue / completed / problems), add bar + batch dialog, task rows with progress / speed / status / pause-resume / cancel / open, settings dialog (save folder, concurrency, connections per task, speed limit, language, theme, update check).
- **Headless CLI**: `SwiftDL.Desktop --download <url> [--dir <folder>] [--wait <seconds>]` prints progress and exits 0 when the file is complete — for Linux servers and scripts.
- **Localization moved into Core** (`SwiftDL.Core.Localization.L10n`), so every platform shares the 8-language table; the WPF app now forwards to it. 17 new keys for the cross-platform window.
- **GitHub Actions** (`.github/workflows/build.yml`): every `v*` tag builds `SwiftDL-<version>-linux-x64.tar.gz` and `SwiftDL-<version>-macos-arm64 / -macos-x64.zip` (`.app` bundle with Info.plist) and attaches them to the Release with SHA-256 files. macOS failures do not block the Linux asset.

### Verified
- Linux: published `linux-x64` single-file binary, rendered the UI under Xvfb (screenshot reviewed) and completed a real HTTPS download via the CLI on a Linux host (`done /tmp/dl-test/download (577 bytes)`).
- Windows: the same Avalonia build launches and renders the full window (PrintWindow screenshot reviewed).

### Notes
- Windows keeps the WPF build (0.6.1); the cross-platform UI is the base for the 0.7.x line.
- macOS builds are unsigned (no Apple Developer account); README explains the quarantine workaround.
- Not yet ported to the cross-platform UI: extension push + local REST API host, yt-dlp window, tray, torrent picker, auto-updater.

## 0.6.1 (2026-11-27)

**Update check survives GitHub API rate limits.**

### Fixed
- When `api.github.com` answers 403 (anonymous quota, 60 requests/hour per IP — common behind shared/NAT networks), the update check now falls back to the public `releases/latest` web page: it reads the tag from the redirect and the asset links from the HTML, then applies the same version comparison and asset selection.
- Network errors on the API request take the same fallback path instead of silently reporting "up to date".

### Verified
- `dotnet test` 65/65 (4 new HTML-fallback cases: parsing, deduplication, URL-encoded names, empty pages).

## 0.6.0 (2026-11-27)

**Open-source release. New brand icon and self-update.**

### Added
- **App icon**: gradient rounded-square download glyph, multi-size `.ico` (16–256 px), used by the exe, main window, tray and installer.
- **Web video (yt-dlp)**: new "视频链接…" window — paste a page URL, analyze formats, pick a quality, download. `yt-dlp.exe` and (when merging audio/video) `ffmpeg.exe` are fetched on demand into `%APPDATA%\SwiftDL\tools`, never bundled.
- **Self-update**: checks `github.com/bumper168/swiftdl` Releases 12 s after startup and every 24 h; dialog with release notes and *Update now / Remind me later / Skip this version*; downloads the installer if present, otherwise the portable zip, checks the size, then replaces files after the process exits and restarts.
- Settings: "check for updates on startup" toggle + "check now" button; privacy note.
- Repo materials: README (bilingual), MIT LICENSE, .gitignore, CHANGELOG, icon build script, version-comparison tests.

### Fixed
- `ApplySettings` now persists `UpdateCheckEnabled` / `SkippedVersion` too.
- Per-task save-path changes no longer reset language/update settings.

### Verified
- `dotnet build` 0 warnings / 0 errors; `dotnet test` 61/61.
- yt-dlp path exercised against a real Bilibili page (15 formats, 1080p listed).

## 0.5.0 (2026-11-27)

### Added
- **8 UI languages**: 简体中文 / English / Русский / Français / Deutsch / العربية (RTL) / Español / Português, switchable at runtime.
- **4 themes**: Light / Dark / Midnight / Sand.
- **UI rewrite**: brand header with search and live speed, 186 px category sidebar with counts, task cards with type icons, status pills and inline actions, themed rounded controls.
- **Per-connection segment map** (`DownloadInspectorWindow`), backing store `SegmentMonitor`.
- **Batch link window** (`LinkGrabberWindow`): multi-line paste, validation, dedupe.
- **Per-task connection limit** (right-click, 128 max) persisted in SQLite.
- **Idle connection stealing** (`TryStealForIdle`): finished connections split the tail of the largest remaining segment.

### Fixed
- `ApplySettings` also copies Theme / Language / ProxyUrl / TrackerAcceleration / ShutdownWhenDone (previously silently dropped).
- CS0104 conflicts from `UseWindowsForms` implicit usings resolved per-project.
- Schema migration now adds missing columns via `PRAGMA table_info`.

## 0.3.2 (2026-11-2x)

### Added
- Queue priority (1/3/5), dark theme, shutdown-when-done, HTTP/HTTPS proxy, speed limiter recalculation every 100 ms, slow-connection splitting threshold 0.7, 128 KB read blocks, HTTP/2 negotiation.

### Fixed
- Same-name overwrite, file-name sanitising (device names, trailing dots/spaces, over-long names), Host header validation (HTTP 403 on forged `Host:`), atomic `DownloadSegment.End`, BT seeding stopped before exit.

## 0.3.0

- First public baseline: multi-threaded HTTP range downloader, resume, torrent/magnet, `.torrent` shell integration, browser extension handoff, local REST API, tray with background downloads.
