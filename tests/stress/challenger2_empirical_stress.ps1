# tests/stress/challenger2_empirical_stress.ps1
# Challenger 2 Empirical Stress Test Harness
# Target: GPU GlassRecipe & CompGlass.Spec, OnGlass WCAG Contrast, DockPacer / CompGlass Audit, and Ink Font Resolution

param(
    [switch]$Detailed
)

$ErrorActionPreference = "Continue"

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "  CHALLENGER 2 EMPIRICAL STRESS TEST HARNESS (GPU GLASS)  " -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

# 1. Load Assembly & Helpers
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$binPath = Join-Path $repoRoot "bin\Release\net10.0-windows10.0.19041.0\Deskmate.dll"
if (-not (Test-Path $binPath)) {
    Write-Error "Deskmate.dll not found at $binPath. Run dotnet build Deskmate.csproj -c Release first."
    exit 1
}

$assembly = [System.Reflection.Assembly]::LoadFrom($binPath)
$islandType = $assembly.GetType("Deskmate.Island")
$inkType = $assembly.GetType("Deskmate.Ink")
$toneType = $assembly.GetType("Deskmate.Tone")
$recipeType = $assembly.GetType("Deskmate.GlassRecipe")
$kindType = $assembly.GetType("Deskmate.GlassKind")
$compGlassType = $assembly.GetType("Deskmate.CompGlass")

if (-not $islandType -or -not $inkType -or -not $toneType -or -not $recipeType -or -not $kindType -or -not $compGlassType) {
    Write-Error "Could not resolve required Deskmate types (Island, Ink, Tone, GlassRecipe, GlassKind, CompGlass)."
    exit 1
}

$staticFlags = [System.Reflection.BindingFlags]'Public,NonPublic,Static'
$instFlags = [System.Reflection.BindingFlags]'Public,NonPublic,Instance'

[void]$inkType.GetMethod("Init", $staticFlags).Invoke($null, @())

$script:failCount = 0
$script:passCount = 0

function Report-Result {
    param([string]$Name, [bool]$Passed, [string]$Details = "")
    if ($Passed) {
        $script:passCount++
        Write-Host " [PASS] $Name" -ForegroundColor Green
        if ($Details -and $Detailed) { Write-Host "        $Details" -ForegroundColor Gray }
    } else {
        $script:failCount++
        Write-Host " [FAIL] $Name" -ForegroundColor Red
        if ($Details) { Write-Host "        $Details" -ForegroundColor Yellow }
    }
}

function Reset-InkTheme {
    param([bool]$Light)
    $inkType.GetMethod("SetPack", $staticFlags).Invoke($null, [object[]]@($null))
    $inkType.GetMethod("SetAccent", $staticFlags).Invoke($null, [object[]]@([string]$null))
    $inkType.GetField("VeilTint", $staticFlags).SetValue($null, $null)
    $inkType.GetMethod("Apply", $staticFlags).Invoke($null, [object[]]@([bool]$Light))
}

$allKinds = [System.Enum]::GetValues($kindType)
$clearKind = [System.Enum]::Parse($kindType, "Clear")
$liquidKind = [System.Enum]::Parse($kindType, "Liquid")
$frostKind = [System.Enum]::Parse($kindType, "Frost")
$solidKind = [System.Enum]::Parse($kindType, "Solid")
$calmKind = [System.Enum]::Parse($kindType, "Calm")

$blurMethod = $recipeType.GetMethod("Blur", $staticFlags)
$tintMethod = $recipeType.GetMethod("Tint", $staticFlags)
$tintAlphaMethod = $recipeType.GetMethod("TintAlpha", $staticFlags)
$satMethod = $recipeType.GetMethod("Saturation", $staticFlags)
$saturateMethod = $recipeType.GetMethod("Saturate", $staticFlags)
$overlayMethod = $recipeType.GetMethod("Overlay", $staticFlags)
$panelScrimMethod = $recipeType.GetMethod("PanelScrim", $staticFlags)
$specMethod = $compGlassType.GetMethod("Spec", $staticFlags)
$overMethod = $inkType.GetMethod("Over", $staticFlags)
$alphaMethod = $inkType.GetMethod("A", $staticFlags, $null, [type[]]@([System.Drawing.Color], [single]), $null)
$contrastMethod = $islandType.GetMethod("Contrast", $staticFlags)
$onGlassMethod = $toneType.GetMethod("OnGlass", $instFlags)

