# test_s01_onboarding.ps1
# Tier 4 scenario S01: first-run onboarding and default theme initialization.

$commonDir = Join-Path (Split-Path -Parent $PSScriptRoot) "common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")

Describe "Tier 4 Scenario: S01 First-Run Onboarding" {
    $flags = [System.Reflection.BindingFlags]'Public,NonPublic,Instance,Static'

    BeforeEach {
        Reset-DeskmateTheme -Light $false
    }

    It "renders dark tokens with readable primary contrast" {
        Reset-DeskmateTheme -Light $false
        $ink = Get-DeskmateType "Ink"
        Assert-NotNull $ink "Ink type must resolve after first-run initialization"
        Assert-False (Get-DeskmateStaticField "Ink" "Light") "A dark reset must clear Ink.Light"
        $base = Get-DeskmateStaticField "Ink" "Base"
        Assert-NotNull $base "Ink.Base must exist after Ink.Init()"
        Assert-True ($base.Bg.R -lt 60 -and $base.Text.R -gt 180) "Default tokens must be dark surface with light ink"
        $ratio = Get-DeskmateContrast $base.Text $base.Bg
        Assert-True ($ratio -ge 7.0) "Default primary contrast $ratio must be >= 7.0:1"
    }

    It "resolves all seven type roles and the three documented radius tokens" {
        Invoke-DeskmateStaticMethod "Ink" "Init" @()
        $roles = @("Hero", "Title1", "Title2", "Headline", "Body", "Callout", "Caption")
        $expectedSizes = @{ Hero = 40.0; Title1 = 22.0; Title2 = 17.0; Headline = 14.5; Body = 13.5; Callout = 12.5; Caption = 11.0 }
        foreach ($role in $roles) {
            $font = Get-DeskmateStaticProperty "Ink" $role
            Assert-NotNull $font "Type role [$role] must resolve to a font"
            Assert-True ($font.Size -gt 0) "Type role [$role] must have a positive size"
            Assert-Equal ([double]$expectedSizes[$role]) ([double]$font.Size) "Type role [$role] must use the documented size"
        }

        $fDisplay = Get-DeskmateStaticField "Ink" "FDisplay"
        $families = Get-DeskmateStaticField "Ink" "families"
        Assert-NotNull $families[$fDisplay] "Display family must be selected during initialization"
        Assert-True ($families[$fDisplay] -match "Inter|Segoe UI") "Display family must use Inter or Segoe UI fallback chain"
        Assert-NotEqual $families[$fDisplay] ([System.Drawing.SystemFonts]::MessageBoxFont.FontFamily.Name) "Display must not degrade to the system message font"

        Assert-Equal 32.0 ([double](Get-DeskmateStaticField "Ink" "RadiusShell")) "Shell radius token must be 32px"
        Assert-Equal 20.0 ([double](Get-DeskmateStaticField "Ink" "RadiusModule")) "Module radius token must be 20px"
        Assert-Equal 12.0 ([double](Get-DeskmateStaticField "Ink" "RadiusControl")) "Control radius token must be 12px"
    }

    It "points the default onboarding tour directly to Coding Agents settings" {
        $type = Get-DeskmateType "Island"
        $prefsType = Get-DeskmateType "PrefsWindow"
        $isle = [Activator]::CreateInstance($type, $true)
        $prefs = $null
        try {
            Set-DeskmateStaticField "Lang" "English" $false
            $settings = $type.GetField("settings", $flags).GetValue($isle)
            $settings.Set("settings.v", 3)
            [void]$type.GetMethod("LoadLayout", $flags).Invoke($isle, $null)
            $enabled = $type.GetField("tabs", $flags).GetValue($isle)
            $agent = $type.GetField("PageAgents", $flags).GetValue($null)
            Assert-False ($enabled -contains $agent) "The fresh profile does not show the optional Agents tab"
            $step = $type.GetMethod("TourSteps", $flags).Invoke($isle, $null) | Where-Object { $_.Title -eq "Agen coding" }
            Assert-True ($step.Body.Contains("Pengaturan $([char]0x203A) Agen Coding")) "Setup does not assume the optional Agents tab is enabled"
            Assert-True ($step.Body.Contains("Cara pasang")) "The copy explains what to do if the agent is missing"
            $prefs = [Activator]::CreateInstance($prefsType, $flags, $null, @($isle), $null)
            $type.GetField("prefs", $flags).SetValue($isle, $prefs)
            $step.OpenSettings.Invoke()
            Assert-Equal ($prefsType.GetField("section", $flags).GetValue($prefs)) "agents" "The tour action opens the existing Settings route"
        }
        finally {
            if ($prefs) { $prefs.Dispose() }
            $isle.Dispose()
        }
    }
}
