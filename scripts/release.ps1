# 发布 SwiftDL Windows 包到 GitHub Release（走 api.github.com，不需要打开网页）。
# 用法：pwsh -File scripts/release.ps1 -Version 0.6.7 -Token ghp_xxx
#   Token 需要 classic PAT 的 repo 权限（或 fine-grained 的 Contents: Read and write）。
param(
    [Parameter(Mandatory = $true)][string]$Token,
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Owner = "bumper168",
    [string]$Repo = "swiftdl",
    [switch]$Draft
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root "dist"
$dir = Join-Path $dist "SwiftDL-$Version-win-x64"
$tag = "v$Version"

$headers = @{
    Authorization          = "Bearer $Token"
    Accept                 = "application/vnd.github+json"
    "X-GitHub-Api-Version" = "2022-11-28"
    "User-Agent"           = "SwiftDL-release-script"
}

$notes = @"
Windows 版修复：状态栏不再卡在「排队中」，死连接也不会再堵住队列。

### 修复
- 慢链接上一直显示「排队中」：任务离开队列后状态已变为「下载中」，但没有立即通知界面；而开始收数据前要先探测链接（等服务器响应头），这段时间没有任何进度上报，界面就一直停在入队时的「排队中」。现在状态一变就立刻刷新列表。
- 探测响应头加了 60 秒上限：以前等响应头没有超时，遇到只握手、不回数据的服务器，任务会无限挂着，同时一直占着所在磁盘的并发名额，之后新加的任务就会真的排队、而且永远排不到。现在超时即按失败退出，把名额让出来。

### 新增
- 「连接中」状态：已经离开队列、但还没收到第一个字节（等响应头 / 取种子元数据）时显示，不再和真正的排队混在一起，补了 8 种语言。
- 状态列文案改走多语言表，切换界面语言时状态列也会跟着变。

### 验证
- `dotnet build` 0 warnings / 0 errors；`dotnet test` 105/105 通过。
- 午夜蓝主题离屏渲染核对：「连接中」与其它状态文案清晰可见。

### 说明
- 只看 Windows 包（`SwiftDL.App.exe`）。0.7.x 是跨平台分支，功能落后于 0.6.x，不要拿它当新版。
- 两个 `.sig` 必须和对应的包一起下载，客户端自动更新会验证签名。
"@

$payload = @{
    tag_name         = $tag
    target_commitish = "main"
    name             = "0.6.7 — 修复状态栏卡在「排队中」"
    body             = $notes
    draft            = [bool]$Draft
    prerelease       = $false
} | ConvertTo-Json -Depth 4

Write-Host "正在创建 Release $tag ..."
$release = Invoke-RestMethod -Uri "https://api.github.com/repos/$Owner/$Repo/releases" `
    -Method Post -Headers $headers -ContentType "application/json; charset=utf-8" `
    -Body ([System.Text.Encoding]::UTF8.GetBytes($payload))
Write-Host "Release 已创建：$($release.html_url)"

$assets = @(
    (Join-Path $dist "SwiftDL-$Version-win-x64.zip"),
    (Join-Path $dir "SwiftDL.App.exe"),
    (Join-Path $dist "SwiftDL-$Version-win-x64.zip.sig"),
    (Join-Path $dir "SwiftDL.App.exe.sig")
)

foreach ($file in $assets) {
    if (-not (Test-Path -LiteralPath $file)) {
        throw "缺少文件：$file"
    }

    $name = Split-Path $file -Leaf
    $sizeMb = [math]::Round((Get-Item -LiteralPath $file).Length / 1MB, 1)
    Write-Host "上传 $name（$sizeMb MB）..."
    $uri = "https://uploads.github.com/repos/$Owner/$Repo/releases/$($release.id)/assets?name=$name"
    $asset = Invoke-RestMethod -Uri $uri -Method Post -Headers $headers `
        -ContentType "application/octet-stream" -InFile $file -TimeoutSec 3600
    Write-Host "  已上传：$($asset.browser_download_url)"
}

Write-Host ""
Write-Host "全部完成：$($release.html_url)"
