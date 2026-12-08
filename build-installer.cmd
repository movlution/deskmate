@echo off
rem Builds release\Deskmate-Setup.exe: the per-user installer around .NET 10 LTS + SkiaSharp Deskmate.exe, which downloads the .NET 10 Desktop Runtime when missing (Inno Setup 6)
rem Optional: build-installer.cmd [Deskmate.exe to package] [output directory]
setlocal
set ROOT=%~dp0
set EXE=%~1
if "%EXE%"=="" (
  set EXE=%ROOT%obj\publish-net10\Deskmate.exe
  call "%ROOT%build.cmd" "%ROOT%obj\publish-net10\Deskmate.exe" || exit /b 1
)
for %%I in ("%EXE%") do set EXE=%%~fI
if not exist "%EXE%" (
  echo File build Deskmate tidak ditemukan: "%EXE%"
  exit /b 1
)

set ISCC=
for %%P in ("%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" "%ProgramFiles%\Inno Setup 6\ISCC.exe") do if exist %%P set ISCC=%%P
if not defined ISCC for /f "delims=" %%P in ('where iscc 2^>nul') do set ISCC="%%P"
if not defined ISCC (
  echo Inno Setup 6 tidak ditemukan. Pasang: winget install JRSoftware.InnoSetup
  exit /b 1
)

set "OUT_DIR=%~f2"
if not defined OUT_DIR set "OUT_DIR=%ROOT%release"
if not exist "%OUT_DIR%" mkdir "%OUT_DIR%" || exit /b 1
%ISCC% /Q "/O%OUT_DIR%" "/DSourceExe=%EXE%" "%ROOT%installer\Deskmate.iss"
if errorlevel 1 (
  echo Installer gagal.
  exit /b 1
)
echo Installer OK: %OUT_DIR%\Deskmate-Setup.exe
