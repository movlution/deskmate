# test_timer_host.ps1
# Deskmate.Timer: drop-in for the WinForms Timer whose Stop and Start stay cheap.

$commonDir = Join-Path (Split-Path -Parent $PSScriptRoot) "common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")

Describe "Deskmate.Timer" {

    $timerType = Get-DeskmateType "Timer"

    function Wait-Pumping([int]$ms) {
        $sw = [Diagnostics.Stopwatch]::StartNew()
        while ($sw.ElapsedMilliseconds -lt $ms) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 2 }
    }

    function New-CountingTimer([int]$interval) {
        $t = [Activator]::CreateInstance($timerType, $true)
        $t.Interval = $interval
        $state = [pscustomobject]@{ Timer = $t; Ticks = 0 }
        $handler = [EventHandler] { $state.Ticks++ }.GetNewClosure()
        $timerType.GetEvent("Tick").AddEventHandler($t, $handler)
        return $state
    }

    It "Ticks while enabled and stays quiet once stopped" {
        $s = New-CountingTimer 20
        $s.Timer.Start()
        Wait-Pumping 400
        $s.Timer.Stop()
        $running = $s.Ticks
        Assert-True ($running -ge 5) "expected several ticks, got $running"
        Wait-Pumping 200
        Assert-Equal $s.Ticks $running "no ticks after Stop"
        $s.Timer.Dispose()
    }

    It "A new interval takes effect while running" {
        $s = New-CountingTimer 1000
        $s.Timer.Start()
        Wait-Pumping 150
        Assert-Equal $s.Ticks 0 "slow interval has not fired yet"
        $s.Timer.Interval = 20
        Wait-Pumping 300
        Assert-True ($s.Ticks -ge 3) "faster interval fires, got $($s.Ticks)"
        $s.Timer.Dispose()
    }

    It "Restarting is cheap: no hidden window per Start" {
        $s = New-CountingTimer 1000
        $sw = [Diagnostics.Stopwatch]::StartNew()
        for ($i = 0; $i -lt 500; $i++) { $s.Timer.Start(); $s.Timer.Stop() }
        $avg = $sw.Elapsed.TotalMilliseconds / 500
        Assert-True ($avg -lt 0.5) ("Start+Stop averaged {0:N3} ms" -f $avg)
        $s.Timer.Dispose()
    }

    It "Disposed timers never tick" {
        $s = New-CountingTimer 10
        $s.Timer.Start()
        $s.Timer.Dispose()
        Wait-Pumping 150
        Assert-Equal $s.Ticks 0 "disposed timer stays silent"
        Assert-True (-not $s.Timer.Enabled) "disposed timer is disabled"
    }

    It "Rejects an interval below 1 ms" {
        $t = [Activator]::CreateInstance($timerType, $true)
        $threw = $false
        try { $t.Interval = 0 } catch { $threw = $true }
        Assert-True $threw "Interval = 0 throws"
    }
}
