# test_b03_frost_wallpapers.ps1
# Boundary & Corner Case Tests for Feature 3: GPU-First Frost Glass Wallpaper Boundaries

$commonDir = Join-Path (Split-Path -Parent $PSScriptRoot) "common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")

Describe "Tier 2 Boundary Suite: Feature 3 - Frost Glass Wallpaper Boundaries" {
    $flags = [System.Reflection.BindingFlags]'Public,NonPublic,Static'
    $recipe = Get-DeskmateType "GlassRecipe"
    $kindType = Get-DeskmateType "GlassKind"
    $inkType = Get-DeskmateType "Ink"
    $toneType = Get-DeskmateType "Tone"
    $frost = [System.Enum]::Parse($kindType, "Frost")
    $tintMethod = $recipe.GetMethod("Tint", $flags)
    $over = $inkType.GetMethod("Over", $flags)
    $onGlass = $toneType.GetMethod("OnGlass", [System.Reflection.BindingFlags]'Public,NonPublic,Instance')

    It "Keeps Frost text readable over pure white, pure black, and saturated wallpapers" {
        $backdrops = @(
            [System.Drawing.Color]::White,
            [System.Drawing.Color]::Black,
            [System.Drawing.Color]::FromArgb(255, 255, 230, 0),
            [System.Drawing.Color]::FromArgb(255, 0, 120, 255)
        )
        foreach ($light in @($false, $true)) {
            Reset-DeskmateTheme -Light $light
            $veil = $inkType.GetProperty("Veil").GetValue($null)
            $base = Get-DeskmateStaticField "Ink" "Base"
            $text = $onGlass.Invoke($base, @()).Text
            $t = $tintMethod.Invoke($null, [object[]]@($frost, $veil, [bool]$light, [bool]$true, [bool]$false))
            foreach ($bg in $backdrops) {
                $surface = $over.Invoke($null, [object[]]@($t, $bg))
                $ratio = Get-DeskmateContrast $text $surface
                Assert-True ($ratio -ge 4.5) "Frost contrast over $bg (light=$light) must be >= 4.5:1 (actual: $([Math]::Round($ratio, 2)))"
            }
        }
    }
}
