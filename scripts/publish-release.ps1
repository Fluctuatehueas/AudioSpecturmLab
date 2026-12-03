# ============================================================
# 一键打包 Audio Spectrum Lab 的两个发布版本
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File .\scripts\publish-release.ps1 -Version 1.0.0
#
# 产物：
#   artifacts/release/AudioSpectrumLab-v1.0.0-win-x64-self-contained.zip
#   artifacts/release/AudioSpectrumLab-v1.0.0-win-x64-framework-dependent.zip
#   artifacts/release/SHA256SUMS.txt
# ============================================================

[CmdletBinding()]
param(
    [string]$Version = "1.0.0",
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"

# 原生命令的退出码由脚本显式判断，避免 PowerShell 7.3+ 直接把它当成终止错误。
if (Get-Variable -Name PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "AudioWPFDemo\AudioDemo.WPF.csproj"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "找不到 dotnet。请先安装 .NET 10 SDK：https://dotnet.microsoft.com/download/dotnet/10.0"
}

if (-not (Test-Path $project)) {
    throw "找不到项目文件：$project"
}

$artifacts = Join-Path $root "artifacts"
$releaseDir = Join-Path $artifacts "release"
$selfDir = Join-Path $artifacts "$Runtime-self-contained"
$fdDir = Join-Path $artifacts "$Runtime-framework-dependent"

Write-Host "==> 清理旧产物" -ForegroundColor Cyan
Remove-Item $selfDir, $fdDir, $releaseDir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $selfDir, $fdDir, $releaseDir | Out-Null

Write-Host "==> 发布自包含单文件（$Runtime）" -ForegroundColor Cyan
dotnet publish $project `
    -c $Configuration `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:Version=$Version `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $selfDir

if ($LASTEXITCODE -ne 0) {
    throw "自包含发布失败，退出码 $LASTEXITCODE"
}

Write-Host "==> 发布依赖运行时版本（$Runtime）" -ForegroundColor Cyan
dotnet publish $project `
    -c $Configuration `
    -r $Runtime `
    --self-contained false `
    -p:PublishSingleFile=true `
    -p:Version=$Version `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $fdDir

if ($LASTEXITCODE -ne 0) {
    throw "依赖运行时发布失败，退出码 $LASTEXITCODE"
}

$selfZip = Join-Path $releaseDir "AudioSpectrumLab-v$Version-$Runtime-self-contained.zip"
$fdZip = Join-Path $releaseDir "AudioSpectrumLab-v$Version-$Runtime-framework-dependent.zip"

Write-Host "==> 压缩发布包" -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $selfDir "*") -DestinationPath $selfZip -CompressionLevel Optimal -Force
Compress-Archive -Path (Join-Path $fdDir "*") -DestinationPath $fdZip -CompressionLevel Optimal -Force

Write-Host "==> 生成 SHA256SUMS.txt" -ForegroundColor Cyan
$lines = Get-ChildItem $releaseDir -Filter *.zip |
    Sort-Object Name |
    ForEach-Object {
        $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $($_.Name)"
    }

$lines | Set-Content -Path (Join-Path $releaseDir "SHA256SUMS.txt") -Encoding ASCII

Write-Host ""
Write-Host "完成，产物位于：" -ForegroundColor Green
Get-ChildItem $releaseDir | ForEach-Object {
    $sizeMb = [math]::Round($_.Length / 1MB, 2)
    Write-Host ("  {0}  ({1} MB)" -f $_.Name, $sizeMb)
}

Write-Host ""
Write-Host "下一步：打 tag、推送、在 GitHub 创建 Release 并上传这些文件。" -ForegroundColor Yellow
Write-Host "  git tag v$Version"
Write-Host "  git push origin main --tags"
