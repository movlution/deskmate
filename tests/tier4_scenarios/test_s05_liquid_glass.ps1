# test_s05_liquid_glass.ps1
# Tier 4 scenario S05: GPU-first liquid-glass contrast and vividness.

$commonDir = Join-Path (Split-Path -Parent $PSScriptRoot) "common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")

Describe "Tier 4 Scenario: S05 Liquid Glass" {
    $flags = [System.Reflection.BindingFlags]'Public,NonPublic,Instance,Static'
    $inkType = Get-DeskmateType "Ink"
    $recipe = Get-DeskmateType "GlassRecipe"
    $kindType = Get-DeskmateType "GlassKind"
    $compGlass = Get-DeskmateType "CompGlass"

    BeforeEach {
        Reset-DeskmateTheme -Light $false
    }

    It "preserves vivid Liquid GPU spec and readable contrast in both light and dark modes" {
        $liquid = [System.Enum]::Parse($kindType, "Liquid")
        $specMethod = $compGlass.GetMethod("Spec", $flags)
        $over = $inkType.GetMethod("Over", $flags)
        foreach ($light in @($false, $true)) {
            Reset-DeskmateTheme -Light $light
            $spec = $specMethod.Invoke($null, [object[]]@($liquid, [bool]$true, [float]1.0, [float]1.0, [bool]$false))
            Assert-True ($spec.Saturation -ge 1.5) "Liquid GPU saturation must stay vivid (actual: $($spec.Saturation))"
            Assert-True ($spec.Blur -le 28.0) "Liquid GPU blur must stay <= 28 px (actual: $($spec.Blur))"

            $base = Get-DeskmateStaticField "Ink" "Base"
            $glass = (Get-DeskmateType "Tone").GetMethod("OnGlass", $flags).Invoke($base, @())
            $backdrop = if ($light) { [System.Drawing.Color]::Black } else { [System.Drawing.Color]::White }
            $surface = $over.Invoke($null, @($spec.Tint, $backdrop))
            $ratio = Get-DeskmateContrast $glass.Text $surface
            Assert-True ($ratio -ge 4.5) "Liquid text contrast over $backdrop (light=$light) must be >= 4.5:1 (actual: $([Math]::Round($ratio, 2)))"
        }
    }
}
