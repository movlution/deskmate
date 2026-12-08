# Builds the passive .NET checks once; each check still runs in an isolated STA process.
# By default, run all checks. Use -CheckName to run one or more named checks.
[CmdletBinding()]
param([string[]] $CheckName = @())

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source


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

if ($CheckName.Count -gt 0) {
    $known = @($checks.Name)
    $unknown = @($CheckName | Where-Object { $_ -notin $known })
    if ($unknown.Count -gt 0) { throw "Unknown check: $($unknown -join ', ')" }
    $checks = @($checks | Where-Object { $_.Name -in $CheckName })
}

function Invoke-Captured([string]$file, [string[]]$arguments, [string]$dataDir) {
    $psi = [Diagnostics.ProcessStartInfo]::new($file)
    $psi.WorkingDirectory = $projectRoot
    foreach ($argument in $arguments) { $psi.ArgumentList.Add($argument) }
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    if ($dataDir) {
        $psi.Environment["DESKMATE_DIR"] = $dataDir
        $psi.Environment["DESKMATE_ROOT"] = $projectRoot
    }
    $process = [Diagnostics.Process]::Start($psi)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        return @{ Output = ($stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()).Trim(); ExitCode = $process.ExitCode }
    } finally {
        $process.Dispose()
    }
}

$tempBase = Join-Path ([IO.Path]::GetTempPath()) "Sentinel"
New-Item -ItemType Directory -Path $tempBase -Force | Out-Null
$tempItem = Get-Item -LiteralPath $tempBase
if ($tempItem.Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw "The test temp directory must not be a reparse point."
}
$tempBase = $tempItem.FullName
$runRoot = Join-Path $tempBase ("Deskmate-feature-" + [Guid]::NewGuid().ToString("N"))
$outDir = Join-Path $runRoot "bin"
$objDir = (Join-Path $runRoot "obj") + [IO.Path]::DirectorySeparatorChar
$testExe = Join-Path $outDir "Deskmate.exe"
$failure = $null
$failedChecks = [System.Collections.Generic.List[string]]::new()
$created = $false

try {
    foreach ($check in $checks) {
        if (-not (Test-Path -LiteralPath $check.Source)) { throw "Check source not found: $($check.Source)" }
    }
    New-Item -ItemType Directory -Path $runRoot | Out-Null
    $created = $true

    Write-Host "[BUILD] Shared .NET feature checks ($($checks.Count) selected)" -ForegroundColor Cyan
    $build = Invoke-Captured $dotnet @(
        "build", (Join-Path $projectRoot "Deskmate.csproj"), "-c", "Release", "-o", $outDir,
        "-p:CompileFeatureChecks=true", "-p:BaseIntermediateOutputPath=$objDir",
        "-p:MSBuildProjectExtensionsPath=$objDir"
    )
    if ($build.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $testExe)) {
        throw "Feature check build failed$([Environment]::NewLine)$($build.Output)"
    }
    if ($build.Output -match 'warning CS|error CS') {
        throw "Compiler diagnostics$([Environment]::NewLine)$($build.Output)"
    }

    for ($i = 0; $i -lt $checks.Count; $i++) {
        $check = $checks[$i]
        $data = Join-Path $runRoot ("profile-" + $i)
        New-Item -ItemType Directory -Path $data | Out-Null

        Write-Host "[CHECK] $($check.Name)" -ForegroundColor Cyan
        $run = Invoke-Captured $testExe @("--feature-check", $check.Type) $data
        if ($run.ExitCode -ne 0) {
            $failedChecks.Add($check.Name)
            Write-Host "[FAIL] $($check.Name): $($run.Output)" -ForegroundColor Red
            continue
        }
        Write-Host "[PASS] $($run.Output)" -ForegroundColor Green
    }
} catch {
    $failure = $_
} finally {
    if ($created -and (Test-Path -LiteralPath $runRoot)) {
        $resolved = Get-Item -LiteralPath $runRoot
        if ($resolved.Parent.FullName -eq $tempBase -and $resolved.Name -match '^Deskmate-feature-[a-f0-9]{32}$' -and -not ($resolved.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $resolved.FullName -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

if ($null -ne $failure) {
    Write-Host "[FAIL] $($failure.Exception.Message)" -ForegroundColor Red
    exit 1
}
if ($failedChecks.Count -gt 0) {
    Write-Host "[FAIL] $($failedChecks.Count) of $($checks.Count) checks failed: $($failedChecks -join ', ')" -ForegroundColor Red
    exit 1
}
Write-Host "[PASS] All selected feature checks passed ($($checks.Count))." -ForegroundColor Green
