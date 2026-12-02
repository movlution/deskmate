# test_s04_frosted_glass.ps1
# Tier 4 scenario S04: GPU-first frosted glass HUD over extreme wallpapers.

$commonDir = Join-Path (Split-Path -Parent $PSScriptRoot) "common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")

Describe "Tier 4 Scenario: S04 Frosted Glass" {
    $flags = [System.Reflection.BindingFlags]'Public,NonPublic,Instance,Static'
    $islandType = Get-DeskmateType "Island"
    $inkType = Get-DeskmateType "Ink"
    $recipe = Get-DeskmateType "GlassRecipe"
    $kindType = Get-DeskmateType "GlassKind"
    $painterType = Get-DeskmateType "Painter"

    BeforeEach {
        Reset-DeskmateTheme -Light $false
    }

    It "keeps on-glass ink readable over white and black wallpapers and caps elevation opacity" {
        $frost = [System.Enum]::Parse($kindType, "Frost")
        $tintMethod = $recipe.GetMethod("Tint", $flags)
        $over = $inkType.GetMethod("Over", $flags)
        $wallpapers = @(
            @{ Name = "white"; Color = [System.Drawing.Color]::White; Light = $false },
            @{ Name = "black"; Color = [System.Drawing.Color]::Black; Light = $true }
        )
        foreach ($wall in $wallpapers) {
            Reset-DeskmateTheme -Light $wall.Light
            $veil = $inkType.GetProperty("Veil").GetValue($null)
            $base = Get-DeskmateStaticField "Ink" "Base"
            $tintColor = $tintMethod.Invoke($null, [object[]]@($frost, $veil, [bool]$wall.Light, [bool]$true, [bool]$false))
            $surface = $over.Invoke($null, @($tintColor, $wall.Color))
            $glass = (Get-DeskmateType "Tone").GetMethod("OnGlass", $flags).Invoke($base, @())
            $textRatio = Get-DeskmateContrast $glass.Text $surface
            Assert-True ($textRatio -ge 4.5) "On-glass text over $($wall.Name) is $textRatio, expected >= 4.5:1"
        }

        $shadowLayers = $islandType.GetMethod("ShadowLayers", $flags)
        $painter = [Activator]::CreateInstance($painterType, $true)
        $bmp = New-Object System.Drawing.Bitmap 200, 120
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try {
            $painter.G = $g
            $painter.T = (Get-DeskmateStaticField "Ink" "Base")
            $painter.Alpha = 1
            $painter.HalfPx = 0.5
            [void]$shadowLayers.Invoke($null, @($painter, [System.Drawing.RectangleF](New-Object System.Drawing.RectangleF 50, 30, 100, 40), [single]20, [single]0.45))
            $maxAlpha = 0
            for ($y = 0; $y -lt $bmp.Height; $y++) {
                for ($x = 0; $x -lt $bmp.Width; $x++) {
                    $a = $bmp.GetPixel($x, $y).A
                    if ($a -gt $maxAlpha) { $maxAlpha = $a }
                }
            }
            Assert-True ($maxAlpha -gt 0) "The elevation shadow must render at least one visible layer"
            Assert-True ($maxAlpha -le 60) "Glass elevation shadow alpha $maxAlpha must stay at or below H=60"
        }
        finally {
            $g.Dispose()
            $bmp.Dispose()
            $painter.Dispose()
        }
    }
}
