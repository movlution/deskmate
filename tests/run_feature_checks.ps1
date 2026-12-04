# run_feature_checks.ps1
# Compiles and runs passive feature checks against .NET 10 LTS in an isolated STA process.
# Usage: .\tests\run_feature_checks.ps1

[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$buildCmd = Join-Path $projectRoot "build.cmd"
$pwsh = (Get-Command pwsh -ErrorAction SilentlyContinue).Source
if (-not $pwsh) { $pwsh = (Get-Process -Id $PID).Path }

$checks = @(
    @{ Name = "Task note images"; Source = Join-Path $PSScriptRoot "checks\task_note_images_check.cs"; Type = "TaskNoteImagesCheck" },
    @{ Name = "Notification emoji"; Source = Join-Path $PSScriptRoot "checks\notification_emoji_check.cs"; Type = "NotificationEmojiCheck" },
    @{ Name = "Pet link multiplayer"; Source = Join-Path $PSScriptRoot "checks\pet_link_check.cs"; Type = "PetLinkCheck" },
    @{ Name = "Ingatan memory"; Source = Join-Path $PSScriptRoot "checks\ingat_check.cs"; Type = "IngatCheck" },
    @{ Name = "Load guard"; Source = Join-Path $PSScriptRoot "checks\guard_check.cs"; Type = "GuardCheck" },
    @{ Name = "Dock window motion"; Source = Join-Path $PSScriptRoot "checks\dock_window_motion_check.cs"; Type = "DockWindowMotionCheck" },
    @{ Name = "Update release resolution"; Source = Join-Path $PSScriptRoot "checks\update_release_check.cs"; Type = "UpdateReleaseCheck" },
    @{ Name = "Convert options"; Source = Join-Path $PSScriptRoot "checks\convert_check.cs"; Type = "ConvertCheck" },
    @{ Name = "Weather retry backoff"; Source = Join-Path $PSScriptRoot "checks\weather_retry_check.cs"; Type = "WeatherRetryCheck" },
    @{ Name = "Lyrics multi-source"; Source = Join-Path $PSScriptRoot "checks\lyrics_check.cs"; Type = "LyricsCheck" },
    @{ Name = "Coding agent hooks & security"; Source = Join-Path $PSScriptRoot "checks\agent_hooks_check.cs"; Type = "AgentHooksCheck" },
    @{ Name = "Milestones"; Source = Join-Path $PSScriptRoot "checks\milestone_check.cs"; Type = "MilestoneCheck" },
    @{ Name = "Island hit frame"; Source = Join-Path $PSScriptRoot "checks\island_hit_frame_check.cs"; Type = "IslandHitFrameCheck" },
    @{ Name = "Island backdrop"; Source = Join-Path $PSScriptRoot "checks\island_backdrop_check.cs"; Type = "IslandBackdropCheck" },
    @{ Name = "Dock card arrival"; Source = Join-Path $PSScriptRoot "checks\dock_arrival_check.cs"; Type = "DockArrivalCheck" },
    @{ Name = "Zoom text stability"; Source = Join-Path $PSScriptRoot "checks\zoom_text_check.cs"; Type = "ZoomTextCheck" },
    @{ Name = "Island hit shape"; Source = Join-Path $PSScriptRoot "checks\island_hit_shape_check.cs"; Type = "IslandHitShapeCheck" },
    @{ Name = "Notch menu & text stability"; Source = Join-Path $PSScriptRoot "checks\notch_menu_text_check.cs"; Type = "NotchMenuTextCheck" },
    @{ Name = "Tools tab"; Source = Join-Path $PSScriptRoot "checks\tools_tab_check.cs"; Type = "ToolsTabCheck" },
    @{ Name = "Notification banners"; Source = Join-Path $PSScriptRoot "checks\notif_banners_check.cs"; Type = "NotifBannersCheck" },
    @{ Name = "Notification queue"; Source = Join-Path $PSScriptRoot "checks\notif_pending_check.cs"; Type = "NotifPendingCheck" },
    @{ Name = "Dock flush bottom"; Source = Join-Path $PSScriptRoot "checks\dock_flush_check.cs"; Type = "DockFlushCheck" },
    @{ Name = "Dock reserve"; Source = Join-Path $PSScriptRoot "checks\dock_reserve_check.cs"; Type = "DockReserveCheck" },
    @{ Name = "Dock compact & height"; Source = Join-Path $PSScriptRoot "checks\dock_compact_check.cs"; Type = "DockCompactCheck" },
    @{ Name = "Dock shell filter"; Source = Join-Path $PSScriptRoot "checks\dock_shell_filter_check.cs"; Type = "DockShellFilterCheck" },
    @{ Name = "Start key"; Source = Join-Path $PSScriptRoot "checks\start_key_check.cs"; Type = "StartKeyCheck" },
    @{ Name = "Start search"; Source = Join-Path $PSScriptRoot "checks\start_search_check.cs"; Type = "Island+StartSearchCheck" },
    @{ Name = "Unreadable data protection"; Source = Join-Path $PSScriptRoot "checks\unreadable_data_check.cs"; Type = "UnreadableDataCheck" },
    @{ Name = "P0 security & UX hardening"; Source = Join-Path $PSScriptRoot "checks\p0_hardening_check.cs"; Type = "Island+P0HardeningCheck" },
    @{ Name = "P1 privacy & hardening"; Source = Join-Path $PSScriptRoot "checks\p1_hardening_check.cs"; Type = "Island+P1HardeningCheck" },
    @{ Name = "P2 perf & hygiene"; Source = Join-Path $PSScriptRoot "checks\p2_perf_hygiene_check.cs"; Type = "Island+P2PerfHygieneCheck" },
    @{ Name = "Lang.en completeness"; Source = Join-Path $PSScriptRoot "checks\lang_en_check.cs"; Type = "LangEnCheck" }
)

$temporary = New-Object System.Collections.Generic.List[string]
$previousDir = $env:DESKMATE_DIR
$previousRoot = $env:DESKMATE_ROOT
$failure = $null

function Invoke-Captured([string]$file, [string]$arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $file
    $psi.Arguments = $arguments
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $process = [System.Diagnostics.Process]::Start($psi)
    $stdout = $process.StandardOutput.ReadToEnd()
    $stderr = $process.StandardError.ReadToEnd()
    $process.WaitForExit()
    return @{ Output = ($stdout + $stderr).Trim(); ExitCode = $process.ExitCode }
}

try {
    if (-not (Test-Path -LiteralPath $buildCmd)) { throw "build.cmd not found: $buildCmd" }

    foreach ($check in $checks) {
        if (-not (Test-Path -LiteralPath $check.Source)) { throw "Check source not found: $($check.Source)" }
        $stamp = [Guid]::NewGuid().ToString("N")
        $outDir = Join-Path $env:TEMP ("Deskmate-feature-$stamp")
        $exe = Join-Path $outDir "Deskmate.exe"
        $dll = Join-Path $outDir "Deskmate.dll"
        $data = Join-Path $env:TEMP ("Sentinel\feature-$stamp")
        $runner = Join-Path $env:TEMP ("Deskmate-feature-$stamp.ps1")
        $temporary.Add($outDir)
        $temporary.Add($data)
        $temporary.Add($runner)
        New-Item -ItemType Directory -Path $outDir -Force | Out-Null
        New-Item -ItemType Directory -Path $data -Force | Out-Null

        Write-Host "[BUILD] $($check.Name)" -ForegroundColor Cyan
        $buildArgs = '/c ""{0}" "{1}" "{2}""' -f $buildCmd, $exe, $check.Source
        $build = Invoke-Captured "cmd.exe" $buildArgs
        if ($build.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $dll)) {
            throw "Build failed for $($check.Name)`n$($build.Output)"
        }
        if ($build.Output -match 'warning CS|error CS') {
            throw "Compiler diagnostics for $($check.Name)`n$($build.Output)"
        }

        @'
param([string]$AssemblyPath, [string]$TypeName)
$ErrorActionPreference = "Stop"
try {
    $assembly = [Reflection.Assembly]::LoadFrom($AssemblyPath)
    $type = $assembly.GetType("Deskmate." + $TypeName, $true)
    $method = $type.GetMethod("Run", [Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::Static)
    if ($null -eq $method) { throw "Run method not found on $TypeName" }
    $result = $method.Invoke($null, @())
    if ($null -ne $result) { Write-Output ([string]$result) }
    exit 0
} catch {
    Write-Error $_
    exit 1
}
'@ | Set-Content -LiteralPath $runner -Encoding UTF8

        Write-Host "[CHECK] $($check.Name)" -ForegroundColor Cyan
        $env:DESKMATE_DIR = $data
        $env:DESKMATE_ROOT = $projectRoot
        $runArgs = '-NoProfile -STA -ExecutionPolicy Bypass -File "{0}" "{1}" "{2}"' -f $runner, $dll, $check.Type
        $run = Invoke-Captured $pwsh $runArgs
        if ($run.ExitCode -ne 0) { throw "$($check.Name) failed`n$($run.Output)" }
        Write-Host "[PASS] $($run.Output)" -ForegroundColor Green
    }
} catch {
    $failure = $_
} finally {
    $env:DESKMATE_DIR = $previousDir
    $env:DESKMATE_ROOT = $previousRoot
    foreach ($path in $temporary) { Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction SilentlyContinue }
}

if ($null -ne $failure) {
    Write-Host "[FAIL] $($failure.Exception.Message)" -ForegroundColor Red
    exit 1
}
Write-Host "[PASS] All feature checks passed." -ForegroundColor Green
