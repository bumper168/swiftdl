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

Write-Host "发布完成：$zip"
Write-Host "SHA256(zip) = $zipHash"
Write-Host "SHA256(exe) = $exeHash"
