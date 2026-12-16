# 发布 SwiftDL：自包含单文件 win-x64，附带浏览器扩展，并输出 SHA256。
# 用法：pwsh -File scripts/publish.ps1 -Version 0.6.0
param(
    [string]$Version = "0.6.0"
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root "dist"
$out = Join-Path $dist "SwiftDL-$Version-win-x64"
$zip = Join-Path $dist "SwiftDL-$Version-win-x64.zip"

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue)?.Source
if (-not $dotnet) {
    $dotnet = "C:\Program Files\dotnet\dotnet.exe"
}

Get-Process -Name "SwiftDL.App" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1

if (Test-Path $out) {
    Remove-Item $out -Recurse -Force
}

New-Item -ItemType Directory -Force $dist | Out-Null

& $dotnet publish (Join-Path $root "src\SwiftDL.App\SwiftDL.App.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:PublishTrimmed=false `
    -p:Version=$Version `
    -o $out --nologo -v q

Get-ChildItem $out -Filter *.pdb | Remove-Item -Force
Copy-Item (Join-Path $root "extension") (Join-Path $out "extension") -Recurse -Force

if (Test-Path $zip) {
    Remove-Item $zip -Force
}

Compress-Archive -Path $out -DestinationPath $zip

$zipHash = (Get-FileHash $zip -Algorithm SHA256).Hash
$exeHash = (Get-FileHash (Join-Path $out "SwiftDL.App.exe") -Algorithm SHA256).Hash

# ---- 签名（更新机制靠它判断包有没有被换过）----
$keyFile = Join-Path $root ".keys\swiftdl-signing-key.pem"
if (-not (Test-Path $keyFile)) {
    throw "缺少签名私钥：$keyFile`n换机器时请从备份恢复这把钥匙，不要重新生成（重新生成等于换公钥，老客户端会拒绝新版本）。"
}

$ecdsa = [System.Security.Cryptography.ECDsa]::Create()
$ecdsa.ImportFromPem([System.IO.File]::ReadAllText($keyFile))

function Get-Sha256Bytes([string]$path) {
    $fs = [System.IO.File]::OpenRead($path)
    try { return [System.Security.Cryptography.SHA256]::HashData($fs) } finally { $fs.Dispose() }
}

$targets = @($zip, (Join-Path $out "SwiftDL.App.exe"))
foreach ($f in $targets) {
    $sig = $ecdsa.SignHash((Get-Sha256Bytes $f))
    [System.IO.File]::WriteAllText("$f.sig", [Convert]::ToBase64String($sig))
    Write-Host ("已签名：{0}.sig" -f (Split-Path $f -Leaf))
}
$ecdsa.Dispose()

Write-Host ""
Write-Host "发布完成：$zip"
Write-Host "SHA256(zip) = $zipHash"
Write-Host "SHA256(exe) = $exeHash"
Write-Host ""
Write-Host "上传 Release 时，这两个 .sig 必须和对应的包一起传，否则客户端会拒绝自动更新："
$targets | ForEach-Object { Write-Host ("  " + $_) }