# --- SECTION 1: GlassRecipe & CompGlass.Spec NUMERICAL BOUNDS ---
Write-Host "`n--- 1. Validating GlassRecipe & CompGlass.Spec Numerical Bounds (DPI, Extreme Scale, Fade, Blur <= 28 px) ---" -ForegroundColor Yellow

# 1.1 Blur cap <= 28 px across every GlassKind, every surface, and extreme/zero/negative/DPI scales
$scales = @([single]0.0, [single]-1.0, [single]-50.0, [single]0.5, [single]1.0, [single]1.25, [single]1.5, [single]1.75, [single]2.0, [single]2.5, [single]3.0, [single]10.0, [single]1000.0, [single]::MaxValue)
$blurViolations = @()
$blurChecks = 0

Reset-InkTheme -Light $false
foreach ($kind in $allKinds) {
    foreach ($panel in @($false, $true)) {
        foreach ($bar in @($false, $true)) {
            foreach ($scale in $scales) {
                $blurChecks++
                try {
                    $b = [single]$blurMethod.Invoke($null, [object[]]@($kind, [bool]$panel, [bool]$bar, [single]$scale))
                    $sp = $specMethod.Invoke($null, [object[]]@($kind, [bool]$panel, [single]$scale, [single]1.0, [bool]$bar))
                    if ([single]::IsNaN($b) -or [single]::IsInfinity($b) -or $b -gt 28.0) {
                        $blurViolations += "GlassRecipe.Blur($kind, panel=$panel, bar=$bar, scale=$scale) = $b"
                    }
                    if ([single]::IsNaN($sp.Blur) -or [single]::IsInfinity($sp.Blur) -or $sp.Blur -gt 28.0) {
                        $blurViolations += "CompGlass.Spec($kind, panel=$panel, bar=$bar, scale=$scale).Blur = $($sp.Blur)"
                    }
                    if ([Math]::Abs($b - $sp.Blur) -gt 0.0001) {
                        $blurViolations += "Mismatch GlassRecipe.Blur ($b) vs CompGlass.Spec.Blur ($($sp.Blur)) for $kind scale=$scale"
                    }
                } catch {
                    $blurViolations += "Exception for $kind panel=$panel bar=$bar scale=$scale : $($_.Exception.Message)"
                }
            }
        }
    }
}
Report-Result "GlassRecipe.Blur & CompGlass.Spec.Blur stay <= 28 px across all 5 GlassKinds, surfaces, and extreme/0/negative/DPI scales ($blurChecks checks)" ($blurViolations.Count -eq 0) $(if ($blurViolations.Count -gt 0) { ($blurViolations | Select-Object -First 5) -join "; " } else { "All $blurChecks combinations finite and <= 28 px" })

# 1.2 Standard DPI 100%-300% produces positive bounded blur for glass materials and 0 for Solid
$dpiScales = @([single]1.0, [single]1.25, [single]1.5, [single]2.0, [single]2.5, [single]3.0)
$dpiViolations = @()
foreach ($kind in $allKinds) {
    foreach ($panel in @($false, $true)) {
        foreach ($bar in @($false, $true)) {
            foreach ($s in $dpiScales) {
                $b = [single]$blurMethod.Invoke($null, [object[]]@($kind, [bool]$panel, [bool]$bar, [single]$s))
                if ($kind -eq $solidKind) {
                    if ($b -ne 0.0) { $dpiViolations += "Solid blur at scale=$s must be 0 (got $b)" }
                } else {
                    if ($b -le 0.0 -or $b -gt 28.0) { $dpiViolations += "$kind blur at scale=$s out of (0,28] (got $b)" }
                }
            }
        }
    }
}
Report-Result "DPI 100%-300% yields (0, 28] px blur for glass kinds and 0 px for Solid" ($dpiViolations.Count -eq 0) $(if ($dpiViolations.Count -gt 0) { ($dpiViolations | Select-Object -First 5) -join "; " } else { "Verified across 100%-300% DPI on all surfaces" })

