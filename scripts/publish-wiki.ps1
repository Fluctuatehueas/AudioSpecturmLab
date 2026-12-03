# ============================================================
# 把 wiki/ 目录同步到 GitHub Wiki 仓库
#
# 前提：GitHub 仓库的 Wiki 已启用，并且已经通过网页创建了第一页（Home），
#       否则 .wiki.git 无法 clone。
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File .\scripts\publish-wiki.ps1
#
# 也可以显式指定 Wiki 地址：
#   powershell -ExecutionPolicy Bypass -File .\scripts\publish-wiki.ps1 `
#     -WikiUrl "https://github.com/用户名/仓库名.wiki.git"
# ============================================================

[CmdletBinding()]
param(
    [string]$WikiUrl,
    [string]$CommitMessage = "docs: update wiki"
)

$ErrorActionPreference = "Stop"

# 原生命令的退出码由脚本显式判断，避免 PowerShell 7.3+ 直接把它当成终止错误。
if (Get-Variable -Name PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$root = Split-Path -Parent $PSScriptRoot
$wikiSource = Join-Path $root "wiki"

if (-not (Test-Path $wikiSource)) {
    throw "找不到 wiki 源目录：$wikiSource"
}

# 没传 -WikiUrl 时，从 origin 推导，避免 HTTPS / SSH 混用导致认证失败。
if ([string]::IsNullOrWhiteSpace($WikiUrl)) {
    $origin = git -C $root remote get-url origin 2>$null
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($origin)) {
        throw "找不到 origin 远端。请先运行：git remote add origin https://github.com/用户名/仓库名.git"
    }

    $origin = $origin.Trim()

    if ($origin -match '^git@github\.com:(.+?)(?:\.git)?$') {
        $repoPath = $Matches[1] -replace '\.git$', ''
        $WikiUrl = "git@github.com:$repoPath.wiki.git"
    }
    elseif ($origin -match '^https://github\.com/(.+?)(?:\.git)?$') {
        $repoPath = $Matches[1] -replace '\.git$', ''
        $WikiUrl = "https://github.com/$repoPath.wiki.git"
    }
    else {
        throw "无法从 origin 推导 Wiki 地址：$origin`n请用 -WikiUrl 显式指定。"
    }
}

$name = git -C $root config user.name
$email = git -C $root config user.email
if ([string]::IsNullOrWhiteSpace($name) -or [string]::IsNullOrWhiteSpace($email)) {
    throw "未配置 Git 用户信息。请先运行：git config --global user.name `"你的名字`" 和 git config --global user.email `"你的邮箱`""
}

Write-Host "Wiki 地址：$WikiUrl" -ForegroundColor DarkGray

# 先探测一次，区分“没初始化”和“认证失败”，避免 clone 时报一句看不懂的错。
Write-Host "==> 检查 Wiki 仓库是否可访问" -ForegroundColor Cyan
$probe = git ls-remote $WikiUrl 2>&1
if ($LASTEXITCODE -ne 0) {
    Write-Host $probe
    throw @"
无法访问 Wiki 仓库：$WikiUrl

请按顺序确认：
  1. 仓库 Settings → Features → Wikis 已勾选；
  2. 打开仓库顶部的 Wiki 标签页，点 “Create the first page”，
     标题填 Home，随便写一行，点 “Save Page”；
  3. 如果仓库是私有的，当前 Git 凭据需要有 repo 权限；
  4. 如果 origin 用的是 SSH，脚本会自动改用 SSH 的 Wiki 地址；
     也可以手动指定：
       -WikiUrl "git@github.com:Fluctuatehueas/AudioSpecturmLab.wiki.git"
"@
}

# 用仓库内的 artifacts 目录，避免 %TEMP% 路径含中文/空格时 Git 认证器出问题。
$syncRoot = Join-Path $root "artifacts"
$temp = Join-Path $syncRoot "wiki-sync"
New-Item -ItemType Directory -Force -Path $syncRoot | Out-Null
if (Test-Path $temp) {
    Remove-Item $temp -Recurse -Force
}

try {
    Write-Host "==> 克隆 Wiki 仓库" -ForegroundColor Cyan
    git clone $WikiUrl $temp
    if ($LASTEXITCODE -ne 0) {
        throw "git clone 失败，退出码 $LASTEXITCODE"
    }

    # wiki 是独立仓库，不会继承主仓库的本地 user.name / user.email。
    # 不显式设置的话，git commit 会报 Author identity unknown。
    git -C $temp config user.name $name
    git -C $temp config user.email $email

    Write-Host "==> 复制页面" -ForegroundColor Cyan
    Get-ChildItem -Path $wikiSource -Filter "*.md" -File |
        Copy-Item -Destination $temp -Force

    Push-Location $temp
    try {
        git add -A
        $changes = git diff --cached --name-only
        if ([string]::IsNullOrWhiteSpace($changes)) {
            Write-Host "没有变化，无需提交。" -ForegroundColor Yellow
            return
        }

        git commit -m $CommitMessage
        if ($LASTEXITCODE -ne 0) {
            throw "git commit 失败，退出码 $LASTEXITCODE"
        }

        Write-Host "==> 推送到 GitHub Wiki" -ForegroundColor Cyan
        git push origin HEAD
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
