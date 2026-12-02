@echo off
rem Builds release\Deskmate-Setup.exe: the per-user installer around .NET 10 LTS + SkiaSharp Deskmate.exe, which downloads the .NET 10 Desktop Runtime when missing (Inno Setup 6)
rem Optional: build-installer.cmd [Deskmate.exe to package]   (default: publishes .NET 10 LTS single-file, framework-dependent)
setlocal
set ROOT=%~dp0
set EXE=%~1
if "%EXE%"=="" (
  dotnet publish "%ROOT%Deskmate.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o "%ROOT%obj\publish-net10" || exit /b 1
  set EXE=%ROOT%obj\publish-net10\Deskmate.exe
)

set ISCC=
for %%P in ("%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" "%ProgramFiles%\Inno Setup 6\ISCC.exe") do if exist %%P set ISCC=%%P
if not defined ISCC for /f "delims=" %%P in ('where iscc 2^>nul') do set ISCC="%%P"
if not defined ISCC (
  echo Inno Setup 6 tidak ditemukan. Pasang: winget install JRSoftware.InnoSetup
  exit /b 1
)

%ISCC% /Q "/DSourceExe=%EXE%" "%ROOT%installer\Deskmate.iss"
if errorlevel 1 (
  echo Installer gagal.
  exit /b 1
)
echo Installer OK: %ROOT%release\Deskmate-Setup.exe