# 1.3 PositiveInfinity scale on live glass kinds clamps cleanly to 28 px without throwing
$infViolations = @()
foreach ($kind in @($clearKind, $liquidKind, $frostKind, $calmKind)) {
    try {
        $bInf = [single]$blurMethod.Invoke($null, [object[]]@($kind, [bool]$true, [bool]$false, [single]::PositiveInfinity))
        if ($bInf -ne 28.0) { $infViolations += "$kind +Inf scale expected 28, got $bInf" }
    } catch {
        $infViolations += "$kind +Inf scale threw $($_.Exception.Message)"
    }
}
Report-Result "GlassRecipe.Blur clamps +Infinity scale to 28 px on all glass materials" ($infViolations.Count -eq 0) $(if ($infViolations.Count -gt 0) { $infViolations -join "; " } else { "All live glass kinds clamped to 28.0 px" })

# 1.4 CompGlass.Spec fade/opacity sweep (0..1) and recipe field integrity
$fadeValues = @([single]0.0, [single]0.01, [single]0.25, [single]0.5, [single]0.75, [single]0.99, [single]1.0)
$fadeViolations = @()
foreach ($light in @($false, $true)) {
    Reset-InkTheme -Light $light
    foreach ($kind in $allKinds) {
        foreach ($panel in @($false, $true)) {
            foreach ($fade in $fadeValues) {
                try {
                    $sp = $specMethod.Invoke($null, [object[]]@($kind, [bool]$panel, [single]1.5, [single]$fade, [bool]$false))
                    if ([Math]::Abs($sp.Opacity - $fade) -gt 0.0001) {
                        $fadeViolations += "$kind light=$light fade=$fade opacity mismatch ($($sp.Opacity))"
                    }
                    if ($sp.Blur -gt 28.0 -or [single]::IsNaN($sp.Blur)) {
                        $fadeViolations += "$kind light=$light fade=$fade invalid blur ($($sp.Blur))"
                    }
                    if ($sp.Saturation -lt 0.5 -or $sp.Saturation -gt 2.0) {
                        $fadeViolations += "$kind light=$light saturation out of [0.5,2.0] ($($sp.Saturation))"
                    }
                } catch {
                    $fadeViolations += "$kind light=$light fade=$fade threw $($_.Exception.Message)"
                }
            }
        }
    }
}
Report-Result "CompGlass.Spec fade (0..1), tint alpha, and saturation invariants across Dark & Light" ($fadeViolations.Count -eq 0) $(if ($fadeViolations.Count -gt 0) { ($fadeViolations | Select-Object -First 5) -join "; " } else { "All 140 fade/kind/theme specs valid" })

