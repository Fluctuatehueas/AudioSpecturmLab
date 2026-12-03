# ============================================================
# 把 wiki/ 目录同步到 GitHub Wiki 仓库
#
# 前提：GitHub 仓库的 Wiki 已启用，并且已经通过网页创建了第一页（Home），
#       否则 .wiki.git 无法 clone。
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File .\scripts\publish-wiki.ps1
# ============================================================

[CmdletBinding()]
param(
    [string]$WikiUrl = "https://github.com/Fluctuatehueas/AudioSpecturmLab.wiki.git",
    [string]$CommitMessage = "docs: update wiki"
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$wikiSource = Join-Path $root "wiki"

if (-not (Test-Path $wikiSource)) {
    throw "找不到 wiki 源目录：$wikiSource"
}

$name = git config user.name
$email = git config user.email
if ([string]::IsNullOrWhiteSpace($name) -or [string]::IsNullOrWhiteSpace($email)) {
    throw "未配置 Git 用户信息。请先运行：git config --global user.name `"你的名字`" 和 git config --global user.email `"你的邮箱`""
}

$temp = Join-Path ([System.IO.Path]::GetTempPath()) ("AudioSpectrumLab-wiki-" + [guid]::NewGuid().ToString("N"))

Write-Host "==> 克隆 Wiki 仓库" -ForegroundColor Cyan
git clone $WikiUrl $temp
if ($LASTEXITCODE -ne 0) {
    throw @"
克隆 Wiki 仓库失败。请确认：
  1. 仓库 Settings → Features → Wikis 已勾选；
  2. 已经在网页上创建了第一页（Home）；
  3. 当前 Git 凭据可以推送该仓库。
Wiki 地址：$WikiUrl
"@
}

try {
    Write-Host "==> 复制页面" -ForegroundColor Cyan
    Copy-Item (Join-Path $wikiSource "*.md") $temp -Force

    Push-Location $temp
    try {
        git add .
        git diff --cached --quiet
        if ($LASTEXITCODE -eq 0) {
            Write-Host "没有变化，无需提交。" -ForegroundColor Yellow
            return
        }

        git commit -m $CommitMessage
        if ($LASTEXITCODE -ne 0) {
            throw "git commit 失败，退出码 $LASTEXITCODE"
        }

        Write-Host "==> 推送到 GitHub Wiki" -ForegroundColor Cyan
        git push
        if ($LASTEXITCODE -ne 0) {
            throw "git push 失败，退出码 $LASTEXITCODE"
        }

        Write-Host "Wiki 已更新。" -ForegroundColor Green
    }
    finally {
        Pop-Location
    }
}
finally {
    if (Test-Path $temp) {
        Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue
    }
}
