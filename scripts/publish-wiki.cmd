@echo off
setlocal EnableExtensions EnableDelayedExpansion
chcp 65001 >nul

pushd "%~dp0.."
if errorlevel 1 (
    echo [ERROR] Cannot open repository root.
    exit /b 1
)
set "ROOT=%CD%"

for /f "delims=" %%u in ('git remote get-url origin 2^>nul') do set "ORIGIN=%%u"
if not defined ORIGIN (
    echo [ERROR] No origin remote.
    echo Run: git remote add origin https://github.com/Fluctuatehueas/AudioSpecturmLab.git
    goto :fail
)

rem Derive the wiki URL from origin so HTTPS/SSH stays consistent.
set "WIKI="
echo !ORIGIN! | findstr /b /c:"git@github.com:" >nul
if not errorlevel 1 (
    set "REPO=!ORIGIN:git@github.com:=!"
    if "!REPO:~-4!"==".git" set "REPO=!REPO:~0,-4!"
    set "WIKI=git@github.com:!REPO!.wiki.git"
) else (
    echo !ORIGIN! | findstr /b /c:"https://github.com/" >nul
    if not errorlevel 1 (
        set "REPO=!ORIGIN:https://github.com/=!"
        if "!REPO:~-4!"==".git" set "REPO=!REPO:~0,-4!"
        set "WIKI=https://github.com/!REPO!.wiki.git"
    )
)

if defined WIKI_URL set "WIKI=!WIKI_URL!"
if not defined WIKI (
    echo [ERROR] Cannot derive wiki URL from origin:
    echo   !ORIGIN!
    echo Set WIKI_URL and retry, for example:
    echo   set WIKI_URL=https://github.com/Fluctuatehueas/AudioSpecturmLab.wiki.git
    goto :fail
)

echo Wiki URL: !WIKI!
echo.

echo [1/5] Check wiki repository...
git ls-remote "!WIKI!"
if errorlevel 1 (
    echo.
    echo [ERROR] Cannot access the wiki repository.
    echo   1. Settings -^> Features -^> Wikis is enabled
    echo   2. Wiki tab -^> Create the first page -^> title Home -^> Save
    echo   3. Your Git credentials can push this repository
    goto :fail
)

set "GITNAME="
set "GITEMAIL="
for /f "delims=" %%n in ('git -C "%ROOT%" config user.name 2^>nul') do set "GITNAME=%%n"
for /f "delims=" %%e in ('git -C "%ROOT%" config user.email 2^>nul') do set "GITEMAIL=%%e"
if not defined GITNAME goto :nouser
if not defined GITEMAIL goto :nouser

set "SYNC=%ROOT%\artifacts\wiki-sync"
if exist "%SYNC%" rmdir /s /q "%SYNC%"
if not exist "%ROOT%\artifacts" mkdir "%ROOT%\artifacts"

echo [2/5] Clone wiki...
git clone "!WIKI!" "%SYNC%"
if errorlevel 1 (
    echo [ERROR] git clone failed.
    goto :fail
)

rem The wiki is a separate repo; copy the commit identity explicitly.
git -C "%SYNC%" config user.name "%GITNAME%"
git -C "%SYNC%" config user.email "%GITEMAIL%"

echo [3/5] Copy pages...
rem robocopy handles Unicode filenames better than copy/xcopy.
robocopy "%ROOT%\wiki" "%SYNC%" *.md /NFL /NDL /NJH /NJS /NC /NS /NP >nul
if errorlevel 8 (
    echo [ERROR] Copy failed.
    goto :fail
)

pushd "%SYNC%"
if errorlevel 1 (
    echo [ERROR] Cannot enter sync directory.
    goto :fail
)

git add -A
git diff --cached --quiet
if not errorlevel 1 (
    echo No changes. Nothing to commit.
    popd
    goto :done
)

echo [4/5] Commit...
git commit -m "docs: update wiki"
if errorlevel 1 (
    echo [ERROR] git commit failed.
    popd
    goto :fail
)

echo [5/5] Push...
git push origin HEAD
if errorlevel 1 (
    echo [ERROR] git push failed.
    popd
    goto :fail
)

popd
echo.
echo Wiki updated: https://github.com/Fluctuatehueas/AudioSpecturmLab/wiki
goto :done

:nouser
echo [ERROR] Git user.name / user.email not configured.
echo Run:
echo   git config --global user.name "Your Name"
echo   git config --global user.email "you@example.com"
goto :fail

:fail
popd
exit /b 1

:done
popd
exit /b 0
