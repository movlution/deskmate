# test_f03_frost_guard.ps1
# Feature 3: Frost Glass Contrast Guard (GPU-first recipe)
# Verifies Frost material recipe keeps text >= 4.5:1 over extreme white/black backdrops and stays off CPU software-frost.

$commonDir = Join-Path $PSScriptRoot "..\common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")

Describe "Feature 3: Frost Glass Contrast Guard (GPU-first)" {
    $flags = [System.Reflection.BindingFlags]'Public,NonPublic,Static'
    $island = Get-DeskmateType "Island"
    $recipe = Get-DeskmateType "GlassRecipe"
    $kindType = Get-DeskmateType "GlassKind"
    $inkType = Get-DeskmateType "Ink"
    $toneType = Get-DeskmateType "Tone"
    $frost = [System.Enum]::Parse($kindType, "Frost")
    $tintMethod = $recipe.GetMethod("Tint", $flags)
    $over = $inkType.GetMethod("Over", $flags)
    $onGlass = $toneType.GetMethod("OnGlass", [System.Reflection.BindingFlags]'Public,NonPublic,Instance')

    It "Verifies heavy CPU software-frost methods are removed from Island" {
        Assert-Null ($island.GetMethod("FrostLoop", $flags)) "CPU FrostLoop must be removed"
        Assert-Null ($island.GetMethod("ComputeFrostTint", $flags)) "CPU ComputeFrostTint must be removed"
        Assert-Null (Get-DeskmateType "WallBackdrop") "CPU WallBackdrop must be removed"
    }

    It "Verifies dark-mode Frost over pure white backdrop maintains >= 4.5:1 contrast" {
        Reset-DeskmateTheme -Light $false
        $veil = $inkType.GetProperty("Veil").GetValue($null)
        $baseTone = Get-DeskmateStaticField "Ink" "Base"
        $text = $onGlass.Invoke($baseTone, @()).Text
        $t = $tintMethod.Invoke($null, [object[]]@($frost, $veil, [bool]$false, [bool]$true, [bool]$false))
        $surface = $over.Invoke($null, [object[]]@($t, [System.Drawing.Color]::White))
        $ratio = Assert-Contrast $text $surface 4.5 "Dark Frost panel vs white backdrop"
        Assert-True ($ratio -ge 4.5) "Contrast must be >= 4.5:1 (actual: ${ratio}:1)"
    }

    It "Verifies light-mode Frost over pure black backdrop maintains >= 4.5:1 contrast" {
        Reset-DeskmateTheme -Light $true
        $veil = $inkType.GetProperty("Veil").GetValue($null)
        $baseTone = Get-DeskmateStaticField "Ink" "Base"
        $text = $onGlass.Invoke($baseTone, @()).Text
        $t = $tintMethod.Invoke($null, [object[]]@($frost, $veil, [bool]$true, [bool]$true, [bool]$false))
        $surface = $over.Invoke($null, [object[]]@($t, [System.Drawing.Color]::Black))
        $ratio = Assert-Contrast $text $surface 4.5 "Light Frost panel vs black backdrop"
        Assert-True ($ratio -ge 4.5) "Contrast must be >= 4.5:1 (actual: ${ratio}:1)"
    }
}
