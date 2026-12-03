# ============================================================
# 一键推送主仓库 + 同步 GitHub Wiki
#
# 前提：
#   1. 本机已经配置好 GitHub 凭据（Git Credential Manager 或 PAT）；
#   2. GitHub 仓库的 Wiki 已启用，并且已经通过网页创建了第一页（Home）。
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File .\scripts\push-to-github.ps1
# ============================================================

[CmdletBinding()]
param(
    [string]$Remote = "origin",
    [string]$Branch = "main"
)

$ErrorActionPreference = "Stop"

# 原生命令的退出码由脚本显式判断，避免 PowerShell 7.3+ 直接把它当成终止错误。
if (Get-Variable -Name PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$root = Split-Path -Parent $PSScriptRoot

Push-Location $root
try {
    $dirty = git status --porcelain
    if (-not [string]::IsNullOrWhiteSpace($dirty)) {
        Write-Warning "以下改动尚未提交，不会被推送："
        Write-Host $dirty
    }

    Write-Host "==> 推送主仓库（$Remote/$Branch）" -ForegroundColor Cyan
    git push -u $Remote $Branch
    if ($LASTEXITCODE -ne 0) {
        throw @"
推送失败。常见原因：
  1. 远端仓库不是空的（创建时勾选了 README），需要先合并远端历史：
       git fetch $Remote
       git merge $Remote/$Branch --allow-unrelated-histories
       # 解决冲突后 git add . && git commit
       git push -u $Remote $Branch
  2. 凭据未配置或已过期：重新登录 Git Credential Manager，或使用 PAT。
  3. 远端地址不正确：git remote -v 检查。
详细步骤见 PUBLISHING.md 第 1 节。
"@
    }

    Write-Host "==> 同步 Wiki" -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot "publish-wiki.ps1")

    Write-Host ""
    Write-Host "完成。" -ForegroundColor Green
    Write-Host "仓库：https://github.com/Fluctuatehueas/AudioSpecturmLab"
    Write-Host "Wiki：https://github.com/Fluctuatehueas/AudioSpecturmLab/wiki"
}
finally {
    Pop-Location
}
