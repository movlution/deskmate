# test_f04_liquid_glass.ps1
# Feature 4: GPU-First Glass Material Specs (Liquid, Clear, Calm, Frost)
# Verifies GPU CompGlass specs, contrast floors over extreme backdrops, and bounded GPU blur budget (<= 28 px).

$commonDir = Join-Path $PSScriptRoot "..\common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")

Describe "Feature 4: GPU-First Glass Material Specs" {
    $flags = [System.Reflection.BindingFlags]'Public,NonPublic,Static'
    $island = Get-DeskmateType "Island"
    $compGlass = Get-DeskmateType "CompGlass"
    $recipe = Get-DeskmateType "GlassRecipe"
    $glassKind = Get-DeskmateType "GlassKind"
    $inkType = Get-DeskmateType "Ink"
    $toneType = Get-DeskmateType "Tone"
    $spec = $compGlass.GetMethod("Spec", $flags)
    $specClear = $compGlass.GetMethod("SpecClear", $flags)
    $tintMethod = $recipe.GetMethod("Tint", $flags)
    $over = $inkType.GetMethod("Over", $flags)
    $onGlass = $toneType.GetMethod("OnGlass", [System.Reflection.BindingFlags]'Public,NonPublic,Instance')

    It "Verifies heavy CPU pixel passes are removed" {
        Assert-Null ($island.GetMethod("LiquidPass", $flags)) "CPU LiquidPass must be removed"
        Assert-Null ($island.GetMethod("CalmPass", $flags)) "CPU CalmPass must be removed"
        Assert-Null ($island.GetMethod("ClearPass", $flags)) "CPU ClearPass must be removed"
    }

    It "Verifies Liquid Glass keeps >= 4.5:1 contrast over worst-case white/black backdrops" {
        $liquid = [System.Enum]::Parse($glassKind, "Liquid")
        foreach ($light in @($false, $true)) {
            Reset-DeskmateTheme -Light $light
            $veil = $inkType.GetProperty("Veil").GetValue($null)
            $baseTone = Get-DeskmateStaticField "Ink" "Base"
            $text = $onGlass.Invoke($baseTone, @()).Text
            $backdrop = if ($light) { [System.Drawing.Color]::Black } else { [System.Drawing.Color]::White }
            $t = $tintMethod.Invoke($null, [object[]]@($liquid, $veil, [bool]$light, [bool]$true, [bool]$false))
            $surface = $over.Invoke($null, [object[]]@($t, $backdrop))
            $ratio = Assert-Contrast $text $surface 4.5 "Liquid Glass contrast (light=$light)"
            Assert-True ($ratio -ge 4.5) "Contrast ratio must be >= 4.5:1 (actual: ${ratio}:1)"
        }
    }

    It "Verifies Clear material stays thinner than Liquid while blurring more of the backdrop" {
        Reset-DeskmateTheme -Light $false
        $liquidArgs = [object[]]@([System.Enum]::Parse($glassKind, "Liquid"), [bool]$false, [float]1.0, [float]1.0, [bool]$false)
        $clearArgs = [object[]]@([bool]$false, [float]1.0, [float]1.0, [bool]$false)
        $liquidSpec = $spec.Invoke($null, $liquidArgs)
        $clearSpec = $specClear.Invoke($null, $clearArgs)

        Assert-NotNull $liquidSpec "Liquid Spec must exist"
        Assert-NotNull $clearSpec "Clear Spec must exist"
        Assert-True ($clearSpec.Tint.A -lt $liquidSpec.Tint.A) "Clear veil ($($clearSpec.Tint.A)) must be thinner than Liquid ($($liquidSpec.Tint.A))"
        Assert-True ($clearSpec.Tint.A -le 72) "Island Clear veil must stay at or below 72/255 (actual: $($clearSpec.Tint.A))"
        Assert-True ($clearSpec.Blur -gt $liquidSpec.Blur) "Clear must blur more than Liquid (clear $($clearSpec.Blur), liquid $($liquidSpec.Blur))"
        Assert-True ($clearSpec.Blur -le 28.0) "Clear GPU blur must stay capped at <= 28 px (actual: $($clearSpec.Blur))"
        Assert-True ($clearSpec.Saturation -ge 1.2) "Clear must keep backdrop colour alive (actual: $($clearSpec.Saturation))"
    }

    It "Verifies Calm sits between Clear and Frost, mutes the backdrop, and carries no sheen" {
        Reset-DeskmateTheme -Light $false
        $calm = [System.Enum]::Parse($glassKind, "Calm")
        $alpha = $recipe.GetMethod("TintAlpha")
        $a = { param($k) $alpha.Invoke($null, [object[]]@([System.Enum]::Parse($glassKind, $k), [bool]$false, [bool]$true, [bool]$false)) }
        Assert-True ((& $a "Calm") -gt (& $a "Clear")) "Calm panel veil must be denser than Clear"
        Assert-True ((& $a "Calm") -lt (& $a "Frost")) "Calm panel veil must be thinner than Frost"
        Assert-True ($recipe.GetMethod("Saturation").Invoke($null, @($calm)) -lt 1.0) "Calm must mute, not boost, the backdrop"
        Assert-Equal 0 ($recipe.GetMethod("Sheen").Invoke($null, [object[]]@($calm, [bool]$false))) "Calm dark must carry no sheen"
        Assert-Equal 0 ($recipe.GetMethod("Sheen").Invoke($null, [object[]]@($calm, [bool]$true))) "Calm light must carry no sheen"
    }

    It "Verifies GPU blur stays capped at <= 28 px across all materials and DPI scales" {
        $blurMethod = $recipe.GetMethod("Blur", $flags)
        foreach ($name in @("Clear", "Liquid", "Frost", "Calm", "Solid")) {
            $k = [System.Enum]::Parse($glassKind, $name)
            foreach ($scale in @(1.0, 1.5, 2.0)) {
                $b = $blurMethod.Invoke($null, [object[]]@($k, [bool]$true, [bool]$true, [float]$scale))
                Assert-True ($b -le 28.0) "Blur for $name at scale $scale must stay <= 28 px (actual: $b)"
            }
        }
    }
}
