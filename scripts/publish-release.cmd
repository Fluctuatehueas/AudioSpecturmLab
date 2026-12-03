@echo off
setlocal EnableExtensions EnableDelayedExpansion
chcp 65001 >nul

set "VERSION=%~1"
if "%VERSION%"=="" set "VERSION=1.0.0"
set "RUNTIME=win-x64"
set "CONFIG=Release"

pushd "%~dp0.."
if errorlevel 1 (
    echo [ERROR] Cannot open repository root.
    exit /b 1
)
set "ROOT=%CD%"
set "PROJECT=%ROOT%\AudioWPFDemo\AudioDemo.WPF.csproj"
set "ART=%ROOT%\artifacts"
set "REL=%ART%\release"
set "SELF=%ART%\%RUNTIME%-self-contained"
set "FD=%ART%\%RUNTIME%-framework-dependent"

where dotnet >nul 2>&1
if errorlevel 1 (
    echo [ERROR] dotnet not found. Install .NET 10 SDK:
    echo         https://dotnet.microsoft.com/download/dotnet/10.0
    goto :fail
)
if not exist "%PROJECT%" (
    echo [ERROR] Project not found: %PROJECT%
    goto :fail
)

echo [1/4] Clean old output...
if exist "%SELF%" rmdir /s /q "%SELF%"
if exist "%FD%" rmdir /s /q "%FD%"
if exist "%REL%" rmdir /s /q "%REL%"
mkdir "%SELF%"
mkdir "%FD%"
mkdir "%REL%"

echo [2/4] Publish self-contained...
dotnet publish "%PROJECT%" -c %CONFIG% -r %RUNTIME% --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:Version=%VERSION% -p:DebugType=None -p:DebugSymbols=false -o "%SELF%"
if errorlevel 1 goto :fail

echo [3/4] Publish framework-dependent...
dotnet publish "%PROJECT%" -c %CONFIG% -r %RUNTIME% --self-contained false -p:PublishSingleFile=true -p:Version=%VERSION% -p:DebugType=None -p:DebugSymbols=false -o "%FD%"
if errorlevel 1 goto :fail

set "SELFZIP=%REL%\AudioSpectrumLab-v%VERSION%-%RUNTIME%-self-contained.zip"
set "FDZIP=%REL%\AudioSpectrumLab-v%VERSION%-%RUNTIME%-framework-dependent.zip"

echo [4/4] Compress and checksum...
tar -a -c -f "%SELFZIP%" -C "%SELF%" .
if errorlevel 1 goto :fail
tar -a -c -f "%FDZIP%" -C "%FD%" .
if errorlevel 1 goto :fail

type nul > "%REL%\SHA256SUMS.txt"
call :hash "%SELFZIP%"
call :hash "%FDZIP%"

echo.
echo Done. Output:
dir /b "%REL%"
echo.
echo Next:
echo   git tag v%VERSION%
echo   git push origin main --tags
echo   Create a GitHub Release and upload the two zip files.
goto :done

:hash
set "HASH="
for /f "skip=1 delims=" %%h in ('certutil -hashfile "%~1" SHA256') do (
    if not defined HASH set "HASH=%%h"
)
set "HASH=%HASH: =%"
echo %HASH%  %~nx1>>"%REL%\SHA256SUMS.txt"
goto :eof

:fail
popd
exit /b 1

:done
popd
exit /b 0