# 1.5 TintAlpha ordering, Overlay, PanelScrim, and Saturate clamping bounds
$recipeViolations = @()
foreach ($light in @($false, $true)) {
    foreach ($panel in @($false, $true)) {
        foreach ($bar in @($false, $true)) {
            $ca = [int]$tintAlphaMethod.Invoke($null, [object[]]@($clearKind, [bool]$light, [bool]$panel, [bool]$bar))
            $la = [int]$tintAlphaMethod.Invoke($null, [object[]]@($liquidKind, [bool]$light, [bool]$panel, [bool]$bar))
            $fa = [int]$tintAlphaMethod.Invoke($null, [object[]]@($frostKind, [bool]$light, [bool]$panel, [bool]$bar))
            $sa = [int]$tintAlphaMethod.Invoke($null, [object[]]@($solidKind, [bool]$light, [bool]$panel, [bool]$bar))
            if (-not ($ca -gt 0 -and $ca -lt $la -and $la -lt $fa -and $fa -lt $sa -and $sa -eq 255)) {
                $recipeViolations += "TintAlpha order broken light=$light panel=$panel bar=$bar (C=$ca L=$la F=$fa S=$sa)"
            }
            foreach ($kind in $allKinds) {
                $ov = [single]$overlayMethod.Invoke($null, [object[]]@($kind, [bool]$panel, [bool]$bar))
                if ($ov -lt 0.0 -or $ov -gt 1.0) { $recipeViolations += "Overlay out of [0,1] for $kind ($ov)" }
            }
        }
    }
    foreach ($gpu in @($false, $true)) {
        $clearScrim = [single]$panelScrimMethod.Invoke($null, [object[]]@($clearKind, [bool]$light, [bool]$gpu))
        $frostScrim = [single]$panelScrimMethod.Invoke($null, [object[]]@($frostKind, [bool]$light, [bool]$gpu))
        if ($clearScrim -le 0.0 -or $clearScrim -gt 1.0) { $recipeViolations += "Clear PanelScrim invalid ($clearScrim)" }
        if ($frostScrim -ne 0.0) { $recipeViolations += "Frost PanelScrim must be 0 ($frostScrim)" }
    }
}
foreach ($amt in @([single]-10.0, [single]0.0, [single]0.5, [single]1.62, [single]100.0)) {
    try {
        $satCol = $saturateMethod.Invoke($null, [object[]]@([System.Drawing.Color]::FromArgb(255, 220, 40, 120), [single]$amt))
        if ($satCol.A -ne 255) { $recipeViolations += "Saturate($amt) altered alpha ($($satCol.A))" }
    } catch {
        $recipeViolations += "Saturate($amt) threw $($_.Exception.Message)"
    }
}
Report-Result "GlassRecipe TintAlpha ordering, Overlay, PanelScrim, and Saturate clamping" ($recipeViolations.Count -eq 0) $(if ($recipeViolations.Count -gt 0) { ($recipeViolations | Select-Object -First 5) -join "; " } else { "All recipe bounds & ordering invariants hold" })


# --- SECTION 2: Tone.OnGlass() CONTRAST STRESS TEST OVER GPU GLASS RECIPES ---
Write-Host "`n--- 2. Stress-Testing Tone.OnGlass() Contrast over GlassRecipe Tints (Frost & Liquid) across Extreme Wallpapers ---" -ForegroundColor Yellow

$extremeWallpapers = @(
    @{ Name = "Pure White";    Hex = "#FFFFFF" },
    @{ Name = "Paper Gray";    Hex = "#F5F5F5" },
    @{ Name = "Floral White";  Hex = "#FFFAF0" },
    @{ Name = "Light Cyan";    Hex = "#E0FFFF" },
    @{ Name = "Cornsilk";      Hex = "#FFF8DC" },
    @{ Name = "Pure Yellow";   Hex = "#FFFF00" },
    @{ Name = "Pure Black";    Hex = "#000000" },
    @{ Name = "Pure Red";      Hex = "#FF0000" },
    @{ Name = "Pure Green";    Hex = "#00FF00" },
    @{ Name = "Pure Blue";     Hex = "#0000FF" },
    @{ Name = "Pure Cyan";     Hex = "#00FFFF" },
    @{ Name = "Pure Magenta";  Hex = "#FF00FF" }
)

