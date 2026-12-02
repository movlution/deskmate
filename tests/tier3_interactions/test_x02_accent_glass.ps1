# test_x02_accent_glass.ps1
# Tier 3 pairwise: GPU-first glass materials and palette floors.

$commonDir = Join-Path (Split-Path -Parent $PSScriptRoot) "common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")

Describe "Tier 3 Pairwise: Accent x Glass" {
    $flags = [System.Reflection.BindingFlags]'Public,NonPublic,Instance,Static'
    $islandType = Get-DeskmateType "Island"
    $inkType = Get-DeskmateType "Ink"
    $recipe = Get-DeskmateType "GlassRecipe"
    $kindType = Get-DeskmateType "GlassKind"
    $toneType = Get-DeskmateType "Tone"
    $derive = $islandType.GetMethod("DerivePalette", $flags)
    $tintMethod = $recipe.GetMethod("Tint", $flags)
    $over = $inkType.GetMethod("Over", $flags)

    BeforeEach {
        Reset-DeskmateTheme -Light $false
    }

    It "keeps on-glass ink readable over pure white and pure black wallpapers" {
        $frost = [System.Enum]::Parse($kindType, "Frost")
        $liquid = [System.Enum]::Parse($kindType, "Liquid")
        $wallpapers = @(
            @{ Name = "white"; Color = [System.Drawing.Color]::White; Light = $false },
            @{ Name = "black"; Color = [System.Drawing.Color]::Black; Light = $true }
        )
        foreach ($wall in $wallpapers) {
            Reset-DeskmateTheme -Light $wall.Light
            $veil = $inkType.GetProperty("Veil").GetValue($null)
            $base = Get-DeskmateStaticField "Ink" "Base"
            $glass = $toneType.GetMethod("OnGlass", $flags).Invoke($base, @())
            foreach ($kind in @($frost, $liquid)) {
                $tintColor = $tintMethod.Invoke($null, [object[]]@($kind, $veil, [bool]$wall.Light, [bool]$true, [bool]$false))
                $surface = $over.Invoke($null, @($tintColor, $wall.Color))
                $textRatio = Get-DeskmateContrast $glass.Text $surface
                Assert-True ($textRatio -ge 4.5) "On-glass $kind primary ink over $($wall.Name) is $textRatio, expected >= 4.5"
            }
        }
    }

    It "keeps derived palette ink above the accent-aware glass floors" {
        $cases = @(
            @{ Bg = [System.Drawing.ColorTranslator]::FromHtml("#101820"); Text = [System.Drawing.ColorTranslator]::FromHtml("#202830"); Accent = [System.Drawing.ColorTranslator]::FromHtml("#FFD24A"); Wall = [System.Drawing.Color]::Black; Light = $false },
            @{ Bg = [System.Drawing.ColorTranslator]::FromHtml("#F5F5F5"); Text = [System.Drawing.ColorTranslator]::FromHtml("#F0F0F0"); Accent = [System.Drawing.ColorTranslator]::FromHtml("#FFFF00"); Wall = [System.Drawing.Color]::White; Light = $true }
        )
        foreach ($c in $cases) {
            $derived = $derive.Invoke($null, @($c.Bg, $c.Text, $c.Accent))
            $bgCol = [System.Drawing.ColorTranslator]::FromHtml($derived["bg"])
            $textCol = [System.Drawing.ColorTranslator]::FromHtml($derived["text"])
            $textRatio = Get-DeskmateContrast $textCol $bgCol
            Assert-True ($textRatio -ge 4.5) "Derived text contrast $textRatio must be >= 4.5"
        }
    }
}
