@echo off
setlocal EnableExtensions
chcp 65001 >nul

pushd "%~dp0.."
if errorlevel 1 (
    echo [ERROR] Cannot open repository root.
    exit /b 1
)

echo [1/2] Push main branch...
git push -u origin main
if errorlevel 1 (
    echo.
    echo [ERROR] Push failed. Common causes:
    echo   1. The remote already has a README. Merge it first:
    echo        git fetch origin
    echo        git merge origin/main --allow-unrelated-histories
    echo        git add .
    echo        git commit -m "merge: remote README"
    echo        git push -u origin main
    echo   2. Credentials missing or expired.
    echo   3. Wrong remote URL. Check: git remote -v
    popd
    exit /b 1
)

echo.
echo [2/2] Sync wiki...
call "%~dp0publish-wiki.cmd"
set "RC=%ERRORLEVEL%"

popd
exit /b %RC%