function Test-GlassRecipeContrast {
    param(
        [string]$Label,
        $Kind,
        [bool]$LightMode,
        [bool]$PanelOrSheet,
        [bool]$RequireSubAA
    )

    Reset-InkTheme -Light $LightMode
    $veil = $inkType.GetProperty("Veil").GetValue($null)
    $baseTone = $inkType.GetField("Base", $staticFlags).GetValue($null)
    $glassTone = $onGlassMethod.Invoke($baseTone, @())

    $tint = $tintMethod.Invoke($null, [object[]]@($Kind, $veil, [bool]$LightMode, [bool]$PanelOrSheet, [bool]$false))
    $ovA = [single]$overlayMethod.Invoke($null, [object[]]@($Kind, [bool]$PanelOrSheet, [bool]$false))
    $ovCol = $alphaMethod.Invoke($null, [object[]]@($veil, $ovA))

    $worstTextTintCR = 999.0
    $worstTextFullCR = 999.0
    $worstSubTintCR = 999.0
    $worstSubFullCR = 999.0
    $worstWp = ""

    foreach ($wp in $extremeWallpapers) {
        $wpColor = [System.Drawing.ColorTranslator]::FromHtml($wp.Hex)
        $tintPlate = $overMethod.Invoke($null, [object[]]@($tint, $wpColor))
        $fullPlate = $overMethod.Invoke($null, [object[]]@($ovCol, $tintPlate))

        $txtOnTint = $overMethod.Invoke($null, [object[]]@($glassTone.Text, $tintPlate))
        $txtOnFull = $overMethod.Invoke($null, [object[]]@($glassTone.Text, $fullPlate))
        $subOnTint = $overMethod.Invoke($null, [object[]]@($glassTone.Sub, $tintPlate))
        $subOnFull = $overMethod.Invoke($null, [object[]]@($glassTone.Sub, $fullPlate))

        $crTxtTint = [double]$contrastMethod.Invoke($null, @($txtOnTint, $tintPlate))
        $crTxtFull = [double]$contrastMethod.Invoke($null, @($txtOnFull, $fullPlate))
        $crSubTint = [double]$contrastMethod.Invoke($null, @($subOnTint, $tintPlate))
        $crSubFull = [double]$contrastMethod.Invoke($null, @($subOnFull, $fullPlate))

        if ($crTxtTint -lt $worstTextTintCR) {
            $worstTextTintCR = $crTxtTint
            $worstWp = "$($wp.Name) ($($wp.Hex))"
        }
        if ($crTxtFull -lt $worstTextFullCR) { $worstTextFullCR = $crTxtFull }
        if ($crSubTint -lt $worstSubTintCR) { $worstSubTintCR = $crSubTint }
        if ($crSubFull -lt $worstSubFullCR) { $worstSubFullCR = $crSubFull }
    }

    $passed = ($worstTextTintCR -ge 4.5 -and $worstTextFullCR -ge 4.5)
    if ($RequireSubAA) {
        $passed = $passed -and ($worstSubTintCR -ge 4.5 -and $worstSubFullCR -ge 4.5)
    }

    $details = "TintA=$($tint.A) | Worst=$worstWp | Text CR=$([Math]::Round($worstTextTintCR, 2)):1 (+veil $([Math]::Round($worstTextFullCR, 2)):1) | Sub CR=$([Math]::Round($worstSubTintCR, 2)):1 (+veil $([Math]::Round($worstSubFullCR, 2)):1)"
    Report-Result $Label $passed $details
}

# 2.1 Frost & Liquid contrast sweeps across all 12 extreme wallpapers in Dark and Light modes
Test-GlassRecipeContrast "Frost Pill (Dark Mode) Tone.OnGlass() Text & Sub >= 4.5:1 across 12 extreme wallpapers" $frostKind $false $false $true
Test-GlassRecipeContrast "Frost Panel (Dark Mode) Tone.OnGlass() Text & Sub >= 4.5:1 across 12 extreme wallpapers" $frostKind $false $true $true
Test-GlassRecipeContrast "Frost Pill (Light Mode) Tone.OnGlass() Text & Sub >= 4.5:1 across 12 extreme wallpapers" $frostKind $true $false $true
Test-GlassRecipeContrast "Frost Panel (Light Mode) Tone.OnGlass() Text & Sub >= 4.5:1 across 12 extreme wallpapers" $frostKind $true $true $true
Test-GlassRecipeContrast "Liquid Panel (Dark Mode) Tone.OnGlass() Text >= 4.5:1 across 12 extreme wallpapers" $liquidKind $false $true $false
Test-GlassRecipeContrast "Liquid Panel (Light Mode) Tone.OnGlass() Text >= 4.5:1 across 12 extreme wallpapers" $liquidKind $true $true $false

