@echo off
rem Builds Deskmate.exe on .NET 10 LTS + SkiaSharp (win-x64 self-contained single-file)
rem Optional: build.cmd [output.exe] [extra source file]
rem Uncompressed on purpose: compressed assemblies are unpacked into private memory at start (~60 MB more RAM);
rem uncompressed ones are mapped from the file. The installer compresses the exe anyway.
setlocal
set ROOT=%~dp0
set DEST_FILE=%~1
if "%DEST_FILE%"=="" set DEST_FILE=%ROOT%Deskmate.exe
for %%I in ("%DEST_FILE%") do set DEST_FILE=%%~fI
for %%I in ("%DEST_FILE%") do set DEST_DIR=%%~dpI
if not "%~2"=="" goto :extra

dotnet build "%ROOT%Deskmate.csproj" -c Release || exit /b 1
dotnet publish "%ROOT%Deskmate.csproj" -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=false -o "%ROOT%obj\publish-net10" || exit /b 1
if not exist "%DEST_DIR%" mkdir "%DEST_DIR%" >nul 2>&1
copy /Y "%ROOT%obj\publish-net10\Deskmate.exe" "%DEST_FILE%" >nul || exit /b 1
echo Build OK: %DEST_FILE%
exit /b 0

:extra
for %%I in ("%~2") do set EXTRA_SRC=%%~fI
if not exist "%DEST_DIR%" mkdir "%DEST_DIR%" >nul 2>&1
dotnet build "%ROOT%Deskmate.csproj" -c Release --no-incremental -p:ExtraCompile="%EXTRA_SRC%" -o "%DEST_DIR%" || exit /b 1
if /I not "%DEST_DIR%Deskmate.exe"=="%DEST_FILE%" (
  if exist "%DEST_DIR%Deskmate.exe" move /Y "%DEST_DIR%Deskmate.exe" "%DEST_FILE%" >nul || exit /b 1
)
echo Build OK: %DEST_FILE%
