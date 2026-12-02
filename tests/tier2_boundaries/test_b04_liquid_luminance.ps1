# test_b04_liquid_luminance.ps1
# Boundary & Corner Case Tests for Feature 4: GPU-First Glass Saturation & Blur Clamping Boundaries

$commonDir = Join-Path (Split-Path -Parent $PSScriptRoot) "common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")

Describe "Tier 2 Boundary Suite: Feature 4 - Glass Recipe Boundaries" {
    $flags = [System.Reflection.BindingFlags]'Public,NonPublic,Static'
    $recipe = Get-DeskmateType "GlassRecipe"
    $kindType = Get-DeskmateType "GlassKind"
    $sat = $recipe.GetMethod("Saturate", $flags)
    $blur = $recipe.GetMethod("Blur", $flags)

    It "Clamps Saturate outputs cleanly within 0..255 for extreme factors" {
        $c = [System.Drawing.Color]::FromArgb(255, 220, 60, 40)
        foreach ($factor in @(0.0, 0.5, 1.0, 2.0, 10.0)) {
            $res = $sat.Invoke($null, [object[]]@($c, [float]$factor))
            Assert-InRange ([int]$res.R) 0 255 "Red must stay in byte range"
            Assert-InRange ([int]$res.G) 0 255 "Green must stay in byte range"
            Assert-InRange ([int]$res.B) 0 255 "Blue must stay in byte range"
        }
    }

    It "Caps GPU blur at 28 px even at extreme DPI scales" {
        foreach ($name in @("Clear", "Liquid", "Frost", "Calm")) {
            $k = [System.Enum]::Parse($kindType, $name)
            $b = $blur.Invoke($null, [object[]]@($k, [bool]$true, [bool]$true, [float]4.0))
            Assert-True ($b -le 28.0) "Blur for $name at 4x scale must stay capped <= 28 px (actual: $b)"
        }
    }
}