# 2.2 Per-backdrop worst-case explicit checks (#FFFFFF, #F5F5F5, #000000, #FFFF00)
foreach ($case in @(
    @{ Mode = "Dark";  Light = $false; Hex = "#FFFFFF"; Kind = $frostKind;  Name = "Frost"  },
    @{ Mode = "Dark";  Light = $false; Hex = "#F5F5F5"; Kind = $frostKind;  Name = "Frost"  },
    @{ Mode = "Dark";  Light = $false; Hex = "#FFFF00"; Kind = $frostKind;  Name = "Frost"  },
    @{ Mode = "Dark";  Light = $false; Hex = "#FFFFFF"; Kind = $liquidKind; Name = "Liquid" },
    @{ Mode = "Dark";  Light = $false; Hex = "#FFFF00"; Kind = $liquidKind; Name = "Liquid" },
    @{ Mode = "Light"; Light = $true;  Hex = "#000000"; Kind = $frostKind;  Name = "Frost"  },
    @{ Mode = "Light"; Light = $true;  Hex = "#000000"; Kind = $liquidKind; Name = "Liquid" }
)) {
    Reset-InkTheme -Light $case.Light
    $veil = $inkType.GetProperty("Veil").GetValue($null)
    $glassTone = $onGlassMethod.Invoke($inkType.GetField("Base", $staticFlags).GetValue($null), @())
    $sp = $specMethod.Invoke($null, [object[]]@($case.Kind, [bool]$true, [single]1.0, [single]1.0, [bool]$false))
    $wpCol = [System.Drawing.ColorTranslator]::FromHtml($case.Hex)
    $surface = $overMethod.Invoke($null, [object[]]@($sp.Tint, $wpCol))
    $textComp = $overMethod.Invoke($null, [object[]]@($glassTone.Text, $surface))
    $cr = [double]$contrastMethod.Invoke($null, @($textComp, $surface))
    Report-Result "CompGlass.Spec($($case.Name)) $($case.Mode) over $($case.Hex) WCAG AA >= 4.5:1" ($cr -ge 4.5) "CR=$([Math]::Round($cr, 2)):1 | Tint=$($sp.Tint) | Surface=$surface"
}

# 2.3 Tone.OnGlass() alpha floor & idempotency
Reset-InkTheme -Light $false
$darkOnGlass = $onGlassMethod.Invoke($inkType.GetField("Base", $staticFlags).GetValue($null), @())
$darkOnGlass2 = $onGlassMethod.Invoke($darkOnGlass, @())
Report-Result "Tone.OnGlass() raises Sub alpha >= 240 and is idempotent" ($darkOnGlass.Sub.A -ge 240 -and $darkOnGlass.Sub.ToArgb() -eq $darkOnGlass2.Sub.ToArgb()) "Sub.A=$($darkOnGlass.Sub.A)"


# --- SECTION 3: DockFrost.cs & CompGlass.cs ARCHITECTURE & ZERO-IDLE-CPU AUDIT ---
Write-Host "`n--- 3. Auditing src/Dock/DockFrost.cs, src/Glass/CompGlass.cs, and src/Glass/Glass.cs ---" -ForegroundColor Yellow

$dockFrostFile = Join-Path $repoRoot "src\Dock\DockFrost.cs"
$compGlassFile = Join-Path $repoRoot "src\Glass\CompGlass.cs"
$glassFile = Join-Path $repoRoot "src\Glass\Glass.cs"
$glassKindFile = Join-Path $repoRoot "src\Glass\GlassKind.cs"

$dockFrostSrc = Get-Content $dockFrostFile -Raw
$compGlassSrc = Get-Content $compGlassFile -Raw
$glassSrc = Get-Content $glassFile -Raw
$glassKindSrc = Get-Content $glassKindFile -Raw

