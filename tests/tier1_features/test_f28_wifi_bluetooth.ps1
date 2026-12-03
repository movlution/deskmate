# test_f28_wifi_bluetooth.ps1
# Tier 1 Feature Tests for Feature 28: Wi-Fi & Bluetooth Quick Settings
# Opaque-box verification against compiled Deskmate.exe with proper resource cleanup.

$commonDir = Join-Path (Split-Path -Parent $PSScriptRoot) "common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")

Describe "Tier 1 Feature Suite: Feature 28 - Wi-Fi & Bluetooth Quick Settings" {

    $flags = [System.Reflection.BindingFlags]'Public,NonPublic,Static,Instance'
    $wifiType = Get-DeskmateType "Wifi"
    $scanStatusType = $wifiType.GetNestedType("ScanStatus", $flags)
    $netType = $wifiType.GetNestedType("Net", $flags)
    $radioType = Get-DeskmateType "RadioService"
    $btDevType = Get-DeskmateType "BtDevice"
    $btScannerType = Get-DeskmateType "BtScanner"
    $islandType = Get-DeskmateType "Island"
    $dwType = Get-DeskmateType "DockWindow"
    $qsType = $islandType.GetNestedType("QuickSheet", $flags)
    $inkType = Get-DeskmateType "Ink"
    $langType = Get-DeskmateType "Lang"

    if (-not ("F28BtHelper" -as [type])) {
        $cs = @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
public static class F28BtHelper {
    public static readonly ManualResetEvent Done = new ManualResetEvent(false);
    public static string LastCode = "";
    public static int LastCount = -1;
    public static bool LastScanning = false;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, IntPtr packageFullName);
    public static bool IsPackaged() {
        uint len = 0;
        int rc = GetCurrentPackageFullName(ref len, IntPtr.Zero);
        return rc == 0 || rc == 122; // ERROR_SUCCESS or ERROR_INSUFFICIENT_BUFFER
    }
    public static void Reset() {
        Done.Reset();
        LastCode = "";
        LastCount = -1;
        LastScanning = false;
    }
    public static void OnUpdated<T>(List<T> list, bool scan, string code) {
        LastCount = list != null ? list.Count : 0;
        LastScanning = scan;
        LastCode = code ?? "";
        if (!scan || LastCode == "off" || LastCode == "no_adapter" || LastCode == "denied") {
            Done.Set();
        }
    }
    public static void OnRadioChanged() { Done.Set(); }
}
"@
        Add-Type -TypeDefinition $cs -Language CSharp
    }

    function Count-NonBgPixels([System.Drawing.Bitmap]$bmp, [System.Drawing.Color]$bg) {
        $count = 0
        for ($y = 0; $y -lt $bmp.Height; $y += 2) {
            for ($x = 0; $x -lt $bmp.Width; $x += 2) {
                $px = $bmp.GetPixel($x, $y)
                if ($px.A -gt 10 -and ($px.R -ne $bg.R -or $px.G -ne $bg.G -or $px.B -ne $bg.B)) {
                    $count++
                }
            }
        }
        return $count
    }

    # Live radio checks need a Wi-Fi adapter and the WLAN service; hosted CI runners have neither
    function Test-LiveWifi {
        $svc = Get-Service -Name WlanSvc -ErrorAction SilentlyContinue
        if (-not $svc -or $svc.Status -ne 'Running') { return $false }
        $wlan = @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.PhysicalMediaType -match '802\.11' })
        return $wlan.Count -gt 0
    }

    function Get-HitIds($qs) {
        $hitsList = $qsType.GetField("hits", $flags).GetValue($qs)
        $ids = @()
        foreach ($kv in $hitsList) { $ids += $kv.Value }
        return $ids
    }

    BeforeEach {
        Reset-DeskmateTheme -Light $false
        $langType.GetField("English", [System.Reflection.BindingFlags]'Public,Static').SetValue($null, $false)
    }

    It "1. Wifi.ScanStatus enum, ScanAndWait(4000), and List(out status) return Ok with Connected sorted first" {
        $names = [Enum]::GetNames($scanStatusType)
        Assert-True ($names -contains "Ok") "ScanStatus must contain Ok"
        Assert-True ($names -contains "NoAdapter") "ScanStatus must contain NoAdapter"
        Assert-True ($names -contains "RadioOff") "ScanStatus must contain RadioOff"
        Assert-True ($names -contains "AccessDenied") "ScanStatus must contain AccessDenied"
        Assert-True ($names -contains "Failed") "ScanStatus must contain Failed"

        $scanWait = $wifiType.GetMethod("ScanAndWait", [System.Reflection.BindingFlags]'Public,Static')
        $scanSt = $scanWait.Invoke($null, @(4000))

        $listMethod = $wifiType.GetMethods([System.Reflection.BindingFlags]'Public,Static') |
            Where-Object { $_.Name -eq "List" -and $_.GetParameters().Length -eq 1 } |
            Select-Object -First 1
        Assert-NotNull $listMethod "Wifi.List(out ScanStatus) must exist"

        if ($scanSt.ToString() -eq "AccessDenied" -and [F28BtHelper]::IsPackaged()) {
            # Windows denies WlanScan/WlanGetAvailableNetworkList to packaged MSIX hosts (e.g. Store pwsh.exe)
            # without wiFiControl capability; Deskmate itself runs unpackaged, so verify in an unpackaged .NET 10 host.
            $asmPath = $global:DeskmateAssemblyPath
            $cfgPath = [IO.Path]::ChangeExtension($asmPath, ".runtimeconfig.json")
            if (-not (Test-Path -LiteralPath $cfgPath)) {
                $altDll = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) "bin\Release\net10.0-windows10.0.19041.0\Deskmate.dll"
                if (Test-Path -LiteralPath $altDll) {
                    $asmPath = (Resolve-Path -LiteralPath $altDll).Path
                    $cfgPath = [IO.Path]::ChangeExtension($asmPath, ".runtimeconfig.json")
                }
            }
            $depsPath = [IO.Path]::ChangeExtension($asmPath, ".deps.json")
            Assert-True (Test-Path -LiteralPath $cfgPath) "Unpackaged .NET 10 runtimeconfig.json must exist at $cfgPath"

            $net10Dir = Get-ChildItem (Join-Path $env:ProgramFiles "dotnet\shared\Microsoft.NETCore.App") -Directory |
                Where-Object { $_.Name -like "10.*" } | Sort-Object Name -Descending | Select-Object -First 1
            Assert-NotNull $net10Dir ".NET 10 shared runtime must be installed to run unpackaged Wifi probe"

            $probeDir = Join-Path ([IO.Path]::GetTempPath()) ("Deskmate\f28-wifi-probe-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
            New-Item -ItemType Directory -Force -Path $probeDir | Out-Null
            try {
                $probeSrc = @"
using System;
using System.Collections;
using System.Reflection;

public static class Program {
    public static int Main(string[] args) {
        var asm = Assembly.LoadFrom(args[0]);
        var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var wifi = asm.GetType("Deskmate.Wifi");
        var scanSt = wifi.GetMethod("ScanAndWait", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { 4000 });
        Console.WriteLine("SCAN=" + scanSt);
        MethodInfo listMethod = null;
        foreach (var m in wifi.GetMethods(BindingFlags.Public | BindingFlags.Static)) {
            if (m.Name == "List" && m.GetParameters().Length == 1) { listMethod = m; break; }
        }
        var outArgs = new object[] { null };
        var nets = (IList)listMethod.Invoke(null, outArgs);
        Console.WriteLine("LIST=" + outArgs[0]);
        Console.WriteLine("COUNT=" + nets.Count);
        var connField = wifi.GetNestedType("Net", flags).GetField("Connected");
        bool any = false, first = false;
        for (int i = 0; i < nets.Count; i++) {
            bool c = (bool)connField.GetValue(nets[i]);
            if (c) any = true;
            if (i == 0) first = c;
        }
        Console.WriteLine("ANY=" + any);
        Console.WriteLine("FIRST=" + first);
        return 0;
    }
}
"@
                $probeDll = Join-Path $probeDir "probe.dll"
                $refs = [Microsoft.CodeAnalysis.MetadataReference[]]@(
                    @("System.Private.CoreLib.dll", "System.Runtime.dll", "System.Console.dll") |
                        ForEach-Object { [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile((Join-Path $net10Dir.FullName $_)) }
                )
                $trees = [Microsoft.CodeAnalysis.SyntaxTree[]]@([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($probeSrc))
                $opts = New-Object Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions([Microsoft.CodeAnalysis.OutputKind]::ConsoleApplication)
                $comp = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create(
                    "f28_wifi_probe",
                    $trees,
                    $refs,
                    $opts)
                $fs = [IO.File]::Create($probeDll)
                try { $emit = $comp.Emit($fs) } finally { $fs.Dispose() }
                Assert-True $emit.Success ("Probe compile failed: " + ($emit.Diagnostics | Out-String))

                $lines = & dotnet exec --runtimeconfig $cfgPath --depsfile $depsPath $probeDll $asmPath 2>&1
                Assert-Equal $LASTEXITCODE 0 ("Unpackaged Wifi probe failed (exit $LASTEXITCODE): " + ($lines -join "`n"))

                $kv = @{}
                foreach ($line in $lines) {
                    if ("$line" -match '^([A-Z]+)=(.+)$') { $kv[$matches[1]] = $matches[2].Trim() }
                }
                Assert-Equal $kv["SCAN"] "Ok" "Wifi.ScanAndWait(4000) in unpackaged .NET 10 host should return Ok"
                Assert-Equal $kv["LIST"] "Ok" "Wifi.List out status in unpackaged .NET 10 host must be Ok"
                $cnt = [int]$kv["COUNT"]
                Assert-True ($cnt -ge 1) "Wifi.List should return at least 1 nearby network (got $cnt)"
                if ($kv["ANY"] -eq "True") {
                    Assert-Equal $kv["FIRST"] "True" "Connected network must be sorted first in Wifi.List"
                }
            }
            finally {
                Remove-Item -LiteralPath $probeDir -Recurse -Force -ErrorAction SilentlyContinue
            }
            return
        }

        if (-not (Test-LiveWifi)) {
            # No adapter: the scan must still end in a clean status instead of throwing
            Assert-True (@("NoAdapter", "Failed", "RadioOff") -contains $scanSt.ToString()) "Without Wi-Fi hardware ScanAndWait must report NoAdapter, Failed or RadioOff (got $scanSt)"
            return
        }

        Assert-Equal $scanSt.ToString() "Ok" "Wifi.ScanAndWait(4000) should return Ok on live machine"

        $outArgs = [object[]]@($null)
        $nets = $listMethod.Invoke($null, $outArgs)
        Assert-Equal $outArgs[0].ToString() "Ok" "Wifi.List out status must be Ok"
        Assert-True ($nets.Count -ge 1) "Wifi.List should return at least 1 nearby network (got $($nets.Count))"

        $hasConnected = $false
        foreach ($n in $nets) { if ($n.Connected) { $hasConnected = $true; break } }
        if ($hasConnected) {
            Assert-True $nets[0].Connected "Connected network must be sorted first in Wifi.List"
        }
    }

    It "2. RadioService exposes SetPower(bool, bool) and Refresh() and reads live radio capabilities" {
        $setPower = $radioType.GetMethod("SetPower", [System.Reflection.BindingFlags]'Public,Instance')
        $refresh = $radioType.GetMethod("Refresh", [System.Reflection.BindingFlags]'Public,Instance')
        Assert-NotNull $setPower "RadioService.SetPower(bool, bool) must exist"
        Assert-Equal 2 $setPower.GetParameters().Length "SetPower must take 2 parameters"
        Assert-NotNull $refresh "RadioService.Refresh() must exist"

        [F28BtHelper]::Reset()
        $rs = [Activator]::CreateInstance($radioType, $true)
        $changedEv = $radioType.GetEvent("Changed")
        $changedDel = [Delegate]::CreateDelegate([System.Action], [F28BtHelper].GetMethod("OnRadioChanged"))
        $changedEv.AddEventHandler($rs, $changedDel)
        $rs.Start()
        $rs.Refresh()
        [void][F28BtHelper]::Done.WaitOne(3000)
        for ($i = 0; $i -lt 60 -and -not $radioType.GetField("HasWifi", $flags).GetValue($rs); $i++) {
            Start-Sleep -Milliseconds 50
        }
        $hasWifi = $radioType.GetField("HasWifi", $flags).GetValue($rs)
        $hasBt = $radioType.GetField("HasBluetooth", $flags).GetValue($rs)
        Assert-True ($hasWifi -is [bool]) "HasWifi must be boolean"
        Assert-True ($hasBt -is [bool]) "HasBluetooth must be boolean"
        if (Test-LiveWifi) {
            Assert-True $hasWifi "Live machine should report HasWifi = true"
        }
    }

    It "3. BtScanner StartScan/StopScan/Dispose lifecycle reports status cleanly without throwing" {
        [F28BtHelper]::Reset()
        $scanner = $null
        try {
            $scanner = [Activator]::CreateInstance($btScannerType, $true)
            $listType = [System.Collections.Generic.List`1].MakeGenericType(@($btDevType))
            $actionType = [System.Action`3].MakeGenericType(@($listType, [bool], [string]))
            $mi = [F28BtHelper].GetMethod("OnUpdated").MakeGenericMethod(@($btDevType))
            $del = [Delegate]::CreateDelegate($actionType, $mi)
            $ev = $btScannerType.GetEvent("Updated")
            $ev.AddEventHandler($scanner, $del)

            $scanner.StartScan($true)
            $signaled = [F28BtHelper]::Done.WaitOne(5000)
            Assert-True $signaled "BtScanner should report completion or radio-off status within 5s"
            Assert-True (([F28BtHelper]::LastCode -eq "off") -or ([F28BtHelper]::LastCount -ge 0)) "BtScanner must report 'off' or valid device list"

            $scanner.StopScan()
        }
        finally {
            if ($scanner) { $scanner.Dispose() }
        }
    }

    It "4. BtScanner merges addresses via ParseAddress/BuildSnapshotLocked, merges MatchBattery, and SortBt orders Connected->Paired->Available" {
        $scanner = $null
        try {
            $scanner = [Activator]::CreateInstance($btScannerType, $true)
            $parseAddr = $btScannerType.GetMethod("ParseAddress", $flags)
            $a1 = $parseAddr.Invoke($null, @("AA:BB:CC:DD:EE:FF", ""))
            $a2 = $parseAddr.Invoke($null, @($null, "Bluetooth#Bluetooth00:11:22:33:44:55-aa:bb:cc:dd:ee:ff"))
            Assert-True ($a1 -gt 0) "ParseAddress must parse colon-separated MAC"
            Assert-True ($a2 -gt 0) "ParseAddress must fallback-parse MAC from device Id"
            Assert-Equal $a1 $a2 "Both address formats for AA:BB:CC:DD:EE:FF must yield identical ulong"

            $rawById = $btScannerType.GetField("rawById", $flags).GetValue($scanner)

            $d1 = [Activator]::CreateInstance($btDevType, $true)
            $d1.Id = "dev1"; $d1.Name = ""; $d1.Address = $a1; $d1.Paired = $true; $d1.Connected = $false; $d1.IsAudio = $false; $d1.Signal = -65
            $d2 = [Activator]::CreateInstance($btDevType, $true)
            $d2.Id = "BluetoothLE#dev2"; $d2.Name = "Sony WH-1000XM5"; $d2.Address = $a1; $d2.Paired = $false; $d2.Connected = $true; $d2.IsAudio = $true; $d2.Signal = -45
            $d3 = [Activator]::CreateInstance($btDevType, $true)
            $d3.Id = "dev3"; $d3.Name = "Available Speaker"; $d3.Address = [uint64]123456; $d3.Paired = $false; $d3.Connected = $false; $d3.Signal = -30
            $d4 = [Activator]::CreateInstance($btDevType, $true)
            $d4.Id = "dev4"; $d4.Name = "Paired Mouse"; $d4.Address = [uint64]654321; $d4.Paired = $true; $d4.Connected = $false; $d4.Signal = -80

            $rawById["dev1"] = $d1
            $rawById["dev2"] = $d2
            $rawById["dev3"] = $d3
            $rawById["dev4"] = $d4

            $batDict = New-Object 'System.Collections.Generic.Dictionary[string,int]' ([StringComparer]::OrdinalIgnoreCase)
            $batDict["Sony WH-1000XM5"] = 85

            $rawDict = $batDict.PSObject.BaseObject
            $buildSnap = $btScannerType.GetMethod("BuildSnapshotLocked", $flags)
            $snap = $buildSnap.Invoke($scanner, [object[]]@($rawDict))
            Assert-Equal 3 $snap.Count "Duplicate address dev1+dev2 must merge into 1 device (total 3)"

            $merged = $snap | Where-Object { $_.Address -eq $a1 } | Select-Object -First 1
            Assert-NotNull $merged "Merged device must exist"
            Assert-True ($merged.Connected -and $merged.Paired -and $merged.IsAudio) "Merged device must combine Connected, Paired, IsAudio"
            Assert-Equal "Sony WH-1000XM5" $merged.Name "Merged device must preserve non-empty Name"
            Assert-Equal 85 $merged.Battery "MatchBattery must merge 85% battery for Sony WH-1000XM5"

            $matchBat = $btScannerType.GetMethod("MatchBattery", $flags)
            Assert-Equal -1 ($matchBat.Invoke($null, [object[]]@("Unknown Device", $rawDict))) "Unmatched device battery must be -1"

            $sortBt = $qsType.GetMethod("SortBt", $flags)
            $sorted = $sortBt.Invoke($null, (, $snap))
            Assert-Equal "Sony WH-1000XM5" $sorted[0].Name "SortBt[0] must be Connected device"
            Assert-Equal "Paired Mouse" $sorted[1].Name "SortBt[1] must be Paired device"
            Assert-Equal "Available Speaker" $sorted[2].Name "SortBt[2] must be Available device"
        }
        finally {
            if ($scanner) { $scanner.Dispose() }
        }
    }

    It "5. BtScanner Pair/Unpair/Connect/Disconnect guard invalid devices and return non-null error cleanly" {
        $emptyDev = [Activator]::CreateInstance($btDevType, $true)
        foreach ($mName in @("Pair", "Unpair", "Connect", "Disconnect")) {
            $m = $btScannerType.GetMethod($mName, [System.Reflection.BindingFlags]'Public,Static')
            $errNull = $m.Invoke($null, @($null))
            $errEmpty = $m.Invoke($null, @($emptyDev))
            Assert-True (-not [string]::IsNullOrEmpty($errNull)) "BtScanner.$mName(null) must return non-null error"
            Assert-True (-not [string]::IsNullOrEmpty($errEmpty)) "BtScanner.$mName(empty) must return non-null error"
        }
    }

    It "6. QuickSheet OpenWifi/OpenBluetooth Draw() renders radio-off action pills and populated lists with hit targets" {
        $isle = $null; $dw = $null; $qs = $null; $bmp = $null; $g = $null
        try {
            $isle = [System.Runtime.Serialization.FormatterServices]::GetUninitializedObject($islandType)
            $radios = [Activator]::CreateInstance($radioType, $true)
            $radios.HasWifi = $true; $radios.WifiOn = $false
            $radios.HasBluetooth = $true; $radios.BluetoothOn = $false
            $islandType.GetField("radios", $flags).SetValue($isle, $radios)

            $dw = [Activator]::CreateInstance($dwType, $flags, $null, @($isle), $null)
            $qs = [Activator]::CreateInstance($qsType, $flags, $null, @($isle, $dw), $null)
            $qsType.GetField("W", $flags).SetValue($qs, [float]360)
            $qsType.GetField("H", $flags).SetValue($qs, [float]420)
            $netType2 = Get-DeskmateType "NetWatcher"
            $netWatcher = [Activator]::CreateInstance($netType2, $true)
            $islandType.GetField("net", $flags).SetValue($isle, $netWatcher)

            $bmp = New-Object System.Drawing.Bitmap(360, 420)
            $g = [System.Drawing.Graphics]::FromImage($bmp)
            $p = $qsType.GetField("p", $flags).GetValue($qs)
            $p.G = $g
            $p.T = $inkType.GetField("Base", $flags).GetValue($null)
            $p.HalfPx = 0.5
            $p.Alpha = 1.0
            $qsType.GetField("g", $flags).SetValue($qs, $g)

            $bg = [System.Drawing.Color]::FromArgb(24, 24, 28)
            $drawMethod = $qsType.GetMethod("Draw", $flags)
            $hitsField = $qsType.GetField("hits", $flags)

            # A. Radio-off Wi-Fi
            $qsType.GetField("wifiView", $flags).SetValue($qs, $true)
            $qsType.GetField("btView", $flags).SetValue($qs, $false)
            $qsType.GetField("wifiScanStatus", $flags).SetValue($qs, [Enum]::Parse($scanStatusType, "RadioOff"))
            $g.Clear($bg)
            $hitsField.GetValue($qs).Clear()
            $drawMethod.Invoke($qs, $null)
            Assert-True ((Count-NonBgPixels $bmp $bg) -gt 100) "Radio-off Wi-Fi view must render visible pixels"
            Assert-True ((Get-HitIds $qs) -contains "wifiPowerOn") "Radio-off Wi-Fi view must register wifiPowerOn hit target"

            # B. Radio-off Bluetooth
            $qsType.GetField("wifiView", $flags).SetValue($qs, $false)
            $qsType.GetField("btView", $flags).SetValue($qs, $true)
            $qsType.GetField("btStatusCode", $flags).SetValue($qs, "off")
            $g.Clear($bg)
            $hitsField.GetValue($qs).Clear()
            $drawMethod.Invoke($qs, $null)
            Assert-True ((Count-NonBgPixels $bmp $bg) -gt 100) "Radio-off Bluetooth view must render visible pixels"
            Assert-True ((Get-HitIds $qs) -contains "btPowerOn") "Radio-off Bluetooth view must register btPowerOn hit target"

            # C. Populated Wi-Fi list
            $radios.WifiOn = $true
            $qsType.GetField("wifiView", $flags).SetValue($qs, $true)
            $qsType.GetField("btView", $flags).SetValue($qs, $false)
            $qsType.GetField("wifiScanStatus", $flags).SetValue($qs, [Enum]::Parse($scanStatusType, "Ok"))
            $netList = $qsType.GetField("nets", $flags).GetValue($qs)
            $netList.Clear()
            $n0 = [Activator]::CreateInstance($netType, $true)
            $n0.Ssid = "HomeWiFi"; $n0.Signal = 92; $n0.Connected = $true; $n0.Known = $true; $n0.Secured = $true
            $n1 = [Activator]::CreateInstance($netType, $true)
            $n1.Ssid = "GuestNet"; $n1.Signal = 65; $n1.Connected = $false; $n1.Secured = $false
            [void]$netList.Add($n0); [void]$netList.Add($n1)

            $g.Clear($bg)
            $hitsField.GetValue($qs).Clear()
            $drawMethod.Invoke($qs, $null)
            $wifiHits = Get-HitIds $qs
            Assert-True ((Count-NonBgPixels $bmp $bg) -gt 200) "Populated Wi-Fi list must render visible pixels"
            Assert-True ($wifiHits -contains "w0") "Populated Wi-Fi list must register w0 hit target"
            Assert-True ($wifiHits -contains "off0") "Connected Wi-Fi row must register off0 hit target"

            # D. Populated Bluetooth list
            $radios.BluetoothOn = $true
            $qsType.GetField("wifiView", $flags).SetValue($qs, $false)
            $qsType.GetField("btView", $flags).SetValue($qs, $true)
            $qsType.GetField("btStatusCode", $flags).SetValue($qs, "")
            $btList = $qsType.GetField("btDevices", $flags).GetValue($qs)
            $btList.Clear()
            $b0 = [Activator]::CreateInstance($btDevType, $true)
            $b0.Id = "b0"; $b0.Name = "AirPods Pro"; $b0.Connected = $true; $b0.Paired = $true; $b0.IsAudio = $true; $b0.Battery = 90
            $b1 = [Activator]::CreateInstance($btDevType, $true)
            $b1.Id = "b1"; $b1.Name = "Keychron K2"; $b1.Connected = $false; $b1.Paired = $false; $b1.IsAudio = $false
            [void]$btList.Add($b0); [void]$btList.Add($b1)

            $g.Clear($bg)
            $hitsField.GetValue($qs).Clear()
            $drawMethod.Invoke($qs, $null)
            $btHits = Get-HitIds $qs
            Assert-True ((Count-NonBgPixels $bmp $bg) -gt 200) "Populated Bluetooth list must render visible pixels"
            Assert-True ($btHits -contains "bt0") "Populated Bluetooth list must register bt0 hit target"
            Assert-True ($btHits -contains "btOff0") "Connected Bluetooth row must register btOff0 hit target"
            Assert-True ($btHits -contains "btAct1") "Available Bluetooth row must register btAct1 hit target"
        }
        finally {
            if ($g) { $g.Dispose() }
            if ($bmp) { $bmp.Dispose() }
            if ($qs) { $qs.Dispose() }
            if ($dw) { $dw.Dispose() }
        }
    }

    It "7. Lang.T returns English translations for all new Wi-Fi & Bluetooth keys without TypeInitializationException" {
        $langType.GetField("English", [System.Reflection.BindingFlags]'Public,Static').SetValue($null, $true)
        $tMethod = $langType.GetMethod("T", [System.Reflection.BindingFlags]'Public,Static')
        $expected = @{
            "Nyalakan Wi-Fi" = "Turn on Wi-Fi"
            "Nyalakan Bluetooth" = "Turn on Bluetooth"
            "Memindai perangkat…" = "Scanning for devices…"
            "Tersanding" = "Paired"
            "Sandingkan" = "Pair"
            "Perlu izin lokasi Windows" = "Windows location permission needed"
            "Bluetooth mati" = "Bluetooth is off"
            "Tidak ada adaptor Wi-Fi" = "No Wi-Fi adapter"
            "Tidak ada adaptor Bluetooth" = "No Bluetooth adapter"
            "Pengaturan lokasi" = "Location settings"
            "Tidak ada perangkat ditemukan" = "No devices found"
            "Tersedia" = "Available"
            "Menyandingkan…" = "Pairing…"
            "Lepas sandi" = "Unpair"
            "Menghubungkan…" = "Connecting…"
        }
        foreach ($k in $expected.Keys) {
            $actual = $tMethod.Invoke($null, @($k))
            Assert-Equal $expected[$k] $actual "English translation mismatch for '$k'"
        }
    }
}
