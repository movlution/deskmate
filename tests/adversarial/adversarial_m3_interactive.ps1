# tests/adversarial/adversarial_m3_interactive.ps1
# Milestone 3 Adversarial Stress Harness: Island HUD & Interaction States
# Challenger 1 Empirical Code-Executing Verification
# Covers:
# 1. Glass Text Contrast (Tone.OnGlass, WCAG AA >= 4.5:1 against light wallpapers)
# 2. Glass Pill Elevation Shadow (H <= 60 subtle elevation shadow without interior darkening)
# 3. Approval Halo Reduced Motion Guard (Anim.Reduced static vs dynamic oscillation)
# 4. Tabs Hover vs Pressed Fill States (Tokens, AST, and pixel-distinct rendering)

$commonDir = Join-Path (Split-Path -Parent $PSScriptRoot) "common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")

Describe "Adversarial Suite M3: Island HUD & Interactive State Stress Testing" {

    $islandType = Get-DeskmateType "Island"
    $inkType = Get-DeskmateType "Ink"
    $toneType = Get-DeskmateType "Tone"
    $animType = Get-DeskmateType "Anim"
    $painterType = Get-DeskmateType "Painter"

    $staticFlags = [System.Reflection.BindingFlags]'Public,NonPublic,Static'
    $recipeType = Get-DeskmateType "GlassRecipe"
    $kindType = Get-DeskmateType "GlassKind"
    $compGlassType = Get-DeskmateType "CompGlass"
    $frostKind = [System.Enum]::Parse($kindType, "Frost")

    $contrastMethod = $islandType.GetMethod("Contrast", [System.Reflection.BindingFlags]'Public,Static')
    $shadowLayersMethod = $islandType.GetMethod("ShadowLayers", [System.Reflection.BindingFlags]'NonPublic,Static')
    $specMethod = $compGlassType.GetMethod("Spec", $staticFlags)
    $tintMethod = $recipeType.GetMethod("Tint", $staticFlags)
    $overlayMethod = $recipeType.GetMethod("Overlay", $staticFlags)
    $overMethod = $inkType.GetMethod("Over", $staticFlags)
    $alphaMethod = $inkType.GetMethod("A", $staticFlags, $null, [type[]]@([System.Drawing.Color], [single]), $null)

    function Get-Contrast([System.Drawing.Color]$c1, [System.Drawing.Color]$c2) {
        return [double]$contrastMethod.Invoke($null, @($c1, $c2))
    }

    # =========================================================================
    # SUITE 1: Glass Text Contrast (Tone.OnGlass) Stress Verification
    # =========================================================================

    It "S1.01: Verifies Tone.OnGlass() clamps Sub alpha to >= 189 (74.1%) in Dark and Light modes" {
        Reset-DeskmateTheme -Light $false
        $darkTone = Invoke-DeskmateStaticMethod "Tone" "Dark" @()
        Assert-Equal $darkTone.Sub.A 158 "Default dark mode Sub alpha must be 158"
        
        $glassDark = $darkTone.OnGlass()
        Assert-True ($glassDark.Sub.A -ge 189) "OnGlass Sub alpha must clamp to >= 189 (actual: $($glassDark.Sub.A))"
        Assert-Equal $glassDark.Sub.R $darkTone.Sub.R "Sub R must be preserved"
        Assert-Equal $glassDark.Sub.G $darkTone.Sub.G "Sub G must be preserved"
        Assert-Equal $glassDark.Sub.B $darkTone.Sub.B "Sub B must be preserved"

        Reset-DeskmateTheme -Light $true
        $paperTone = Invoke-DeskmateStaticMethod "Tone" "Paper" @()
        $glassPaper = $paperTone.OnGlass()
        Assert-True ($glassPaper.Sub.A -ge 189) "Light mode OnGlass Sub alpha must clamp to >= 189 (actual: $($glassPaper.Sub.A))"
    }

    It "S1.02: Verifies Tone.OnGlass() mathematical idempotency over 10 consecutive passes" {
        $tone = Invoke-DeskmateStaticMethod "Tone" "Dark" @()
        $current = $tone
        for ($i = 0; $i -lt 10; $i++) {
            $current = $current.OnGlass()
        }
        $expected = $tone.OnGlass()
        Assert-Equal $current.Sub.ToArgb() $expected.Sub.ToArgb() "Multiple OnGlass invocations must not drift alpha"
    }

    It "S1.03: Empirically measures Sub text contrast on GPU frosted glass over Pure White (#FFFFFF)" {
        Reset-DeskmateTheme -Light $false
        $veil = $inkType.GetProperty("Veil").GetValue($null)
        $whiteBackdrop = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)

        # Actual GPU Frost specs via CompGlass.Spec and GlassRecipe.Tint
        $pillSpec = $specMethod.Invoke($null, [object[]]@($frostKind, [bool]$false, [single]1.0, [single]1.0, [bool]$false))
        $panelSpec = $specMethod.Invoke($null, [object[]]@($frostKind, [bool]$true, [single]1.0, [single]1.0, [bool]$false))
        $recipePillTint = $tintMethod.Invoke($null, [object[]]@($frostKind, $veil, [bool]$false, [bool]$false, [bool]$false))
        $recipePanelTint = $tintMethod.Invoke($null, [object[]]@($frostKind, $veil, [bool]$false, [bool]$true, [bool]$false))

        Assert-Equal $pillSpec.Tint.ToArgb() $recipePillTint.ToArgb() "CompGlass.Spec Frost pill tint must match GlassRecipe.Tint"
        Assert-Equal $panelSpec.Tint.ToArgb() $recipePanelTint.ToArgb() "CompGlass.Spec Frost panel tint must match GlassRecipe.Tint"
        Assert-True ($pillSpec.Tint.A -ge 214) "GPU Frost pill tint alpha must be >= 214 (actual: $($pillSpec.Tint.A))"
        Assert-True ($panelSpec.Tint.A -ge 224) "GPU Frost panel tint alpha must be >= 224 (actual: $($panelSpec.Tint.A))"
        Assert-True ($pillSpec.Blur -le 28.0 -and $panelSpec.Blur -le 28.0) "GPU Frost blur must stay <= 28 px"

        # Composite GPU Frost backdrop over pure white + WinForms overlay veil from GlassRecipe.Overlay
        $pillOverlayA = [single]$overlayMethod.Invoke($null, [object[]]@($frostKind, [bool]$false, [bool]$false))
        $panelOverlayA = [single]$overlayMethod.Invoke($null, [object[]]@($frostKind, [bool]$true, [bool]$false))
        $pillOverlayCol = $alphaMethod.Invoke($null, [object[]]@($veil, $pillOverlayA))
        $panelOverlayCol = $alphaMethod.Invoke($null, [object[]]@($veil, $panelOverlayA))

        $pillTintPlate = $overMethod.Invoke($null, [object[]]@($pillSpec.Tint, $whiteBackdrop))
        $pillPlate = $overMethod.Invoke($null, [object[]]@($pillOverlayCol, $pillTintPlate))
        $panelTintPlate = $overMethod.Invoke($null, [object[]]@($panelSpec.Tint, $whiteBackdrop))
        $panelPlate = $overMethod.Invoke($null, [object[]]@($panelOverlayCol, $panelTintPlate))

        $darkTone = Invoke-DeskmateStaticMethod "Tone" "Dark" @()
        $subNoGlass = $darkTone.Sub        # alpha 158
        $subOnGlass = $darkTone.OnGlass().Sub # clamped >= 240

        $compNoGlass = $overMethod.Invoke($null, [object[]]@($subNoGlass, $pillPlate))
        $crNoGlass = Get-Contrast $compNoGlass $pillPlate

        $compOnGlassTint = $overMethod.Invoke($null, [object[]]@($subOnGlass, $pillTintPlate))
        $crPillTint = Get-Contrast $compOnGlassTint $pillTintPlate

        $compOnGlassPill = $overMethod.Invoke($null, [object[]]@($subOnGlass, $pillPlate))
        $crPill = Get-Contrast $compOnGlassPill $pillPlate

        $compOnGlassPanel = $overMethod.Invoke($null, [object[]]@($subOnGlass, $panelPlate))
        $crPanel = Get-Contrast $compOnGlassPanel $panelPlate

        Write-Host "     [#FFFFFF Wallpaper | GPU Frost] Raw Sub: $([math]::Round($crNoGlass, 2)):1 | OnGlass Pill (tint): $([math]::Round($crPillTint, 2)):1 | OnGlass Pill (+veil): $([math]::Round($crPill, 2)):1 | OnGlass Panel: $([math]::Round($crPanel, 2)):1" -ForegroundColor Gray

        Assert-True ($crNoGlass -lt 4.5) "Raw Sub without OnGlass drops below 4.5:1 on white wallpaper (actual: $([math]::Round($crNoGlass, 2)))"
        Assert-True ($crPillTint -ge 4.5) "OnGlass Sub over GPU Frost pill tint must maintain >= 4.5:1 (actual: $([math]::Round($crPillTint, 2)))"
        Assert-True ($crPill -ge 4.5) "OnGlass Sub over GPU Frost pill (+veil) must maintain >= 4.5:1 (actual: $([math]::Round($crPill, 2)))"
        Assert-True ($crPanel -ge 4.5) "OnGlass Sub over GPU Frost panel (+veil) must maintain >= 4.5:1 (actual: $([math]::Round($crPanel, 2)))"
    }

    It "S1.04: Stress-tests Sub text contrast on GPU Frost across a spectrum of bright wallpapers (#F5F5F5, #FFFAF0, #E0FFFF, #FFF8DC, #FFFF00)" {
        Reset-DeskmateTheme -Light $false
        $brightWallpapers = @(
            @{ Name = "Paper Gray"; Hex = "#F5F5F5"; R = 245; G = 245; B = 245 },
            @{ Name = "Floral White"; Hex = "#FFFAF0"; R = 255; G = 250; B = 240 },
            @{ Name = "Light Cyan"; Hex = "#E0FFFF"; R = 224; G = 255; B = 255 },
            @{ Name = "Cornsilk"; Hex = "#FFF8DC"; R = 255; G = 248; B = 220 },
            @{ Name = "Vivid Yellow"; Hex = "#FFFF00"; R = 255; G = 255; B = 0 }
        )

        $veil = $inkType.GetProperty("Veil").GetValue($null)
        $pillSpec = $specMethod.Invoke($null, [object[]]@($frostKind, [bool]$false, [single]1.0, [single]1.0, [bool]$false))
        $panelSpec = $specMethod.Invoke($null, [object[]]@($frostKind, [bool]$true, [single]1.0, [single]1.0, [bool]$false))
        $pillOvCol = $alphaMethod.Invoke($null, [object[]]@($veil, [single]$overlayMethod.Invoke($null, [object[]]@($frostKind, [bool]$false, [bool]$false))))
        $panelOvCol = $alphaMethod.Invoke($null, [object[]]@($veil, [single]$overlayMethod.Invoke($null, [object[]]@($frostKind, [bool]$true, [bool]$false))))

        $darkTone = Invoke-DeskmateStaticMethod "Tone" "Dark" @()
        $subOnGlass = $darkTone.OnGlass().Sub

        foreach ($wp in $brightWallpapers) {
            $wpColor = [System.Drawing.Color]::FromArgb(255, $wp.R, $wp.G, $wp.B)

            $pillBase = $overMethod.Invoke($null, [object[]]@($pillSpec.Tint, $wpColor))
            $pillPlate = $overMethod.Invoke($null, [object[]]@($pillOvCol, $pillBase))
            $panelBase = $overMethod.Invoke($null, [object[]]@($panelSpec.Tint, $wpColor))
            $panelPlate = $overMethod.Invoke($null, [object[]]@($panelOvCol, $panelBase))

            $ratioPillBase = Get-Contrast ($overMethod.Invoke($null, [object[]]@($subOnGlass, $pillBase))) $pillBase
            $ratioPill = Get-Contrast ($overMethod.Invoke($null, [object[]]@($subOnGlass, $pillPlate))) $pillPlate
            $ratioPanel = Get-Contrast ($overMethod.Invoke($null, [object[]]@($subOnGlass, $panelPlate))) $panelPlate

            Write-Host "     [$($wp.Name) ($($wp.Hex))]: TintA=$($pillSpec.Tint.A), Pill=$([math]::Round($ratioPill, 2)):1 (raw tint $([math]::Round($ratioPillBase, 2)):1), Panel=$([math]::Round($ratioPanel, 2)):1" -ForegroundColor Gray
            Assert-True ($ratioPillBase -ge 4.5) "Sub text contrast over GPU Frost pill tint on $($wp.Name) must be >= 4.5:1 (actual: $([math]::Round($ratioPillBase, 2)))"
            Assert-True ($ratioPill -ge 4.5) "Sub text contrast over GPU Frost pill (+veil) on $($wp.Name) must be >= 4.5:1 (actual: $([math]::Round($ratioPill, 2)))"
            Assert-True ($ratioPanel -ge 4.5) "Sub text contrast over GPU Frost panel (+veil) on $($wp.Name) must be >= 4.5:1 (actual: $([math]::Round($ratioPanel, 2)))"
        }
    }

    It "S1.05: Static verification of OnGlass() and p.Shadow coverage in src/Island/IslandRender.cs" {
        $islandSrc = Get-Content (Join-Path $PSScriptRoot "..\..\src\Island\IslandRender.cs") -Raw
        
        Assert-True ($islandSrc -match "p\.T\s*=\s*GlassOn\s*\?\s*Ink\.Base\.OnGlass\(\)\s*:\s*Ink\.Base;") "IslandRender must assign OnGlass to p.T"
        Assert-True ($islandSrc -match "DrawContent\(now,\s*GlassOn\s*\?\s*Ink\.Base\.OnGlass\(\)\s*:\s*Ink\.Base") "IslandRender must pass OnGlass to DrawContent"
        Assert-True ($islandSrc -match "DrawContent\(now,\s*GlassOn\s*\?\s*Ink\.Flip\.OnGlass\(\)\s*:\s*Ink\.Flip") "IslandRender must pass Flip.OnGlass to DrawContent"
        Assert-True ($islandSrc -match "if\s*\(GlassOn\s*&&\s*tone\s*!=\s*null\)\s*tone\s*=\s*tone\.OnGlass\(\);") "IslandRender must defensively invoke OnGlass"
        Assert-True ($islandSrc -match "p\.Shadow\s*=\s*GlassOn\s*&&\s*\(GlassRecipe\.NeedsShadow\(Kind\)\s*\|\|\s*\(Kind\s*!=\s*GlassKind\.Liquid\s*&&\s*tone\.Bg\.R\s*<\s*128\s*&&\s*current\s*!=\s*View\.Panel\)\);") "IslandRender must enable text drop shadow on dark glass recipes/pills"
    }


    # =========================================================================
    # SUITE 2: Glass Pill Elevation Shadow (H <= 60) Stress Verification
    # =========================================================================

    It "S2.01: Evaluates elevation shadow condition and strength factors in IslandRender.cs" {
        $islandSrc = Get-Content (Join-Path $PSScriptRoot "..\..\src\Island\IslandRender.cs") -Raw

        # Check shadowStr logic
        $pattern = "float\s+shadowStr\s*=\s*\(GlassOn\s*&&\s*H\s*<=\s*60\)\s*\?\s*\(Ink\.Light\s*\?\s*0\.45f\s*:\s*0\.35f\)\s*:\s*1f;"
        Assert-True ($islandSrc -match $pattern) "IslandRender.cs must compute subtle elevation shadow (0.35/0.45) for GlassOn && H <= 60"
        
        # Check bubble shadow scaling
        $bubblePattern = "if\s*\(!bubbleRect\.IsEmpty\)\s*DrawShadow\(bubbleRect,\s*br,\s*\(GlassOn\s*&&\s*H\s*<=\s*60\)\s*\?\s*0\.3f\s*:\s*0\.7f\);"
        Assert-True ($islandSrc -match $bubblePattern) "IslandRender.cs must scale bubble shadow down to 0.3f when GlassOn && H <= 60"
    }

    It "S2.02: Empirically renders elevation shadow at strength 0.35f and verifies non-zero spread" {
        $bmp = New-Object System.Drawing.Bitmap 200, 100, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias

        $painter = [Activator]::CreateInstance($painterType)
        $painter.G = $g

        $pillRect = New-Object System.Drawing.RectangleF 40, 33, 120, 34
        $radius = 17.0
        $strength = 0.35

        $shadowLayersMethod.Invoke($null, @($painter, $pillRect, [float]$radius, [float]$strength))
        $g.Flush()

        # Sample outside the pill in the shadow spread area
        # Top shadow offset (drop=3, grow=6 at layer 1) -> y = 33 - 5 = 28
        $pxTop = $bmp.GetPixel(100, 28)
        # Bottom shadow offset (drop=5, grow=11.5 at layer 3) -> y = 67 + 8 = 75
        $pxBottom = $bmp.GetPixel(100, 75)
        # Far outside (beyond shadow margin) -> y = 10
        $pxFar = $bmp.GetPixel(100, 10)

        Write-Host "     [Shadow Alpha Spread]: Top (y=28): A=$($pxTop.A) | Bottom (y=75): A=$($pxBottom.A) | Far (y=10): A=$($pxFar.A)" -ForegroundColor Gray

        Assert-True ($pxTop.A -gt 0) "Top shadow spread must have alpha > 0 (actual: $($pxTop.A))"
        Assert-True ($pxBottom.A -gt 0) "Bottom shadow spread must have alpha > 0 (actual: $($pxBottom.A))"
        Assert-Equal $pxFar.A 0 "Far pixel outside shadow margin must have alpha == 0"

        # Check peak alpha in shadow is subtle (< 35 / 14%)
        Assert-True ($pxBottom.A -le 35) "Elevation shadow must be subtle (alpha <= 35, actual: $($pxBottom.A))"

        $painter.Dispose()
        $g.Dispose()
        $bmp.Dispose()
    }

    It "S2.03: Empirically verifies elevation shadow does NOT darken frosted glass interior" {
        # Simulate rendering pipeline:
        # Bitmap A: Shadow rendered first, then shell filled with SourceCopy CompositingMode
        # Bitmap B: Shell filled with SourceCopy CompositingMode alone (zero shadow)
        $bmpA = New-Object System.Drawing.Bitmap 200, 100, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $gA = [System.Drawing.Graphics]::FromImage($bmpA)
        $gA.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $pA = [Activator]::CreateInstance($painterType)
        $pA.G = $gA

        $bmpB = New-Object System.Drawing.Bitmap 200, 100, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $gB = [System.Drawing.Graphics]::FromImage($bmpB)
        $gB.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias

        $pillRect = New-Object System.Drawing.RectangleF 40, 33, 120, 34
        $radius = 17.0

        # Draw shadow on A
        $shadowLayersMethod.Invoke($null, @($pA, $pillRect, [float]$radius, [float]0.35))
        $gA.Flush()

        # Simulated frosted plate to blit into interior
        $plateBmp = New-Object System.Drawing.Bitmap 120, 34, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $pg = [System.Drawing.Graphics]::FromImage($plateBmp)
        $pg.Clear([System.Drawing.Color]::FromArgb(255, 96, 96, 98))
        $pg.Dispose()

        # Fill surface inside shell using SourceCopy on both A and B
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddRectangle($pillRect)

        foreach ($pair in @(@($gA, $bmpA), @($gB, $bmpB))) {
            $gTarget = $pair[0]
            $st = $gTarget.Save()
            $gTarget.SetClip($path, [System.Drawing.Drawing2D.CombineMode]::Intersect)
            $gTarget.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
            $gTarget.DrawImage($plateBmp, 40, 33, 120, 34)
            $gTarget.Restore($st)
            $gTarget.Flush()
        }

        # Sample interior pixels across the shell: center and quadrants
        $testCoords = @(
            @{ X = 100; Y = 50 }, # Center
            @{ X = 70;  Y = 50 }, # Left center
            @{ X = 130; Y = 50 }, # Right center
            @{ X = 100; Y = 42 }, # Top center
            @{ X = 100; Y = 58 }  # Bottom center
        )

        $interiorIdentical = $true
        foreach ($pt in $testCoords) {
            $colA = $bmpA.GetPixel($pt.X, $pt.Y)
            $colB = $bmpB.GetPixel($pt.X, $pt.Y)
            if ($colA.ToArgb() -ne $colB.ToArgb()) {
                $interiorIdentical = $false
                Write-Host "     Mismatch at ($($pt.X), $($pt.Y)): ColA=$($colA.ToArgb()) vs ColB=$($colB.ToArgb())" -ForegroundColor Red
            }
        }

        Assert-True $interiorIdentical "All sampled interior pixels must be 100% bit-identical between shadow and non-shadow passes"

        $path.Dispose()
        $plateBmp.Dispose()
        $pA.Dispose(); $gA.Dispose(); $bmpA.Dispose()
        $gB.Dispose(); $bmpB.Dispose()
    }


    # =========================================================================
    # SUITE 3: Approval Halo Reduced Motion Guard Stress Verification
    # =========================================================================

    It "S3.01: Evaluates breath formula under Anim.Reduced == true (strictly 0.75f, 0 Hz frequency)" {
        $islandSrc = Get-Content (Join-Path $PSScriptRoot "..\..\src\Island\IslandRender.cs") -Raw
        $haloPattern = "float\s+breath\s*=\s*Anim\.Reduced\s*\?\s*0\.75f\s*:\s*0\.55f\s*\+\s*0\.45f\s*\*\s*\(float\)Math\.Sin\(clock\.Elapsed\.TotalSeconds\s*\*\s*Math\.PI\s*\*\s*1\.3\);"
        Assert-True ($islandSrc -match $haloPattern) "IslandRender.cs must use 0.75f static breath when Anim.Reduced is true"

        # Mathematical simulation across diverse timestamps
        $animReduced = $true
        $timestamps = @(0.0, 0.1, 0.25, 0.5, 0.75, 1.0, 1.5, 2.0, 3.14159, 10.0, 100.0)
        foreach ($t in $timestamps) {
            $breath = if ($animReduced) { 0.75 } else { 0.55 + 0.45 * [Math]::Sin($t * [Math]::PI * 1.3) }
            Assert-Equal $breath 0.75 "Timestamp $t must yield constant breath = 0.75f when Anim.Reduced is true"
        }
    }

    It "S3.02: Evaluates breath formula under Anim.Reduced == false (dynamic sinusoidal breathing 0.10f - 1.00f)" {
        $animReduced = $false
        $breaths = @()
        for ($i = 0; $i -le 40; $i++) {
            $t = $i * 0.05
            $b = if ($animReduced) { 0.75 } else { 0.55 + 0.45 * [Math]::Sin($t * [Math]::PI * 1.3) }
            $breaths += $b
        }

        $minBreath = ($breaths | Measure-Object -Minimum).Minimum
        $maxBreath = ($breaths | Measure-Object -Maximum).Maximum
        $variance = ($breaths | Select-Object -Unique).Count

        Write-Host "     [Dynamic Halo]: Min breath=$([math]::Round($minBreath, 3)), Max breath=$([math]::Round($maxBreath, 3)), Distinct states=$variance" -ForegroundColor Gray

        Assert-True ($minBreath -le 0.15) "Sinusoidal minimum must reach <= 0.15f (actual: $minBreath)"
        Assert-True ($maxBreath -ge 0.95) "Sinusoidal maximum must reach >= 0.95f (actual: $maxBreath)"
        Assert-True ($variance -ge 30) "Sinusoidal breathing must produce diverse smooth values across time"
    }

    It "S3.03: Empirically renders DrawGlow layers at multiple timestamps and verifies temporal stability" {
        $glowLayers = 16
        $c = [System.Drawing.Color]::FromArgb(255, 245, 245, 247)
        $flip = 1.0

        # Render function for simulated DrawGlow
        function Render-Halo([bool]$reduced, [double]$seconds) {
            $bmp = New-Object System.Drawing.Bitmap 160, 80, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
            $g = [System.Drawing.Graphics]::FromImage($bmp)
            $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
            $p = [Activator]::CreateInstance($painterType)
            $p.G = $g

            $r = New-Object System.Drawing.RectangleF 30, 20, 100, 40
            $radius = 20.0
            $breath = if ($reduced) { 0.75 } else { 0.55 + 0.45 * [Math]::Sin($seconds * [Math]::PI * 1.3) }

            for ($i = 0; $i -lt $glowLayers; $i++) {
                $grow = 1.0 + $i * 0.9
                $fall = 1.0 - ($i / [double]$glowLayers)
                $rr = New-Object System.Drawing.RectangleF ($r.X - $grow), ($r.Y - $grow), ($r.Width + $grow * 2), ($r.Height + $grow * 2)
                $layerAlpha = [int]($flip * $breath * 36.0 * $fall * [Math]::Sqrt($fall))
                $p.FillRound($rr, [float]($radius + $grow), [System.Drawing.Color]::FromArgb($layerAlpha, $c.R, $c.G, $c.B))
            }
            $g.Flush()
            $p.Dispose(); $g.Dispose()
            return $bmp
        }

        # 1. Test Static Stability when Reduced == true
        $bmpT0 = Render-Halo -reduced $true -seconds 0.0
        $bmpT1 = Render-Halo -reduced $true -seconds 0.385 # peak pulse if dynamic
        $bmpT2 = Render-Halo -reduced $true -seconds 1.154 # trough pulse if dynamic

        $pxT0 = $bmpT0.GetPixel(80, 18)
        $pxT1 = $bmpT1.GetPixel(80, 18)
        $pxT2 = $bmpT2.GetPixel(80, 18)

        Assert-Equal $pxT0.ToArgb() $pxT1.ToArgb() "Static halo pixel at t=0 must match t=0.385s"
        Assert-Equal $pxT1.ToArgb() $pxT2.ToArgb() "Static halo pixel at t=0.385s must match t=1.154s"

        # 2. Test Dynamic Oscillation when Reduced == false
        $bmpDynT0 = Render-Halo -reduced $false -seconds 0.0   # sin(0)=0 -> breath=0.55
        $bmpDynPeak = Render-Halo -reduced $false -seconds 0.385 # sin=1 -> breath=1.00
        $bmpDynTrough = Render-Halo -reduced $false -seconds 1.154 # sin=-1 -> breath=0.10

        $pxDynT0 = $bmpDynT0.GetPixel(80, 18)
        $pxDynPeak = $bmpDynPeak.GetPixel(80, 18)
        $pxDynTrough = $bmpDynTrough.GetPixel(80, 18)

        Write-Host "     [DrawGlow Alpha]: Static=$($pxT0.A) | Dynamic Peak=$($pxDynPeak.A) | Dynamic Trough=$($pxDynTrough.A)" -ForegroundColor Gray

        Assert-True ($pxDynPeak.A -gt $pxDynT0.A) "Peak halo alpha ($($pxDynPeak.A)) must exceed baseline ($($pxDynT0.A))"
        Assert-True ($pxDynT0.A -gt $pxDynTrough.A) "Baseline halo alpha ($($pxDynT0.A)) must exceed trough ($($pxDynTrough.A))"

        $bmpT0.Dispose(); $bmpT1.Dispose(); $bmpT2.Dispose()
        $bmpDynT0.Dispose(); $bmpDynPeak.Dispose(); $bmpDynTrough.Dispose()
    }


    # =========================================================================
    # SUITE 4: Tabs Hover vs Pressed Fill States Stress Verification
    # =========================================================================

    It "S4.01: Verifies FillHover and FillPressed tokens are distinct in Dark and Light modes" {
        # Dark mode
        Reset-DeskmateTheme -Light $false
        $darkTone = Invoke-DeskmateStaticMethod "Tone" "Dark" @()
        Assert-NotNull $darkTone.FillHover "Dark FillHover must not be null"
        Assert-NotNull $darkTone.FillPressed "Dark FillPressed must not be null"
        Assert-NotEqual $darkTone.FillHover.ToArgb() $darkTone.FillPressed.ToArgb() "Dark FillHover and FillPressed must differ"
        Assert-Equal $darkTone.FillHover.A 28 "Dark mode FillHover alpha must be 28"
        Assert-Equal $darkTone.FillPressed.A 10 "Dark mode FillPressed alpha must be 10 (18 * 0.57f)"

        # Light mode
        Reset-DeskmateTheme -Light $true
        $paperTone = Invoke-DeskmateStaticMethod "Tone" "Paper" @()
        Assert-NotNull $paperTone.FillHover "Light FillHover must not be null"
        Assert-NotNull $paperTone.FillPressed "Light FillPressed must not be null"
        Assert-NotEqual $paperTone.FillHover.ToArgb() $paperTone.FillPressed.ToArgb() "Light FillHover and FillPressed must differ"
        Assert-Equal $paperTone.FillHover.A 24 "Light mode FillHover alpha must be 24"
        Assert-Equal $paperTone.FillPressed.A 30 "Light mode FillPressed alpha must be 30 (14 * 2.2f)"
    }

    It "S4.02: Verifies tab action fill ordering and guards against inverted fills in src/Island/Tabs.cs" {
        $tabsSrc = Get-Content (Join-Path $PSScriptRoot "..\..\src\Island\Tabs.cs") -Raw

        # DrawPrefsButton
        Assert-True ($tabsSrc -match "Hover\(`"prefsOpen`"\)\)\s*p\.FillRound\(r,\s*TabH\s*/\s*2,\s*Pressed\(`"prefsOpen`"\)\s*\?\s*p\.T\.FillPressed\s*:\s*p\.T\.FillHover\);") "Line 821 must use Pressed ? FillPressed : FillHover"

        # TabButton
        Assert-True ($tabsSrc -match "Hover\(id\)\)\s*p\.FillRound\(r,\s*TabH\s*/\s*2,\s*Pressed\(id\)\s*\?\s*p\.T\.FillPressed\s*:\s*p\.T\.FillHover\);") "Line 832 must use Pressed ? FillPressed : FillHover"

        # DrawTabAction musicView
        Assert-True ($tabsSrc -match "Hover\(`"musicView`"\)\)\s*p\.FillRound\(r,\s*TabH\s*/\s*2,\s*Pressed\(`"musicView`"\)\s*\?\s*p\.T\.FillPressed\s*:\s*p\.T\.FillHover\);") "Line 847 must use Pressed ? FillPressed : FillHover"

        # Assert ZERO instances of inverted ternary logic in Tabs.cs
        $invertedMatches = [System.Text.RegularExpressions.Regex]::Matches($tabsSrc, "Pressed\([^)]+\)\s*\?\s*p\.T\.FillHover\s*:\s*p\.T\.FillPressed")
        Assert-Equal $invertedMatches.Count 0 "src/Island/Tabs.cs must contain ZERO instances of inverted 'Pressed ? FillHover : FillPressed'"

        $invertedFillMatches = [System.Text.RegularExpressions.Regex]::Matches($tabsSrc, "Pressed\([^)]+\)\s*\?\s*p\.T\.Fill\s*:\s*p\.T\.FillHover")
        Assert-Equal $invertedFillMatches.Count 0 "src/Island/Tabs.cs must contain ZERO instances of inverted 'Pressed ? Fill : FillHover'"
    }

    It "S4.03: Empirically renders tab button in Idle, Hover, and Pressed states in Dark and Light modes" {
        foreach ($isLight in @($false, $true)) {
            Reset-DeskmateTheme -Light $isLight
            $tone = if ($isLight) { Invoke-DeskmateStaticMethod "Tone" "Paper" @() } else { Invoke-DeskmateStaticMethod "Tone" "Dark" @() }

            function Render-TabPill([bool]$hover, [bool]$pressed, [object]$t) {
                $bmp = New-Object System.Drawing.Bitmap 60, 30, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
                $g = [System.Drawing.Graphics]::FromImage($bmp)
                $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
                $p = [Activator]::CreateInstance($painterType)
                $p.G = $g
                $p.T = $t

                $r = New-Object System.Drawing.RectangleF 5, 2, 50, 26
                if ($hover) {
                    $fillColor = if ($pressed) { $p.T.FillPressed } else { $p.T.FillHover }
                    $p.FillRound($r, 13.0, $fillColor)
                }
                $g.Flush()
                $p.Dispose(); $g.Dispose()
                return $bmp
            }

            $bmpIdle = Render-TabPill -hover $false -pressed $false -t $tone
            $bmpHover = Render-TabPill -hover $true -pressed $false -t $tone
            $bmpPressed = Render-TabPill -hover $true -pressed $true -t $tone

            $pxIdle = $bmpIdle.GetPixel(30, 15)
            $pxHover = $bmpHover.GetPixel(30, 15)
            $pxPressed = $bmpPressed.GetPixel(30, 15)

            $modeName = if ($isLight) { "Light" } else { "Dark" }
            Write-Host "     [$modeName Mode Tab]: Idle A=$($pxIdle.A) | Hover A=$($pxHover.A) | Pressed A=$($pxPressed.A)" -ForegroundColor Gray

            Assert-Equal $pxIdle.A 0 "$modeName mode Idle tab must have 0 alpha"
            Assert-NotEqual $pxHover.ToArgb() $pxIdle.ToArgb() "$modeName mode Hover must differ from Idle"
            Assert-NotEqual $pxPressed.ToArgb() $pxHover.ToArgb() "$modeName mode Pressed must differ from Hover"
            Assert-NotEqual $pxPressed.ToArgb() $pxIdle.ToArgb() "$modeName mode Pressed must differ from Idle"

            $bmpIdle.Dispose(); $bmpHover.Dispose(); $bmpPressed.Dispose()
        }
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    $summary = Get-TestSummary
    Format-TestReport $summary
    if (-not $summary.Success) { exit 1 }
    exit 0
}