Report-Result "DockFrost.cs contains NO CPU StretchBlt / BoxBlur / CopyFromScreen / LockBits" (-not ($dockFrostSrc -match 'StretchBlt|BoxBlur|CopyFromScreen|LockBits|BaseTint')) "Verified clean GPU-first pacer file"
Report-Result "DockFrost.cs removes legacy class DockFrost and keeps DockPacer" ((-not ($dockFrostSrc -match 'class\s+DockFrost')) -and ($dockFrostSrc -match 'class\s+DockPacer')) "Legacy CPU DockFrost removed; DockPacer present"
Report-Result "DockPacer blocks on wake.WaitOne() for 0% CPU when idle" (($dockFrostSrc -match 'AutoResetEvent\s+wake') -and ($dockFrostSrc -match 'wake\.WaitOne\(\)')) "Idle frame driver sleeps on AutoResetEvent without polling"

$removedTypes = @("Deskmate.Island+DockFrost", "Deskmate.WallBackdrop", "Deskmate.FrostJob")
$lingeringTypes = @($removedTypes | Where-Object { $null -ne $assembly.GetType($_) })
Report-Result "Compiled assembly contains NO legacy CPU frost classes (DockFrost/WallBackdrop/FrostJob)" ($lingeringTypes.Count -eq 0) $(if ($lingeringTypes.Count -gt 0) { "Found lingering types: $($lingeringTypes -join ', ')" } else { "All legacy CPU frost classes absent from Deskmate.dll" })

Report-Result "CompGlass.cs contains NO CPU StretchBlt / BoxBlur / CopyFromScreen" (-not ($compGlassSrc -match 'StretchBlt|BoxBlur|CopyFromScreen')) "CompGlass runs purely on Windows.UI.Composition GPU pipeline"
Report-Result "CompGlass.cs enforces <= 28 px GPU blur ceiling in CompBackdrop.Sync" ($compGlassSrc -match 'Math\.Min\(28f,\s*spec\.Blur\)') "Found Math.Min(28f, spec.Blur) guard in CompGlass.cs"
Report-Result "GlassKind.cs enforces <= 28 px GPU blur ceiling in GlassRecipe.Blur" ($glassKindSrc -match 'Math\.Min\(28f,\s*px\s*\*\s*scale\)') "Found Math.Min(28f, px * scale) guard in GlassKind.cs"
Report-Result "CompGlass.cs uses GPU CompositionEffectFactory & CreateBackdropBrush" (($compGlassSrc -match 'CreateBackdropBrush') -and ($compGlassSrc -match 'CLSID_GaussianBlur') -and ($compGlassSrc -match 'CreateEffectFactory')) "GPU D2D GaussianBlur + BackdropBrush verified"
Report-Result "Glass.cs contains NO CPU StretchBlt / FrostLoop / BoxBlur and wires CompGlass.Spec" ((-not ($glassSrc -match 'StretchBlt|FrostLoop|BoxBlur')) -and ($glassSrc -match 'CompGlass\.Spec\(Kind')) "Island uses GPU CompGlass.Spec(Kind, ...)"


# --- SECTION 4: FONT RESOLUTION ON WINDOWS 11 ---
Write-Host "`n--- 4. Testing Font Resolution on Windows 11 ---" -ForegroundColor Yellow

$fc = New-Object System.Drawing.Text.InstalledFontCollection
$installed = @{}
foreach ($f in $fc.Families) {
    $installed[$f.Name] = $true
}

Write-Host "Installed Segoe UI Variable fonts detected in system:" -ForegroundColor Gray
$segoeVarList = $installed.Keys | Where-Object { $_ -like "*Variable*" }
foreach ($sv in $segoeVarList) {
    Write-Host "   - '$sv' (Length=$($sv.Length))" -ForegroundColor Gray
}

$familiesField = $inkType.GetField("families", [System.Reflection.BindingFlags]'NonPublic,Static')
$resolvedFamilies = $familiesField.GetValue($null)

