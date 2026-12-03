# test_dock_taskbar_pin_sync.ps1
# Island.MergeTaskbarPins: the dock's pins follow the Windows taskbar's pins.

$commonDir = Join-Path (Split-Path -Parent $PSScriptRoot) "common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")

Describe "Dock follows Windows taskbar pins" {

    $islandType = Get-DeskmateType "Island"
    $L = [System.Collections.Generic.List[string]]
    $flags = [System.Reflection.BindingFlags]'NonPublic,Static'
    $merge = $islandType.GetMethod("MergeTaskbarPins", $flags, $null, [Type[]]@($L, $L, $L), $null)
    $mergeSame = $islandType.GetMethod("MergeTaskbarPins", $flags, $null, [Type[]]@($L, $L, $L, [Func[string, string, bool]]), $null)

    function Invoke-Merge([string[]]$dock, [string[]]$seen, [string[]]$now) {
        $r = $merge.Invoke($null, @($L::new([string[]]$dock), $L::new([string[]]$seen), $L::new([string[]]$now)))
        return ($r -join "|")
    }

    # Same app when the text before ":" matches, like "discord:exe" and "discord:lnk"
    function Invoke-MergeSame([string[]]$dock, [string[]]$seen, [string[]]$now) {
        $same = [Func[string, string, bool]] { param($a, $b) ($a -split ':')[0] -eq ($b -split ':')[0] }
        $r = $mergeSame.Invoke($null, @($L::new([string[]]$dock), $L::new([string[]]$seen), $L::new([string[]]$now), $same))
        return ($r -join "|")
    }

    It "A taskbar pin takes the place of the dock's own pin for the same app" {
        Assert-Equal (Invoke-MergeSame @("x:exe", "d:exe", "y:exe") @() @("d:lnk")) "x:exe|d:lnk|y:exe" "no duplicate, same slot"
    }

    It "Extra dock pins for an app the taskbar already pins leave" {
        Assert-Equal (Invoke-MergeSame @("d:old", "d:lnk", "d:new", "x:exe") @("d:lnk") @("d:lnk")) "d:lnk|x:exe" "older duplicates removed"
    }

    It "A dock-only pin stays when the taskbar pin for that app was unpinned from the dock" {
        Assert-Equal (Invoke-MergeSame @("d:exe") @("d:lnk") @("d:lnk")) "d:exe" "kept, taskbar pin not re-added"
    }

    It "First sync takes every taskbar pin, in order" {
        Assert-Equal (Invoke-Merge @() @() @("a", "b", "c")) "a|b|c" "all taskbar pins land on the dock"
    }

    It "Keeps dock-only pins and adds new taskbar pins beside their neighbours" {
        Assert-Equal (Invoke-Merge @("a", "x", "b") @("a", "b") @("a", "n", "b")) "a|n|x|b" "new pin goes after its taskbar neighbour"
    }

    It "Unpinned on the taskbar leaves the dock" {
        Assert-Equal (Invoke-Merge @("a", "x", "b") @("a", "b") @("b")) "x|b" "removed pin leaves, dock-only pin stays"
    }

    It "An app unpinned only from the dock does not come back while the taskbar still lists it" {
        Assert-Equal (Invoke-Merge @("b") @("a", "b") @("a", "b")) "b" "seen pin is not re-added"
    }

    It "The dock's own order stays when the taskbar order is unchanged" {
        Assert-Equal (Invoke-Merge @("b", "a") @("a", "b") @("a", "b")) "b|a" "dock reorder is kept"
    }

    It "A taskbar reorder carries over within the taskbar pins' slots" {
        Assert-Equal (Invoke-Merge @("a", "x", "b") @("a", "b") @("b", "a")) "b|x|a" "taskbar order applied, dock-only pin keeps its slot"
    }

    $watchType = Get-DeskmateType "AppWatch"
    $launchName = $watchType.GetMethod("LaunchNameOf", $flags)
    $launchedBy = $watchType.GetMethod("LaunchedBy", $flags)

    It "Reads the exe a Squirrel shortcut starts" {
        Assert-Equal ($launchName.Invoke($null, @('--processStart Discord.exe', 'Discord'))) "Discord.exe" "processStart value"
        Assert-Equal ($launchName.Invoke($null, @('--processStart "Slack.exe" --process-start-args x', 'Slack'))) "Slack.exe" "quoted value"
        Assert-Equal ($launchName.Invoke($null, @('', 'rustyfiles'))) "rustyfiles.exe" "falls back to the shortcut name"
    }

    It "A launcher shortcut owns the app window running below its folder" {
        $u = 'C:\Users\a\AppData\Local\Discord\Update.exe'
        Assert-True ($launchedBy.Invoke($null, @($u, 'Discord.exe', 'C:\Users\a\AppData\Local\Discord\app-1.0.9270\Discord.exe'))) "Discord window belongs to the Discord pin"
        Assert-True (-not $launchedBy.Invoke($null, @($u, 'Discord.exe', 'C:\Users\a\AppData\Local\Slack\app-4\Discord.exe'))) "other folder"
        Assert-True (-not $launchedBy.Invoke($null, @($u, 'Discord.exe', 'C:\Users\a\AppData\Local\Discord\app-1\Helper.exe'))) "other exe"
        Assert-True (-not $launchedBy.Invoke($null, @('C:\Windows\System32\cmd.exe', 'foo.exe', 'C:\Windows\System32\x\foo.exe'))) "shared system folder"
        Assert-True (-not $launchedBy.Invoke($null, @('C:\Update.exe', 'foo.exe', 'C:\x\foo.exe'))) "drive root"
    }

    It "Matching ignores case" {
        Assert-Equal (Invoke-Merge @("A") @("a") @("a")) "A" "no duplicate from case difference"
    }
}