# Indices: FDisplay = 0, FText = 1, FSemi = 2, FSmall = 3, FMono = 4, FIcons = 5, FSmallSemi = 6
$displayResolved = $resolvedFamilies[0]
$smallSemiResolved = $resolvedFamilies[6]

Write-Host "`nResolved Ink font family slots:" -ForegroundColor Gray
Write-Host "   FDisplay [0]   : '$displayResolved' (Length=$($displayResolved.Length))" -ForegroundColor Cyan
Write-Host "   FSmallSemi [6] : '$smallSemiResolved' (Length=$($smallSemiResolved.Length))" -ForegroundColor Cyan

# Test Display Semibold
$isWin11 = [System.Environment]::OSVersion.Version.Build -ge 22000
if ($isWin11) {
    # Embedded Inter SemiBold takes precedence; on systems without embedded fonts, Segoe UI Variable resolves
    $validDisplay = ($displayResolved -like "Inter*" -or $displayResolved -eq "Segoe UI Variable Display Semibold" -or $displayResolved -eq "Segoe UI Variable Display Semib")
    Report-Result "Win11 Display Semibold resolves to Inter or Segoe UI Variable Display" $validDisplay "Resolved: '$displayResolved'"

    $validSmallSemi = ($smallSemiResolved -like "Inter*" -or $smallSemiResolved -eq "Segoe UI Variable Small Semibold" -or $smallSemiResolved -eq "Segoe UI Variable Small Semibol")
    Report-Result "Win11 Small Semibold resolves to Inter or Segoe UI Variable Small" $validSmallSemi "Resolved: '$smallSemiResolved'"

    # Verify GDI+ Font instantiation via Ink.Display does not throw
    $fontDisplay = $null
    $fontDisplayThrew = $false
    try {
        $fontDisplay = $inkType.GetMethod("Display", [System.Reflection.BindingFlags]'Public,Static').Invoke($null, @([single]24))
    } catch {
        $fontDisplayThrew = $true
    }
    Report-Result "GDI+ Font instantiation for Display ('$displayResolved')" (-not $fontDisplayThrew -and $fontDisplay -ne $null) "Font size: $($fontDisplay.Size)"

    # Check Ink.Hero and Ink.Title1 properties
    $heroFont = $inkType.GetProperty("Hero", [System.Reflection.BindingFlags]'Public,Static').GetValue($null)
    $title1Font = $inkType.GetProperty("Title1", [System.Reflection.BindingFlags]'Public,Static').GetValue($null)
    $captionFont = $inkType.GetProperty("Caption", [System.Reflection.BindingFlags]'Public,Static').GetValue($null)

    Report-Result "Ink.Hero Font instance valid" ($heroFont -ne $null -and $heroFont.Size -eq 40) "Size: $($heroFont.Size) Family: $($heroFont.FontFamily.Name)"
    Report-Result "Ink.Title1 Font instance valid" ($title1Font -ne $null -and $title1Font.Size -eq 22) "Size: $($title1Font.Size) Family: $($title1Font.FontFamily.Name)"
    Report-Result "Ink.Caption Font instance valid" ($captionFont -ne $null -and $captionFont.Size -eq 11) "Size: $($captionFont.Size) Family: $($captionFont.FontFamily.Name)"
} else {
    Write-Host " [INFO] Running on Windows 10 (Build $([System.Environment]::OSVersion.Version.Build)); verifying clean fallback to Segoe UI" -ForegroundColor Gray
    Report-Result "Win10 Display fallback to Segoe UI" ($displayResolved -like "Segoe UI*") "Resolved: $displayResolved"
}

# --- SUMMARY ---
Write-Host "`n==========================================================" -ForegroundColor Cyan
Write-Host "  TEST SUMMARY: $script:passCount PASSED, $script:failCount FAILED" -ForegroundColor $(if ($script:failCount -eq 0) { "Green" } else { "Red" })
Write-Host "==========================================================" -ForegroundColor Cyan

exit $script:failCount
