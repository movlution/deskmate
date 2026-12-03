<#
.SYNOPSIS
    Renders Deskmate's major surfaces offscreen, in dark and light theme, to PNG.

.DESCRIPTION
    Visual-verification harness for design-token work. Loads a built Deskmate exe through
    tests/common/DeskmateLoader.ps1, creates each window hidden and off screen, renders it at
    its natural or a fixed test size with DrawToBitmap, and disposes it. Nothing is ever shown
    or activated, so focus is never stolen.

    Usage: .\tests\render\render_surfaces.ps1 -BinaryPath tests\out\Deskmate.audit.exe [-OutDir dir] [-Only 'prefs-*','island-*']

    Output: <OutDir>/<surface>-dark.png, <OutDir>/<surface>-light.png,
            <OutDir>/contact-dark.png, <OutDir>/contact-light.png, <OutDir>/report.txt
    A surface that throws is listed as FAIL in report.txt and left out of the contact sheet;
    remaining surfaces still render, but the script exits nonzero if any failed.

    Isolation: the script always re-runs itself in a fresh 64-bit STA Windows PowerShell child
    with DESKMATE_DIR / DESKMATE_HOME pointing at a temp profile (the same mechanism
    tests/run_e2e.ps1 uses), DESKMATE_DOCK_DRY=1, and a seeded settings.ini (solid material,
    no wallpaper sync). The user's %APPDATA%\Deskmate is never read or written. The temp profile
    is wiped before and after the run.

    The render thread is DPI-unaware (96 DPI), DESKMATE_SCALE=1, reduced motion is on,
    language stays Indonesian (app default), and theme packs are cleared by Reset-DeskmateTheme.
    The default accent is used unless overridden. Live clock, date and battery can still vary.

    WM_PRINT gaps: DrawToBitmap leaves hosted WPF content black and edit/rich-edit text blank.
    SurfaceHelp.Overlay repaints those children on the capture: ElementHost through WPF
    RenderTargetBitmap, RichTextBox through EM_FORMATRANGE, and non-empty TextBox text through
    TextRenderer with the box's own font and colours (an approximation of the native edit).

    Layered surfaces:
    - Island: it is a WS_EX_LAYERED window presented with UpdateLayeredWindow, so DrawToBitmap
      shows nothing. Instead the script points Island's private Graphics/Painter at an offscreen
      bitmap and calls the private DrawView(view, w, h, now) for selected views and every panel
      page, under the app's own device scale (Island.scale = text size, Ink.LayoutText) so text
      size renders zoom the whole island as the app does. The shell is filled with the opaque
      Ink.Base.Bg token instead of live glass, because glass is a screen-capture composite and
      therefore not deterministic. The Island handle is never created, so no hooks, app bar, or
      tray are installed. Views render with empty data (no media, agents, messages), i.e. their
      empty states.
    - Dock bar: DockWindow's canvas is built with Place() on a fixed 1280x800 monitor (no handle
      needed) and the private Compose/DrawBar/Dividers/DrawSpan/DrawCenter/DrawTop steps of
      Render() run without Present(), which would create the layered handle. The app scan runs
      only when the handle exists, so the bar shows widgets and the Work button but no app icons.
    - Dock sheets (GlassSheet): production layout on a fixed 1280x720 monitor followed by
      MakeCanvas(), open spring snapped, then Render(), without creating a layered handle.
      Start skips Opening() and gets synthetic account, pins, catalog, and recents without
      enumerating Windows profile or shell data.

.PARAMETER BinaryPath
    Deskmate exe to load. Default: Deskmate.exe in the repo root. It is loaded, never run; build
    to a separate name (build.cmd Deskmate.inv.exe) when the app itself may be running.
.PARAMETER OutDir
    Output folder. Default: tests/out/surfaces. Old PNGs there are deleted on a full run.
.PARAMETER Only
    Optional surface-name wildcards to render only a subset (e.g. 'prefs-*').
    Set DESKMATE_SURFACES_DEBUG=1 for stack traces and a step log in <OutDir>/debug.log.
.PARAMETER Accent
    Accent to render with. Omitted: Ink.DefaultAccent, what a new install gets. '' renders
    Grafit (monochrome); '#RRGGBB' renders that accent. Applied the way the app does it: saved as
    the 'accent' setting and passed to Ink.SetAccent after every theme reset.
.PARAMETER Seed
    Fill the isolated profile with sample work data before rendering: three task lists, open,
    starred, due, overdue, completed and sub-tasks, and notes with label colours, tags, a pin
    and a checklist, so the Tasks/Notes surfaces show their non-empty states.
.PARAMETER TextScale
    Override the Windows text size in this child process only (100–225). No registry changes.
.PARAMETER VisualStyle
    Render Tactile or Calm in both themes.
#>
param(
    [string]$BinaryPath = '',
    [string]$OutDir = '',
    [string[]]$Only = @(),
    [string]$Accent = $null,
    [switch]$Seed,
    [ValidateRange(100, 225)][int]$TextScale = 100,
    [ValidateSet('tactile', 'calm')][string]$VisualStyle = 'tactile'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $BinaryPath) { $BinaryPath = Join-Path $root 'bin\Release\net10.0-windows10.0.19041.0\Deskmate.dll' }
if (-not $OutDir) { $OutDir = Join-Path $PSScriptRoot '..\out\surfaces' }

# ---------------------------------------------------------------------------
# Parent: isolate in a fresh 64-bit STA child process
# ---------------------------------------------------------------------------
if ($env:DESKMATE_SURFACES_CHILD -ne '1') {
    $BinaryPath = (Resolve-Path -LiteralPath $BinaryPath).Path
    # An accent that does not parse would make Ink.SetAccent fall back to Grafit without a word,
    # so a shell-quoted or hash-less value ("'#AE9DEB'", "AE9DEB") silently rendered monochrome.
    # Normalise what is clearly meant, refuse the rest.
    if ($PSBoundParameters.ContainsKey('Accent') -and $Accent) {
        $Accent = $Accent.Trim().Trim("'", '"').Trim()
        if ($Accent -notmatch '^#') { $Accent = '#' + $Accent }
        if ($Accent -notmatch '^#[0-9A-Fa-f]{6}$') { throw "-Accent must be '' or #RRGGBB, got '$Accent'" }
    }
    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    $OutDir = (Resolve-Path -LiteralPath $OutDir).Path
    # Stable per output folder: Settings > Umum prints the data folder, so a random name would
    # change the image, and one shared folder let a concurrent run into another output folder
    # wipe this run's profile underneath it. Wiped before and after.
    $outKey = [BitConverter]::ToString([Security.Cryptography.MD5]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($OutDir.ToLowerInvariant()))).Replace('-', '').Substring(0, 8)
    $profileDir = Join-Path ([IO.Path]::GetTempPath()) ('Deskmate\surfaces-profile-' + $outKey)
    Remove-Item -LiteralPath $profileDir -Recurse -Force -ErrorAction SilentlyContinue
    $dataDir = Join-Path $profileDir 'data'
    New-Item -ItemType Directory -Force -Path $dataDir, (Join-Path $profileDir 'home') | Out-Null
    # Opaque, wallpaper-independent look; the rest stays at app defaults
    Set-Content -LiteralPath (Join-Path $dataDir 'settings.ini') -Encoding UTF8 -Value @(
        'material=solid', 'glass=0', 'wall.sync=0', 'theme=gelap')

    $names = 'DESKMATE_SURFACES_CHILD', 'DESKMATE_DIR', 'DESKMATE_HOME', 'DESKMATE_DOCK_DRY', 'DESKMATE_SCALE', 'DESKMATE_TEST_BINARY',
        'DESKMATE_SURFACES_ACCENT', 'DESKMATE_SURFACES_SEED'
    $saved = @{}
    foreach ($n in $names) { $saved[$n] = [Environment]::GetEnvironmentVariable($n) }
    $ps = if ($BinaryPath -like '*.dll' -or $PSVersionTable.PSEdition -eq 'Core') {
        $pwshCmd = Get-Command pwsh -ErrorAction SilentlyContinue
        if ($pwshCmd) { $pwshCmd.Source } else { (Get-Process -Id $PID).Path }
    } else {
        $pwshCmd = Get-Command pwsh -ErrorAction SilentlyContinue
        if ($pwshCmd) { $pwshCmd.Source } else { Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe' }
    }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    try {
        $env:DESKMATE_SURFACES_CHILD = '1'
        $env:DESKMATE_DIR = $dataDir
        $env:DESKMATE_HOME = Join-Path $profileDir 'home'
        $env:DESKMATE_DOCK_DRY = '1'
        $env:DESKMATE_SCALE = '1'
        $env:DESKMATE_TEST_BINARY = $BinaryPath
        # An empty environment variable is a deleted one on Windows, so Grafit travels as 'none'
        $env:DESKMATE_SURFACES_ACCENT = $(if (-not $PSBoundParameters.ContainsKey('Accent')) { 'default' } elseif ([string]::IsNullOrEmpty($Accent)) { 'none' } else { $Accent })
        $env:DESKMATE_SURFACES_SEED = $(if ($Seed) { '1' } else { '0' })
        $childArgs = @('-NoProfile', '-NonInteractive', '-STA', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath, '-BinaryPath', $BinaryPath, '-OutDir', $OutDir,
            '-TextScale', ([string]$TextScale), '-VisualStyle', $VisualStyle)
        if ($Only.Count) { $childArgs += '-Only'; $childArgs += ($Only -join ',') }
        & $ps @childArgs
        $code = $LASTEXITCODE
    }
    finally {
        foreach ($n in $names) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) }
        Remove-Item -LiteralPath $profileDir -Recurse -Force -ErrorAction SilentlyContinue
    }
    Write-Host ("Runtime: {0:N1}s  Output: {1}" -f $sw.Elapsed.TotalSeconds, $OutDir)
    exit $code
}

# ---------------------------------------------------------------------------
# Child: render
# ---------------------------------------------------------------------------
if ($Only.Count -eq 1 -and $Only[0] -like '*,*') { $Only = $Only[0] -split ',' }

Add-Type -AssemblyName System.Drawing, System.Windows.Forms, PresentationCore, PresentationFramework, WindowsBase, WindowsFormsIntegration
$wpfRefs = @([AppDomain]::CurrentDomain.GetAssemblies() | Where-Object {
    -not $_.IsDynamic -and $_.Location -and $_.GetName().Name -ne 'Deskmate'
} | ForEach-Object { $_.Location } | Select-Object -Unique)
Add-Type -ReferencedAssemblies $wpfRefs -TypeDefinition @'
using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Forms.Integration;

public static class SurfaceHelp
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref FORMATRANGE l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    // DPI_AWARENESS_CONTEXT_UNAWARE: every window on this thread is 96 DPI
    public static void Unaware() { try { SetThreadDpiAwarenessContext(new IntPtr(-1)); } catch (EntryPointNotFoundException) { } }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct CHARRANGE { public int Min, Max; }
    [StructLayout(LayoutKind.Sequential)] struct FORMATRANGE { public IntPtr hdc, hdcTarget; public RECT rc, rcPage; public CHARRANGE chrg; }

    public static Rectangle ColorBounds(Bitmap bmp, Rectangle area, Color ink)
    {
        int left = area.Right, right = area.Left - 1, top = area.Bottom, bottom = area.Top - 1;
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
            {
                var p = bmp.GetPixel(x, y);
                int r = p.R - ink.R, g = p.G - ink.G, b = p.B - ink.B;
                if (r * r + g * g + b * b > 32 * 32) continue;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
            }
        return right < left ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
    }

    // WM_PRINT leaves hosted WPF content and rich edit text black or blank; paint those
    // children again on top of the captured client bitmap with their own renderers.
    public static void Overlay(Control root, Bitmap client)
    {
        using (var g = Graphics.FromImage(client)) Walk(root, root, g);
    }

    static void Walk(Control root, Control parent, Graphics g)
    {
        foreach (Control c in parent.Controls)
        {
            if (!c.IsHandleCreated || !IsVisibleStyle(c)) continue;
            var at = root.PointToClient(c.Parent.PointToScreen(c.Location));
            var r = new Rectangle(at, c.Size);
            var host = c as ElementHost;
            if (host != null && host.Child != null) { DrawWpf(host, g, r); continue; }
            var rich = c as RichTextBox;
            if (rich != null) { DrawRich(rich, g, r); continue; }
            var box = c as TextBox;
            if (box != null) { DrawBox(box, g, root.RectangleToClient(box.RectangleToScreen(box.ClientRectangle))); continue; }
            Walk(root, c, g);
        }
    }

    static bool IsVisibleStyle(Control c) { return (GetWindowLong(c.Handle, -16) & 0x10000000) != 0; }
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);

    static void DrawWpf(ElementHost host, Graphics g, Rectangle r)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using (var b = new SolidBrush(host.BackColor)) g.FillRectangle(b, r);
        var child = host.Child;
        var size = new System.Windows.Size(r.Width, r.Height);
        child.Measure(size);
        child.Arrange(new System.Windows.Rect(size));
        child.UpdateLayout();
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(r.Width, r.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        rtb.Render(child);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using (var ms = new MemoryStream())
        {
            enc.Save(ms);
            ms.Position = 0;
            using (var img = new Bitmap(ms)) g.DrawImageUnscaled(img, r.Location);
        }
    }

    // Edit controls skip their text under a parent's WM_PRINT; empty boxes keep the capture
    // so cue banners survive.
    static void DrawBox(TextBox box, Graphics g, Rectangle inner)
    {
        if (box.TextLength == 0) return;
        string s = box.UseSystemPasswordChar || box.PasswordChar != '\0' ? new string('\u25CF', box.TextLength) : box.Text;
        using (var b = new SolidBrush(box.BackColor)) g.FillRectangle(b, inner);
        var flags = TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix | (box.Multiline ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine)
            | (box.TextAlign == HorizontalAlignment.Center ? TextFormatFlags.HorizontalCenter : box.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left);
        TextRenderer.DrawText(g, s, box.Font, inner, box.ForeColor, box.BackColor, flags);
    }

    static void DrawRich(RichTextBox rich, Graphics g, Rectangle r)
    {
        using (var b = new SolidBrush(rich.BackColor)) g.FillRectangle(b, r);
        if (rich.TextLength == 0 || !rich.IsHandleCreated) return;
        // EM_FORMATRANGE works in twips
        const double Twips = 1440.0 / 96.0;
        var inner = rich.ClientRectangle;
        var area = new RECT
        {
            Left = (int)((r.X + 1) * Twips), Top = (int)((r.Y + 1) * Twips),
            Right = (int)((r.X + inner.Width - 1) * Twips), Bottom = (int)((r.Y + inner.Height - 1) * Twips)
        };
        IntPtr hdc = g.GetHdc();
        try
        {
            var fr = new FORMATRANGE { hdc = hdc, hdcTarget = hdc, rc = area, rcPage = area, chrg = new CHARRANGE { Min = 0, Max = -1 } };
            SendMessage(rich.Handle, 0x0439, (IntPtr)1, ref fr);
            SendMessage(rich.Handle, 0x0439, IntPtr.Zero, IntPtr.Zero);
        }
        finally { g.ReleaseHdc(hdc); }
    }
}
'@
[SurfaceHelp]::Unaware()

. (Join-Path $PSScriptRoot '..\common\DeskmateLoader.ps1')

$F = [Reflection.BindingFlags]'Public,NonPublic,Instance,Static'
$Ctl = [Windows.Forms.Control]
$createControl = $Ctl.GetMethod('CreateControl', [Reflection.BindingFlags]'NonPublic,Instance', $null, [Type[]]@([bool]), $null)
$onLoad = [Windows.Forms.Form].GetMethod('OnLoad', [Reflection.BindingFlags]'NonPublic,Instance')

Set-DeskmateStaticField 'Anim' 'Reduced' $true
$langType = Get-DeskmateType 'Lang'
$langType.GetField('English', $F).SetValue($null, $false)

# Type lookup without touching PowerShell's member adapter: some Deskmate types have members
# differing only by case (SelectedDay/selectedDay), which the adapter refuses to bind.
function TypeOf($obj) { return [Type]::GetTypeArray([object[]]@($obj))[0] }

function Get-Member2($obj, [string]$name) {
    $t = TypeOf $obj
    while ($t) {
        $fld = $t.GetField($name, $F); if ($fld) { return $fld.GetValue($obj) }
        $p = $t.GetProperty($name, $F); if ($p) { return $p.GetValue($obj, $null) }
        $t = $t.BaseType
    }
    throw "Member $name not found on $((TypeOf $obj).FullName)"
}

function Set-Member2($obj, [string]$name, $value) {
    $t = TypeOf $obj
    if ($value -is [psobject]) { $value = $value.psobject.BaseObject }
    while ($t) {
        $fld = $t.GetField($name, $F); if ($fld) { $fld.SetValue($obj, $value); return }
        $p = $t.GetProperty($name, $F); if ($p -and $p.CanWrite) { $p.SetValue($obj, $value, $null); return }
        $t = $t.BaseType
    }
    throw "Member $name not found on $((TypeOf $obj).FullName)"
}

function Invoke-Member2($obj, [string]$name, [object[]]$argv = @()) {
    $t = TypeOf $obj
    while ($t) {
        foreach ($m in $t.GetMethods($F)) {
            if ($m.Name -eq $name -and $m.DeclaringType -eq $t -and $m.GetParameters().Length -eq $argv.Length) { return $m.Invoke($obj, (Unwrap $argv)) }
        }
        $t = $t.BaseType
    }
    throw "Method $name/$($argv.Length) not found on $((TypeOf $obj).FullName)"
}

# PowerShell wraps pipeline values in PSObject; reflection binders need the real objects
function Unwrap([object[]]$argv) {
    $out = New-Object object[] $argv.Length
    for ($i = 0; $i -lt $argv.Length; $i++) {
        $a = $argv[$i]
        # No $(...) here: a subexpression would enumerate List arguments into object[]
        if ($a -is [psobject]) { $out[$i] = $a.psobject.BaseObject } else { $out[$i] = $a }
    }
    return , $out
}

function New-Deskmate([string]$typeName, [object[]]$argv = @()) {
    $t = Get-DeskmateType $typeName
    if (-not $t) { throw "Type $typeName not found" }
    # Instance only: with Static the type initializer also matches and binding turns ambiguous
    return [Activator]::CreateInstance($t, [Reflection.BindingFlags]'Public,NonPublic,Instance', $null, (Unwrap $argv), $null)
}

# Hidden, never shown: create handles, raise Load, size, render client area, dispose
function Trace([string]$msg) {
    if ($env:DESKMATE_SURFACES_DEBUG) { Add-Content -LiteralPath (Join-Path $OutDir 'debug.log') -Value "  $msg" }
}

function Ensure-Handles([Windows.Forms.Control]$c) {
    foreach ($child in @($c.Controls)) {
        if (-not $child.IsHandleCreated) { [void]$createControl.Invoke($child, @($true)) }
        Ensure-Handles $child
    }
}

function Render-Form([Windows.Forms.Form]$form, [int]$w, [int]$h, [scriptblock]$prep, [switch]$NaturalSize) {
    try {
        Trace 'created'
        $form.StartPosition = 'Manual'
        $form.ShowInTaskbar = $false
        $form.Location = New-Object Drawing.Point(-32000, -32000)
        [void]$createControl.Invoke($form, @($true))
        Trace 'handles'
        [void]$onLoad.Invoke($form, @([EventArgs]::Empty))
        Trace 'loaded'
        $form.Opacity = 1
        $form.Location = New-Object Drawing.Point(-32000, -32000)
        if (-not $NaturalSize) { $form.ClientSize = New-Object Drawing.Size($w, $h) }
        if ($prep) { & $prep $form }
        Trace 'prepared'
        if ($NaturalSize) { $w = $form.ClientSize.Width; $h = $form.ClientSize.Height }
        else { $form.ClientSize = New-Object Drawing.Size($w, $h) }
        $form.PerformLayout()
        # Controls added after the form got its handle stay handle-less while the form is
        # hidden, and WM_PRINT only reaches children that have a window: create them all.
        Ensure-Handles $form
        # No DoEvents: pumping lets deferred UI work (BeginInvoke, timers) run and some
        # surfaces never go idle; everything rendered here is laid out synchronously.
        $form.PerformLayout()
        Trace 'laid out'
        $full = New-Object Drawing.Bitmap($form.Width, $form.Height)
        try {
            $form.DrawToBitmap($full, (New-Object Drawing.Rectangle(0, 0, $form.Width, $form.Height)))
            $origin = $form.PointToScreen([Drawing.Point]::Empty)
            $cx = $origin.X - $form.Left; $cy = $origin.Y - $form.Top
            $client = $full.Clone((New-Object Drawing.Rectangle($cx, $cy, $w, $h)), [Drawing.Imaging.PixelFormat]::Format32bppArgb)
            [SurfaceHelp]::Overlay($form, $client)
            return $client
        }
        finally { $full.Dispose() }
    }
    finally {
        if (-not $form.IsDisposed) { $form.Dispose() }
    }
}

# Island stand-in: never gets a handle; only its fields and drawing code are used
$script:isle = $null
function Get-Island {
    if (-not $script:isle) { $script:isle = New-Deskmate 'Island' }
    return $script:isle
}

$viewType = Get-DeskmateType 'View'

function Render-IslandView([string]$viewName, [int]$page = -1) {
    $isle = Get-Island
    $view = [Enum]::Parse($viewType, $viewName)
    if ($page -ge 0) { Set-Member2 $isle 'page' $page }
    Set-Member2 $isle 'current' $view
    Set-Member2 $isle 'previous' $view
    # As IslandMotion renders: text zoom goes into one device scale over the whole logical
    # layout (Ink.LayoutText), never into the fonts alone. DPI is 1 in this process.
    $s = [single]($TextScale / 100.0)
    Set-Member2 $isle 'scale' $s
    Set-DeskmateStaticField 'Ink' 'useLayoutText' $true
    $bmp = $null; $g = $null
    try {
        $size = Invoke-Member2 $isle 'ViewSize' @($view)
        $radius = [single](Invoke-Member2 $isle 'ViewRadius' @($view, $size))
        $pad = 24
        $bw = [int][Math]::Ceiling(($size.Width + $pad * 2) * $s)
        $bh = [int][Math]::Ceiling(($size.Height + $pad * 2) * $s)
        $bmp = New-Object Drawing.Bitmap($bw, $bh, [Drawing.Imaging.PixelFormat]::Format32bppPArgb)
        $g = [Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = 'AntiAlias'
        $g.TextRenderingHint = 'AntiAliasGridFit'
        $g.InterpolationMode = 'HighQualityBicubic'
        $g.PixelOffsetMode = 'HighQuality'
        $g.CompositingQuality = 'AssumeLinear'
        # Neutral backdrop so light and dark shells both read
        $g.Clear([Drawing.Color]::FromArgb(255, 128, 128, 128))
        $g.ScaleTransform($s, $s)
        $base = Get-DeskmateStaticField 'Ink' 'Base'
        $shell = New-Object Drawing.RectangleF($pad, $pad, $size.Width, $size.Height)
        $path = Invoke-DeskmateStaticMethod 'Ink' 'Round' @($shell, $radius)
        $brush = New-Object Drawing.SolidBrush($base.Bg)
        $g.FillPath($brush, $path); $brush.Dispose()
        $painter = Get-Member2 $isle 'p'
        Set-Member2 $isle 'g' $g
        Set-Member2 $painter 'G' $g
        Set-Member2 $painter 'T' $base
        Set-Member2 $painter 'Alpha' ([single]1)
        Set-Member2 $painter 'HalfPx' ([single](0.5 / $s))
        Set-Member2 $isle 'shell' $shell
        $g.SetClip($path)
        $g.TranslateTransform($pad, $pad)
        Set-Member2 $isle 'originX' ([single]$pad)
        Set-Member2 $isle 'originY' ([single]$pad)
        [void](Invoke-Member2 $isle 'DrawView' @($view, [single]$size.Width, [single]$size.Height, [DateTime]::Now))
        $path.Dispose()
        $g.Dispose(); $g = $null
        $out = $bmp.Clone((New-Object Drawing.Rectangle(0, 0, $bw, $bh)), [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        return $out
    }
    finally {
        Set-DeskmateStaticField 'Ink' 'useLayoutText' $false
        Set-Member2 $isle 'g' $null
        if ($g) { $g.Dispose() }
        if ($bmp) { $bmp.Dispose() }
    }
}

# Exercise the real composite transform and hit publication, not just the fixed-size DrawView.
# Sample the widening shell before/after near-opaque tab paint at fractional DPI, at a corner
# where an origin derived from live shell width would move in screen pixels.
function Render-IslandOpening([int]$placement = 1) {
    $light = Get-DeskmateStaticField 'Ink' 'Light'
    $isle = New-Deskmate 'Island'
    $frames = $null; $strip = $null; $g = $null
    try {
        Reset-DeskmateTheme -Light $light
        Apply-Accent
        Set-DeskmateStaticField 'Ink' 'TextScale' ([single]($TextScale / 100.0))
        Set-DeskmateStaticField 'Ink' 'useLayoutText' $true
        Set-DeskmateStaticField 'Anim' 'Reduced' $false
        $s = [single]1.25
        $mon = [Drawing.Rectangle]::new(-1280, 42, 1280, 800)
        $panel = [Enum]::Parse($viewType, 'Panel')
        Set-Member2 $isle 'monitorPx' $mon
        Set-Member2 $isle 'placeMode' $placement
        Set-Member2 $isle 'placeInset' ([single]16)
        Set-Member2 $isle 'placeY' ([single]0.22)
        Set-Member2 $isle 'windowShown' $true
        Set-Member2 $isle 'current' $panel
        Set-Member2 $isle 'scale' $s
        Set-Member2 $isle 'page' 1
        Set-Member2 $isle 'prevPage' 1
        Set-Member2 $isle 'expanded' $true
        Set-Member2 $isle 'pointerInside' $true
        Set-Member2 $isle 'hoverId' 'tab1'
        $start = [DateTime]::new(2026, 11, 18, 10, 42, 0, [DateTimeKind]::Utc)
        Set-Member2 $isle 'switchedUtc' $start
        Set-Member2 $isle 'panelOpenedUtc' $start
        $size = Invoke-Member2 $isle 'ViewSize' @($panel)
        $sw = Get-Member2 $isle 'sw'; $sw.Target = $size.Width
        $sh = Get-Member2 $isle 'sh'; $sh.Target = $size.Height
        $pad = Get-DeskmateStaticField 'Island' 'Pad'
        $half = Get-DeskmateStaticField 'Island' 'BaseHalf'
        Set-Member2 $isle 'canvasHalf' $half
        Set-Member2 $isle 'canvasW' (2 * [int][Math]::Ceiling(($half + $pad) * $s))
        $top = [single](Get-Member2 $isle 'ShellTop')
        $tone = Get-DeskmateStaticField 'Ink' 'Base'
        $p = Get-Member2 $isle 'p'
        Set-Member2 $p 'HalfPx' ([single](0.5 / $s))
        $samples = @(@(145, ($size.Width * 0.94), 0.72), @(160, ($size.Width * 0.98), 0.82),
                     @(190, ($size.Width - 1.4), 0.94), @(250, ($size.Width - 0.4), 0.98), @(500, $size.Width, 1))
        $rowH = 54 + [int][Math]::Ceiling($top * $s)
        $stripW = [int][Math]::Ceiling(($size.Width + $pad * 2) * $s)
        $cropLeft = if ($placement -eq 0) { $mon.Left + [int](($mon.Width - $stripW) / 2) } else { $mon.Left }
        $frames = [Drawing.Bitmap]::new($stripW, $rowH * $samples.Count)
        $contact = [Drawing.Graphics]::FromImage($frames)
        $measured = @()
        try {
            for ($i = 0; $i -lt $samples.Count; $i++) {
                $ms = $samples[$i][0]; $w = [single]$samples[$i][1]
                $h = [single]($size.Height * $samples[$i][2])
                $sw.Value = $w; $sh.Value = $h
                $pxW = Invoke-Member2 $isle 'FrameWidth' @([single]($w / 2), [single]0)
                $at = Invoke-Member2 $isle 'CanvasAt' @($pxW, $w, $h)
                Set-Member2 $isle 'frameLeft' $at.X
                Set-Member2 $isle 'frameTop' $at.Y
                $shell = [Drawing.RectangleF]::new([single]($pxW / $s / 2 - $w / 2), $top, $w, $h)
                Set-Member2 $isle 'shell' $shell
                $strip = [Drawing.Bitmap]::new($pxW, $rowH, [Drawing.Imaging.PixelFormat]::Format32bppPArgb)
                $g = [Drawing.Graphics]::FromImage($strip)
                $g.SmoothingMode = 'AntiAlias'
                $g.TextRenderingHint = 'AntiAliasGridFit'
                $g.PixelOffsetMode = 'HighQuality'
                $g.CompositingQuality = 'AssumeLinear'
                $g.ScaleTransform($s, $s)
                $r = [single][Math]::Min(20, $h / 2)
                $path = Invoke-Member2 $isle 'ShellPath' @($shell, $r)
                try {
                    $g.SetClip($path)
                    $g.Clear($tone.Bg)
                }
                finally { $path.Dispose() }
                Set-Member2 $isle 'g' $g
                Set-Member2 $p 'G' $g
                [void](Invoke-Member2 $isle 'BeginHitFrame')
                [void](Invoke-Member2 $isle 'ClearHits')
                [void](Invoke-Member2 $isle 'DrawContent' @($start.AddMilliseconds($ms), $tone, $true))
                [void](Invoke-Member2 $isle 'PublishHits')
                $g.Dispose(); $g = $null
                if ($isle.IsHandleCreated) { throw 'Opening fixture unexpectedly created a native Island window' }
                $local = [Drawing.Rectangle]::new(0, 7 + [int]($top * $s), $pxW, 41)
                $pill = [SurfaceHelp]::ColorBounds($strip, $local, $tone.Accent)
                if ($pill.IsEmpty) { throw "Music tab has no visible selection at ${ms}ms" }
                $inside = [Drawing.Rectangle]::Inflate($pill, -8, -7)
                $glyph = [SurfaceHelp]::ColorBounds($strip, $inside, $tone.OnAccent)
                if ($glyph.IsEmpty) { throw "Music tab has no visible glyph at ${ms}ms" }
                $contact.DrawImageUnscaled($strip, $at.X - $cropLeft, $i * $rowH)
                $strip.Dispose(); $strip = $null
                $pill.Offset($at.X, $at.Y); $glyph.Offset($at.X, $at.Y)
                $pick = Invoke-Member2 $isle 'HitById' @('tab1')
                $hit = [Drawing.Rectangle]::Empty
                if ($pick) {
                    $hit = Invoke-Member2 $isle 'AccessibleHitBounds' @($pick)
                    $px = $pill.X + [int]($pill.Width / 2); $py = $pill.Y + [int]($pill.Height / 2)
                    $point = [Drawing.PointF]::new(($px - $at.X) / $s, ($py - $at.Y) / $s)
                    if (-not $hit.Contains($px, $py) -or (Invoke-Member2 $isle 'HitAt' @($point)) -ne 'tab1') {
                        throw "Music tab paint and published screen hit disagree at ${ms}ms (pill $pill, hit $hit)"
                    }
                }
                $measured += @{ Time = $ms; Pill = $pill; Glyph = $glyph; Hit = $hit }
            }
        }
        finally { $contact.Dispose() }
        $final = $measured[-1]
        if ($final.Hit.IsEmpty -or @($measured | Where-Object { -not $_.Hit.IsEmpty }).Count -lt 2) {
            throw 'Expected a stable published Music hit on multiple late opening frames'
        }
        foreach ($frame in $measured) {
            foreach ($part in 'Pill', 'Glyph', 'Hit') {
                $a = $frame[$part]; $b = $final[$part]
                if ($part -eq 'Hit' -and $a.IsEmpty) { continue }
                if ([Math]::Abs($a.Left - $b.Left) -gt 1 -or [Math]::Abs($a.Top - $b.Top) -gt 1 -or
                    [Math]::Abs($a.Right - $b.Right) -gt 1 -or [Math]::Abs($a.Bottom - $b.Bottom) -gt 1) {
                    throw "Music tab $part moved at $($frame.Time)ms (screen $a, settled $b)"
                }
            }
        }
        $out = $frames; $frames = $null
        return $out
    }
    finally {
        if ($g) { $g.Dispose() }
        if ($strip) { $strip.Dispose() }
        if ($frames) { $frames.Dispose() }
        Set-Member2 $isle 'g' $null
        $isle.Dispose()
        Set-DeskmateStaticField 'Ink' 'useLayoutText' $false
        Set-DeskmateStaticField 'Anim' 'Reduced' $true
    }
}

# Dock pieces get a fixed 1280x800 monitor so layout does not depend on the real screen
function New-DockWindow {
    $dw = New-Deskmate 'DockWindow' @((Get-Island))
    $dt = $dw.GetType()
    $iconsField = $dt.GetField('fallbackIcons', $F)
    if ($iconsField -and $null -eq $iconsField.GetValue($dw)) { $iconsField.SetValue($dw, [Activator]::CreateInstance($iconsField.FieldType, $true)) }
    $want = [int][Math]::Ceiling([double](Get-Member2 $dw 'BarH') + [double](Get-Member2 $dw 'Edge'))
    $dt.GetField('mon', $F).SetValue($dw, (New-Object Drawing.Rectangle(0, 0, 1280, 800)))
    $dt.GetField('area', $F).SetValue($dw, (New-Object Drawing.Rectangle(0, (800 - $want), 1280, $want)))
    $dt.GetField('scale', $F).SetValue($dw, [single]1)
    return $dw
}

# GlassSheet.OpenAt without CreateHandle/Show/Present/Activate. A fixture can replace Opening.
function Render-Sheet([string]$typeName, [scriptblock]$Opening = $null) {
    $dw = New-DockWindow
    $sheet = $null
    try {
        $sheet = New-Deskmate $typeName @((Get-Island), $dw)
        $gt = Get-DeskmateType 'GlassSheet'
        $mon = [Drawing.Rectangle]::new(0, 0, 1280, 720)
        $barTop = $mon.Bottom - 64
        $gt.GetField('scale', $F).SetValue($sheet, [single]1)
        if ($Opening) { & $Opening $sheet }
        else {
            $layoutText = New-Deskmate 'Ink+LayoutText' @($true)
            try { [void](Invoke-Member2 $sheet 'Opening' @($mon, $barTop)) }
            finally { ([IDisposable]$layoutText).Dispose() }
        }
        [void](Invoke-Member2 $sheet 'FitLayout' @($mon, $barTop))
        $scale = Get-Member2 $sheet 'scale'
        $w = [int][Math]::Ceiling((Get-Member2 $sheet 'W') * $scale)
        $h = [int][Math]::Ceiling((Get-Member2 $sheet 'H') * $scale)
        [void](Invoke-Member2 $sheet 'MakeCanvas' @($w, $h))
        $open = $gt.GetField('open', $F).GetValue($sheet)
        [void]$open.GetType().GetMethod('Snap', $F).Invoke($open, @([single]1))
        [void]$gt.GetMethod('Render', $F).Invoke($sheet, $null)
        $canvas = $gt.GetField('canvas', $F).GetValue($sheet)
        if (-not $canvas) { throw 'GlassSheet.canvas is null after Render()' }
        return Flatten $canvas
    }
    finally {
        if ($sheet) { [void]([IDisposable].GetMethod('Dispose').Invoke($sheet, $null)) }
        $dw.Dispose()
    }
}

# Layered canvases are premultiplied with transparent edges: put them on the neutral backdrop
function Flatten([Drawing.Bitmap]$src) {
    $out = New-Object Drawing.Bitmap($src.Width, $src.Height, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($out)
    $g.Clear([Drawing.Color]::FromArgb(255, 128, 128, 128))
    $g.DrawImageUnscaled($src, 0, 0)
    $g.Dispose()
    return $out
}

function Render-DockBar {
    $dw = New-DockWindow
    try {
        Set-Member2 $dw 'shown' $true
        Invoke-Member2 $dw 'Place'
        $reveal = Get-Member2 $dw 'reveal'
        [void]$reveal.GetType().GetMethod('Snap', $F).Invoke($reveal, @([single]1))
        $g = Get-Member2 $dw 'g'
        $painter = Get-Member2 $dw 'p'
        Set-Member2 $painter 'T' (Get-DeskmateStaticField 'Ink' 'Base')
        Set-Member2 $painter 'Alpha' ([single]1)
        Set-Member2 $painter 'HalfPx' ([single]0.5)
        $g.Clear([Drawing.Color]::Transparent)
        Invoke-Member2 $dw 'Compose'
        $center = Get-Member2 $dw 'centerPill'
        $left = Get-Member2 $dw 'leftPill'
        $right = Get-Member2 $dw 'rightPill'
        Invoke-Member2 $dw 'DrawBar' @($center, [single](Get-Member2 $dw 'Radius'))
        Invoke-Member2 $dw 'Dividers'
        Invoke-Member2 $dw 'DrawSpan' @($left, $true)
        Invoke-Member2 $dw 'DrawSpan' @($right, $false)
        Invoke-Member2 $dw 'DrawCenter'
        Invoke-Member2 $dw 'DrawTop'
        $g.Flush()
        # Crop the full-monitor-wide canvas to the capsule plus a margin
        $bar = [Drawing.RectangleF]::Union([Drawing.RectangleF]::Union($center, $(if ($left.IsEmpty) { $center } else { $left })), $(if ($right.IsEmpty) { $center } else { $right }))
        $flat = Flatten (Get-Member2 $dw 'canvas')
        $crop = [Drawing.Rectangle]::Intersect((New-Object Drawing.Rectangle(0, 0, $flat.Width, $flat.Height)),
            [Drawing.Rectangle]::Round((New-Object Drawing.RectangleF(($bar.X - 24), ($bar.Y - 24), ($bar.Width + 48), ($bar.Height + 48)))))
        $out = $flat.Clone($crop, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $flat.Dispose()
        return $out
    }
    finally { $dw.Dispose() }
}

function New-SampleBitmap([int]$w, [int]$h) {
    $bmp = New-Object Drawing.Bitmap($w, $h)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $lg = New-Object Drawing.Drawing2D.LinearGradientBrush((New-Object Drawing.Rectangle(0, 0, $w, $h)), [Drawing.Color]::FromArgb(255, 40, 70, 120), [Drawing.Color]::FromArgb(255, 220, 160, 90), 35)
    $g.FillRectangle($lg, 0, 0, $w, $h); $lg.Dispose()
    $font = New-Object Drawing.Font('Segoe UI', 20)
    $g.DrawString('Sample screenshot: nama@contoh.id  0812-3456-7890', $font, [Drawing.Brushes]::White, 30, 40)
    $g.FillRectangle([Drawing.Brushes]::WhiteSmoke, 30, 110, $w - 60, $h - 150)
    $g.DrawString('Lorem ipsum dolor sit amet, rahasia token = abc123', $font, [Drawing.Brushes]::Black, 50, 140)
    $font.Dispose(); $g.Dispose()
    return $bmp
}

function Invoke-Static([string]$typeName, [string]$method, [object[]]$argv = @()) {
    $t = Get-DeskmateType $typeName
    $m = $t.GetMethods($F) | Where-Object { $_.Name -eq $method -and $_.GetParameters().Length -eq $argv.Length } | Select-Object -First 1
    if (-not $m) { throw "Method $typeName.$method/$($argv.Length) not found" }
    # Comma: an empty collection returned bare would unroll to $null
    return , $m.Invoke($null, (Unwrap $argv))
}

# Accent: omitted = what a new install gets (no saved key); otherwise saved like the picker does
$accentMode = $env:DESKMATE_SURFACES_ACCENT
if (-not $accentMode -or $accentMode -eq 'default') { $accentHex = [string](Get-DeskmateType 'Ink').GetField('DefaultAccent', $F).GetValue($null) }
elseif ($accentMode -eq 'none') { $accentHex = '' }
else { $accentHex = $accentMode }
$accentSaved = $accentMode -and $accentMode -ne 'default'

# Applied after every theme reset and checked, so a wrong accent fails the surface instead of
# quietly rendering Grafit
function Apply-Accent {
    Invoke-DeskmateStaticMethod 'Ink' 'SetAccent' @([string]$accentHex)
    if ($accentSaved) { (Get-Member2 (Get-Island) 'settings').Set('accent', $accentHex) }
    $base = Get-DeskmateStaticField 'Ink' 'Base'
    if ($accentHex -and $base.Accent.ToArgb() -eq $base.Text.ToArgb()) { throw "Accent $accentHex did not apply: Ink.Base.Accent is still the text ink" }
}

# Sample work data through the app's own model, so the files match whatever format it writes
function Seed-WorkData {
    $todoType = Get-DeskmateType 'TodoItem'
    $todos = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($todoType))
    $today = [DateTime]::Today
    $rows = @(
        @{ Title = 'Siapkan slide rapat mingguan'; Star = $true; Due = $today.AddHours(15) },
        @{ Title = 'Balas email dosen pembimbing'; Due = $today.AddDays(-1).AddHours(9) },
        @{ Title = 'Revisi bab 3: metodologi'; ListName = 'Kuliah'; Due = $today.AddDays(3).AddHours(23).AddMinutes(59); Notes = 'Tambahkan diagram alur dan contoh data.' },
        @{ Title = 'Baca jurnal pembanding'; ListName = 'Kuliah' },
        @{ Title = 'Bayar listrik'; ListName = 'Rumah'; Star = $true },
        @{ Title = 'Beli galon'; ListName = 'Rumah'; Done = $true; DoneAt = $today.AddHours(8) },
        @{ Title = 'Rapikan folder proyek'; Done = $true; DoneAt = $today.AddDays(-1).AddHours(17) },
        @{ Title = 'Kirim laporan keuangan'; Due = $today.AddDays(1).AddHours(10) }
    )
    $parent = $null
    for ($i = 0; $i -lt $rows.Count; $i++) {
        $t = [Activator]::CreateInstance($todoType)
        Set-Member2 $t 'Position' $i
        Set-Member2 $t 'Created' $today.AddDays(-2).AddMinutes($i)
        foreach ($k in $rows[$i].Keys) {
            $v = $rows[$i][$k]
            if ($v -is [DateTime] -and $k -in 'Due', 'DoneAt') { $v = [Nullable[DateTime]]$v }
            Set-Member2 $t $k $v
        }
        if ($i -eq 2) { $parent = $t }
        [void]$todos.Add($t)
    }
    # One subtask under the thesis chapter
    $sub = [Activator]::CreateInstance($todoType)
    Set-Member2 $sub 'Title' 'Cek ulang rumus regresi'
    Set-Member2 $sub 'ListName' 'Kuliah'
    Set-Member2 $sub 'ParentId' (Get-Member2 $parent 'Id')
    [void]$todos.Add($sub)
    [void](Invoke-Static 'TodoFile' 'Save' (, $todos))
    $reg = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType((Get-DeskmateType 'TaskListInfo')))
    [void](Invoke-Static 'TaskLists' 'Ensure' @($reg, $todos))
    [void](Invoke-Static 'TaskLists' 'Save' (, $reg))

    $metaType = Get-DeskmateType 'NoteMeta'
    $meta = Invoke-Static 'NoteFiles' 'LoadMeta'
    $pins = Invoke-Static 'NoteFiles' 'LoadPins'
    $notes = @(
        @{ Title = 'Ide fitur rilis 2.9'; Body = "Dock bisa menampilkan cuaca per jam.`nTema mengikuti wallpaper.`n`n- [x] Kumpulkan masukan`n- [ ] Tulis spesifikasi`n- [ ] Prototipe"; Color = 'violet'; Labels = 'kerja,ide'; Pin = $true },
        @{ Title = 'Belanja mingguan'; Body = "- [ ] Beras 5 kg`n- [x] Telur`n- [ ] Sabun cuci"; Color = 'emerald'; Labels = 'rumah' },
        @{ Title = 'Catatan rapat 18 Nov'; Body = 'Target sprint: perbaiki sinkron Google Tasks, lalu rapikan tampilan catatan.'; Color = 'amber'; Labels = 'kerja' },
        @{ Title = 'Kutipan'; Body = 'Kesederhanaan adalah kecanggihan tertinggi.'; Color = ''; Labels = '' }
    )
    foreach ($n in $notes) {
        $path = Invoke-Static 'NoteFiles' 'NewPath'
        [void](Invoke-Static 'NoteFiles' 'Write' @($path, (Invoke-Static 'NoteFiles' 'JoinNote' @($n.Title, $n.Body))))
        $key = Invoke-Static 'NoteFiles' 'KeyOf' @($path)
        $m = [Activator]::CreateInstance($metaType)
        Set-Member2 $m 'Key' $key; Set-Member2 $m 'Color' $n.Color; Set-Member2 $m 'Labels' $n.Labels
        $meta[$key] = $m
        if ($n.Pin) { [void](Invoke-Static 'NoteFiles' 'SetPin' @($pins, $path, $true)) }
    }
    [void](Invoke-Static 'NoteFiles' 'SaveMeta' (, $meta))
}
if ($env:DESKMATE_SURFACES_SEED -eq '1') {
    try { Seed-WorkData }
    catch {
        $e = $_.Exception; while ($e.InnerException) { $e = $e.InnerException }
        throw "Seeding sample work data failed: $($e.GetType().Name): $($e.Message)`n$($e.StackTrace)`n$($_.ScriptStackTrace)"
    }
}

# ---------------------------------------------------------------------------
# Surface catalogue: name -> scriptblock returning a Bitmap
# ---------------------------------------------------------------------------
$surfaces = [ordered]@{}

# The hub plus every Settings page, straight from PrefsWindow.Sections so a new page is never missed
$prefIds = @('hub') + @((Get-DeskmateType 'PrefsWindow').GetField('Sections', $F).GetValue($null) | ForEach-Object { $_[0] })
foreach ($id in $prefIds) {
    $surfaces["prefs-$id"] = [scriptblock]::Create("Render-Form (New-Deskmate 'PrefsWindow' @(Get-Island)) 1040 720 { param(`$win) `$win.Go('$id') }")
}
$surfaces['prefs-hub-compact'] = { Render-Form (New-Deskmate 'PrefsWindow' @(Get-Island)) 680 820 $null }
$surfaces['prefs-look-compact'] = { Render-Form (New-Deskmate 'PrefsWindow' @(Get-Island)) 680 820 { param($win) $win.Go('look') } }
$surfaces['prefs-dock-compact'] = { Render-Form (New-Deskmate 'PrefsWindow' @(Get-Island)) 680 820 { param($win) $win.Go('dock') } }
$surfaces['prefs-search-otp'] = {
    Render-Form (New-Deskmate 'PrefsWindow' @(Get-Island)) 680 820 {
        param($win)
        (Get-Member2 $win 'search').Text = 'OTP'
        [void](Invoke-Member2 $win 'ApplySearch')
    }
}
$surfaces['prefs-ai-dictation-on'] = {
    $settings = Get-Member2 (Get-Island) 'settings'
    $old = $settings.GetBool('dictate', $false)
    $settings.Set('dictate', $true)
    try { Render-Form (New-Deskmate 'PrefsWindow' @(Get-Island)) 1040 720 { param($win) $win.Go('ai') } }
    finally { $settings.Set('dictate', $old) }
}
$surfaces['prefs-messages-semua'] = {
    $settings = Get-Member2 (Get-Island) 'settings'
    $old = $settings.Get('notif.banner', 'auto')
    $settings.Set('notif.banner', 'semua')
    try { Render-Form (New-Deskmate 'PrefsWindow' @(Get-Island)) 1040 720 { param($win) $win.Go('messages') } }
    finally { $settings.Set('notif.banner', $old) }
}
# The board/list choice is saved in settings, so every task surface sets it explicitly
function Set-TaskMode($win, [int]$mode) {
    $win.SelectTab(0)
    (Get-Member2 $win 'taskMode').Selected = $mode
    [void](Invoke-Member2 $win 'ApplyTab')
    [void](Invoke-Member2 $win 'RefillTasks' @([string]$null))
}
$surfaces['work-tasks'] = { Render-Form (New-Deskmate 'WorkWindow' @(Get-Island)) 980 680 { param($win) Set-TaskMode $win 0 } }
$surfaces['work-notes'] = { Render-Form (New-Deskmate 'WorkWindow' @(Get-Island)) 980 680 { param($win) $win.SelectTab(1) } }
$surfaces['work-board'] = { Render-Form (New-Deskmate 'WorkWindow' @(Get-Island)) 980 680 { param($win) Set-TaskMode $win 1 } }
# Narrow window: rail hides and the title doubles as the list picker
$surfaces['work-tasks-compact'] = { Render-Form (New-Deskmate 'WorkWindow' @(Get-Island)) 560 600 { param($win) Set-TaskMode $win 0 } }
$surfaces['tour'] = {
    # The real steps for the harness island; reflection keeps the TourStep[] intact
    $isle = Get-Island
    $steps = (TypeOf $isle).GetMethod('TourSteps', $F).Invoke($isle, $null)
    Render-Form (New-Deskmate 'TourCard' @($isle, $steps)) 0 0 $null -NaturalSize
}
$surfaces['tour-agents'] = {
    $isle = Get-Island
    $steps = (TypeOf $isle).GetMethod('TourSteps', $F).Invoke($isle, $null)
    $at = 0
    while ($at -lt $steps.Length -and -not $steps[$at].OpenSettings) { $at++ }
    if ($at -ge $steps.Length) { throw 'Tour has no Settings action' }
    Render-Form (New-Deskmate 'TourCard' @($isle, $steps)) 0 0 { param($win) [void](Invoke-Member2 $win 'Go' @($at)) } -NaturalSize
}
$surfaces['whatsnew'] = {
    $noteType = Get-DeskmateType 'WhatsNew+Note'
    $notes = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($noteType))
    $all = (Get-DeskmateType 'WhatsNew').GetField('Notes', $F).GetValue($null)
    [void]$notes.Add($all[0]); [void]$notes.Add($all[1])
    Render-Form (New-Deskmate 'WhatsNewWindow' (, $notes)) 0 0 $null -NaturalSize
}
$surfaces['kitask-confirm'] = { Render-Form (New-Deskmate 'KitAsk' @('Hapus tugas "Laporan mingguan"? Tindakan ini tidak bisa dibatalkan.', $true, 'Hapus', 'Batal', $null, 'Tutup')) 0 0 $null -NaturalSize }
$surfaces['kitask-notice'] = { Render-Form (New-Deskmate 'KitAsk' @('Pengaturan berhasil diekspor ke Dokumen.', $false, '', '', $null, 'Tutup')) 0 0 $null -NaturalSize }
$surfaces['google-event'] = { Render-Form (New-Deskmate 'GoogleEventDialog' @((Get-Island), [DateTime]'2026-11-18')) 0 0 $null -NaturalSize }
function New-PrompterSample {
    New-Deskmate 'PrompterSetup' @("Selamat pagi semuanya.`nHari ini kita membahas rilis 2.9.", 140, 34, $false, 85, $false)
}
$surfaces['prompter-setup'] = {
    Render-Form (New-PrompterSample) 0 0 {
        param($win)
        # Keep a 1280x720 work-area regression fixture even on a larger monitor. Reserve
        # 40 px for the taskbar, cap outer bounds (including chrome), and let OnResize reflow.
        $win.Size = [Drawing.Size]::new([Math]::Min($win.Width, 1280), [Math]::Min($win.Height, 680))
    } -NaturalSize
}
$surfaces['prompter-setup-compact'] = { Render-Form (New-PrompterSample) 720 560 $null }
function Render-Chat([switch]$Compact) {
    $isle = Get-Island
    $bounds = Get-Member2 $isle 'chatBounds'
    $area = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    # Give ChatWindow remembered bounds so OnHandleCreated never asks for Island.Handle.
    Set-Member2 $isle 'chatBounds' ([Drawing.Rectangle]::new($area.X, $area.Y, 520, 640))
    try {
        if ($Compact) {
            $chatList = [Collections.Generic.List``1].MakeGenericType((Get-DeskmateType 'ChatMsg'))
            Set-Member2 $isle 'chatCleared' ([Activator]::CreateInstance($chatList))
            Render-Form (New-Deskmate 'ChatWindow' @($isle)) 340 600 {
                param($win)
                $win.SetDraft("Ringkas rencana pekan ini.`r`nTambahkan agenda rapat.`r`nSusun pekerjaan utama.`r`nTinjau tenggat besok.`r`nSiapkan bahan diskusi.`r`nSimpan daftar tindakan.`r`nBuat pengingat.")
            }
        }
        else { Render-Form (New-Deskmate 'ChatWindow' @($isle)) 520 640 $null }
    }
    finally {
        Set-Member2 $isle 'chatBounds' $bounds
        if ($Compact) { Set-Member2 $isle 'chatCleared' $null }
    }
}
$surfaces['suruh-chat'] = { Render-Chat }
$surfaces['suruh-chat-compact'] = { Render-Chat -Compact }
$surfaces['agent-prompt'] = {
    $session = [Activator]::CreateInstance((Get-DeskmateType 'AgentSession'), $true)
    # A live session: started 25 minutes ago, active just now
    Set-Member2 $session 'StartedUtc' ([DateTime]::UtcNow.AddMinutes(-25))
    Set-Member2 $session 'LastUtc' ([DateTime]::UtcNow)
    Set-Member2 $session 'Project' 'Rapat mingguan'
    Set-Member2 $session 'State' ([Enum]::Parse((Get-DeskmateType 'AgentState'), 'Working'))
    $stepType = Get-DeskmateType 'PlanStep'
    $plan = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($stepType))
    $step = [Activator]::CreateInstance($stepType, $true)
    $step.Text = 'Meninjau agenda rapat dan menyusun daftar tindakan bersama tim untuk pekan berikutnya'
    $step.Status = 1
    $plan.Add($step)
    Set-Member2 $session 'Plan' $plan
    Render-Form (New-Deskmate 'AgentPromptBox' @((Get-Island), $session)) 0 0 $null -NaturalSize
}
$surfaces['redact'] = { Render-Form (New-Deskmate 'RedactWindow' @(New-SampleBitmap 900 500)) 1100 720 $null }
$surfaces['wifi-pass'] = {
    $net = [Activator]::CreateInstance((Get-DeskmateType 'Wifi+Net'), $true)
    Set-Member2 $net 'Ssid' 'Kantor-5G'
    Render-Form (New-Deskmate 'WifiPassBox' @($net, $null)) 0 0 $null -NaturalSize
}
$surfaces['feedback'] = { Render-Form (New-Deskmate 'FeedbackWindow') 0 0 $null -NaturalSize }
$surfaces['words'] = { Render-Form (New-Deskmate 'WordsWindow') 0 0 $null -NaturalSize }
$surfaces['task-editor'] = {
    $item = [Activator]::CreateInstance((Get-DeskmateType 'TodoItem'), $true)
    Set-Member2 $item 'Title' 'Siapkan slide rapat'
    Render-Form (New-Deskmate 'TaskEditor' @($item, $null)) 0 0 $null -NaturalSize
}
$surfaces['list-name'] = { Render-Form (New-Deskmate 'ListNameDialog' @('Daftar baru', 'Kuliah', $false, '')) 0 0 $null -NaturalSize }
$surfaces['priority-prompt'] = {
    $l = New-Object 'Collections.Generic.List[string]'; $l.Add('Revisi bab 3'); $l.Add('Balas email dosen')
    Render-Form (New-Deskmate 'PriorityPromptDialog' (, $l)) 0 0 $null -NaturalSize
}
$surfaces['note-box'] = {
    # Rak plus both connected destinations, so the footer exercises its widest state.
    $t = New-Object 'Collections.Generic.List[string]'; $t.Add('rak'); $t.Add('todoist'); $t.Add('notion')
    Render-Form (New-Deskmate 'NoteBox' @($t, 'rak', $null, 'Siapkan agenda rapat mingguan.')) 0 0 $null -NaturalSize
}
$surfaces['sheet-calendar'] = { Render-Sheet 'CalendarSheet' }
$surfaces['sheet-quick'] = { Render-Sheet 'QuickSheet' }
$surfaces['sheet-start'] = {
    # Replace Opening, which reads the real account, starts catalog/recent scans and
    # may import Windows Start pins. Use the real layout and drawing with fixture data.
    Render-Sheet 'StartCard' -Opening {
        param($sheet)
        Set-Member2 $sheet 'userName' 'Rani Pratama'
        $entryType = Get-DeskmateType 'Island+AppEntry'
        $listType = [Collections.Generic.List``1].MakeGenericType($entryType)
        $fixtures = @{
            pins = @(@('Kalender', ''), @('Lembar kerja', ''), @('Pemutar musik', ''))
            recent = @(@('Laporan kuartal 3.docx', '2 jam lalu'), @('Anggaran 2027.xlsx', '5 jam lalu'), @('Foto tim.png', 'Kemarin'))
            catalog = @(@('Editor gambar', ''), @('Kalender', ''), @('Lembar kerja', ''), @('Pemutar musik', ''), @('Penampil PDF', ''))
        }
        foreach ($name in 'pins', 'recent', 'catalog') {
            $entries = [Activator]::CreateInstance($listType)
            foreach ($row in $fixtures[$name]) {
                $e = [Activator]::CreateInstance($entryType, $true)
                $e.Name = $row[0]
                $e.Sub = $row[1]
                $e.File = $name -eq 'recent'
                $e.Asked = $true # Keep the app's placeholder; no shell icon lookup.
                $entries.Add($e)
            }
            if ($name -eq 'catalog') { Set-DeskmateStaticField 'StartCard' 'catalog' $entries }
            else { Set-Member2 $sheet $name $entries }
        }
    }
}
$surfaces['sheet-weather'] = { Render-Sheet 'WeatherSheet' }
$surfaces['dock-bar'] = { Render-DockBar }
foreach ($v in 'Idle', 'Volume', 'Timer') {
    $surfaces["island-$($v.ToLower())"] = [scriptblock]::Create("Render-IslandView '$v'")
}
# The HUD shows what the last volume event set; seed one as the app's first reading does
$surfaces['island-volume'] = {
    [void](Invoke-Member2 (Get-Island) 'OnVolume' @([single]0.62, $false, $true))
    Render-IslandView 'Volume'
}
function Render-GuardToast([bool]$ram) {
    $isle = Get-Island
    $toast = [Activator]::CreateInstance((Get-DeskmateType 'Toast'))
    $alert = [Activator]::CreateInstance((Get-DeskmateType 'GuardAlert'))
    $alert.Title = 'Google Chrome'; $alert.Ram = $ram; $alert.Cpu = 38; $alert.Bytes = 6442450944; $alert.For = [TimeSpan]::FromMinutes(3)
    $toast.View = [Enum]::Parse($viewType, 'Guard'); $toast.Data = $alert
    Set-Member2 $isle 'toast' $toast
    try { Render-IslandView 'Guard' } finally { Set-Member2 $isle 'toast' $null }
}
$surfaces['island-guard-cpu'] = { Render-GuardToast $false }
$surfaces['island-guard-ram'] = { Render-GuardToast $true }
# Convert box over placeholder files; options folded or open
function Render-ConvertBox([string[]]$names, [bool]$open) {
    $isle = Get-Island
    $dir = Join-Path $env:TEMP ("deskmate-convert-render-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $dir | Out-Null
    $files = New-Object 'Collections.Generic.List[string]'
    foreach ($n in $names) {
        $p = Join-Path $dir $n
        if ($n -like '*.png') { $b = New-Object Drawing.Bitmap(64, 48); $b.Save($p); $b.Dispose() } else { [IO.File]::WriteAllBytes($p, [byte[]]@(0)) }
        $files.Add($p)
    }
    (Get-Member2 $isle 'settings').Set('convert.options', $open)
    try {
        [void](Invoke-Member2 $isle 'OpenConvert' @(, $files.ToArray()))
        Render-IslandView 'Convert'
    }
    finally {
        [void](Invoke-Member2 $isle 'CloseConvert')
        Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
$surfaces['island-convert-images'] = { Render-ConvertBox @('page1.png', 'page2.png', 'page10.png') $false }
$surfaces['island-convert-images-options'] = { Render-ConvertBox @('page1.png', 'page2.png') $true }
$surfaces['island-convert-pdf'] = { Render-ConvertBox @('report.pdf') $true }
$surfaces['island-convert-video'] = { Render-ConvertBox @('clip.mov') $true }
$surfaces['island-convert-mixed'] = { Render-ConvertBox @('cover.png', 'notes.docx', 'scan.pdf') $false }
$pageNames = (Get-DeskmateType 'Island').GetField('PageNames', $F).GetValue($null)
for ($i = 0; $i -lt $pageNames.Length; $i++) {
    $surfaces["island-panel-$i-$($pageNames[$i].ToLower())"] = [scriptblock]::Create("Render-IslandView 'Panel' $i")
}
function New-TaskSample {
    # Long titles, a two-digit overdue day and a due today, so the row has to divide its width
    $isle = Get-Island
    $taskType = Get-DeskmateType 'KuliaTask'
    $listType = [System.Collections.Generic.List``1].MakeGenericType($taskType)
    $list = [Activator]::CreateInstance($listType)
    $samples = @(
        @{ Title = 'Siapkan slide rapat mingguan untuk tim produk'; Course = 'Manajemen Produk'; Due = 0.25 },
        @{ Title = 'Revisi bab 3: metodologi penelitian kualitatif dan kuantitatif'; Course = 'Metodologi Penelitian'; Due = 48 },
        @{ Title = 'Balas email dosen pembimbing tentang jadwal bimbingan'; Course = 'Skripsi'; Due = -480 },
        @{ Title = 'Kirim laporan keuangan bulan November ke bagian akuntansi'; Course = 'Kewirausahaan'; Due = $null },
        @{ Title = 'Baca jurnal pembanding tentang pembelajaran mesin'; Course = ''; Due = $null },
        @{ Title = 'Bayar listrik'; Course = 'Rumah'; Due = 20 }
    )
    $i = 0
    foreach ($s in $samples) {
        $t = [Activator]::CreateInstance($taskType)
        $t.Title = $s.Title; $t.Course = $s.Course; $t.Source = 'gtasks'
        Set-Member2 $t 'Id' ('render' + $i)
        $i++
        if ($null -eq $s.Due) { $t.NoDue = $true }
        else { $t.DeadlineUtc = [DateTime]::UtcNow.AddHours($s.Due) }
        $list.Add($t)
    }
    Set-Member2 $isle 'tasks' $list
    $kuliaType = Get-DeskmateType 'KuliaClient'
    $kc = [Activator]::CreateInstance($kuliaType, @('https://example.invalid', 'render'))
    $kc.GetType().GetField('refresh', [Reflection.BindingFlags]'NonPublic,Instance').SetValue($kc, 'render')
    Set-Member2 $isle 'kulia' $kc
}

function Render-TaskData {
    param($PanelWidth = $null, $Hover = $null)
    $isle = Get-Island
    New-TaskSample
    $priorW = Get-Member2 $isle 'panelW'
    $priorSeg = Get-Member2 $isle 'classSeg'
    if ($null -ne $PanelWidth) { Set-Member2 $isle 'panelW' $PanelWidth }
    if ($null -ne $Hover) { Set-Member2 $isle 'hoverId' $Hover }
    Set-Member2 $isle 'classSeg' 0
    try { Render-IslandView 'Panel' 3 }
    finally {
        Set-Member2 $isle 'classSeg' $priorSeg
        if ($null -ne $PanelWidth) { Set-Member2 $isle 'panelW' $priorW }
        if ($null -ne $Hover) { Set-Member2 $isle 'hoverId' $null }
    }
}

function Render-TaskDataPlain {
    # Tasks with no course or source: the row has one line of text only
    $isle = Get-Island
    $taskType = Get-DeskmateType 'KuliaTask'
    $listType = [System.Collections.Generic.List``1].MakeGenericType($taskType)
    $list = [Activator]::CreateInstance($listType)
    $plain = @(
        @{ Title = 'Bayar listrik dan air bulan ini'; Due = 0.5 },
        @{ Title = 'Belanja bahan masak untuk seminggu'; Due = -3 },
        @{ Title = 'Telepon ibu'; Due = $null },
        @{ Title = 'Perpanjang sewa kos'; Due = 30 },
        @{ Title = 'Ambil paket di pos'; Due = $null }
    )
    $i = 0
    foreach ($p in $plain) {
        $t = [Activator]::CreateInstance($taskType)
        $t.Title = $p.Title
        Set-Member2 $t 'Id' ('plain' + $i)
        $i++
        if ($null -eq $p.Due) { $t.NoDue = $true } else { $t.DeadlineUtc = [DateTime]::UtcNow.AddHours($p.Due) }
        $list.Add($t)
    }
    Set-Member2 $isle 'tasks' $list
    $kuliaType = Get-DeskmateType 'KuliaClient'
    $kc = [Activator]::CreateInstance($kuliaType, @('https://example.invalid', 'render'))
    $kc.GetType().GetField('refresh', [Reflection.BindingFlags]'NonPublic,Instance').SetValue($kc, 'render')
    Set-Member2 $isle 'kulia' $kc
    $priorSeg = Get-Member2 $isle 'classSeg'
    Set-Member2 $isle 'classSeg' 0
    try { Render-IslandView 'Panel' 3 } finally { Set-Member2 $isle 'classSeg' $priorSeg }
}

$surfaces['island-work-tasks-data'] = { Render-TaskData }
$surfaces['island-work-tasks-data-narrow'] = { Render-TaskData -PanelWidth 440 }
$surfaces['island-work-tasks-plain'] = { Render-TaskDataPlain }
$surfaces['island-work-tasks-hover'] = { Render-TaskData -Hover 'taskrender1' }

$surfaces['island-work-tasks-loading'] = {
    $isle = Get-Island
    Set-Member2 $isle 'tasks' $null
    Set-Member2 $isle 'kuliaLoading' $true
    $kuliaType = Get-DeskmateType 'KuliaClient'
    $kc = [Activator]::CreateInstance($kuliaType, @('https://example.invalid', 'render'))
    $kc.GetType().GetField('refresh', [Reflection.BindingFlags]'NonPublic,Instance').SetValue($kc, 'render')
    Set-Member2 $isle 'kulia' $kc
    $prior = Get-Member2 $isle 'classSeg'
    Set-Member2 $isle 'classSeg' 0
    try { Render-IslandView 'Panel' 3 }
    finally { Set-Member2 $isle 'classSeg' $prior }
    }

$surfaces['island-work-tasks-off'] = {
    $isle = Get-Island
    $prior = Get-Member2 $isle 'classSeg'
    Set-Member2 $isle 'classSeg' 0
    try { Render-IslandView 'Panel' 3 }
    finally { Set-Member2 $isle 'classSeg' $prior }
}
$surfaces['island-work-schedule-off'] = {
    $isle = Get-Island
    $prior = Get-Member2 $isle 'classSeg'
    Set-Member2 $isle 'classSeg' 2
    try { Render-IslandView 'Panel' 3 }
    finally { Set-Member2 $isle 'classSeg' $prior }
}
$surfaces['island-opening-music'] = { Render-IslandOpening }
$surfaces['island-opening-music-center'] = { Render-IslandOpening 0 }
$surfaces['island-opening-music-side'] = { Render-IslandOpening 3 }

if ($Only.Count) {
    $keep = [ordered]@{}
    foreach ($k in $surfaces.Keys) { foreach ($pat in $Only) { if ($k -like $pat) { $keep[$k] = $surfaces[$k]; break } } }
    $surfaces = $keep
    if (-not $surfaces.Count) { throw "No surfaces match -Only: $($Only -join ', ')" }
}

# ---------------------------------------------------------------------------
# Run
# ---------------------------------------------------------------------------
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
# Stale images from an earlier run would hide a surface that now fails
if (-not $Only.Count) { Get-ChildItem -LiteralPath $OutDir -Filter '*.png' | Remove-Item -Force }
else {
    foreach ($theme in 'dark', 'light') {
        foreach ($name in @('contact') + @($surfaces.Keys)) {
            Remove-Item -LiteralPath (Join-Path $OutDir "$name-$theme.png") -Force -ErrorAction SilentlyContinue
        }
    }
}
$report = New-Object Collections.Generic.List[string]
$sw = [Diagnostics.Stopwatch]::StartNew()
# The Island constructor runs Ink.Init, which re-reads the real Windows text size: build it
# before the loop, or the first surface would overwrite -TextScale and render at the real size
[void](Get-Island)
foreach ($theme in 'dark', 'light') {
    $rendered = New-Object Collections.Generic.List[object]
    foreach ($name in $surfaces.Keys) {
        Reset-DeskmateTheme -Light ($theme -eq 'light')
        Invoke-DeskmateStaticMethod 'Ink' 'SetStyle' @($VisualStyle)
        Set-DeskmateStaticField 'Ink' 'TextScale' ([single]($TextScale / 100.0))
        # Theme pickers read the saved mode: keep it in step with what is being rendered
        (Get-Member2 (Get-Island) 'settings').Set('theme', $(if ($theme -eq 'light') { 'terang' } else { 'gelap' }))
        if ($env:DESKMATE_SURFACES_DEBUG) { Add-Content -LiteralPath (Join-Path $OutDir 'debug.log') -Value "BEGIN $name $theme" }
        $t0 = $sw.ElapsedMilliseconds
        try {
            Apply-Accent
            $bmp = & $surfaces[$name]
            if ($bmp -is [array]) { $bmp = $bmp | Where-Object { $_ -is [Drawing.Bitmap] } | Select-Object -Last 1 }
            if (-not ($bmp -is [Drawing.Bitmap])) { throw 'renderer returned no bitmap' }
            $file = Join-Path $OutDir "$name-$theme.png"
            $bmp.Save($file, [Drawing.Imaging.ImageFormat]::Png)
            $rendered.Add(@($name, $bmp))
            $line = "OK    {0,-34} {1,-5} {2}x{3}  {4} ms" -f $name, $theme, $bmp.Width, $bmp.Height, ($sw.ElapsedMilliseconds - $t0)
        }
        catch {
            $e = $_.Exception
            while ($e.InnerException) { $e = $e.InnerException }
            $line = "FAIL  {0,-34} {1,-5} {2}: {3}" -f $name, $theme, $e.GetType().Name, ($e.Message -replace '\s+', ' ')
            if ($env:DESKMATE_SURFACES_DEBUG) { Write-Host $_.ScriptStackTrace; Write-Host $e.StackTrace }
        }
        Write-Host $line
        $report.Add($line)
    }

    # Contact sheet: fixed 3-column grid, each cell scaled to fit 480x360, labelled
    $cols = 3; $cellW = 480; $cellH = 360; $label = 22; $gap = 12
    if ($rendered.Count) {
        $rows = [Math]::Ceiling($rendered.Count / $cols)
        $sheet = New-Object Drawing.Bitmap(($cols * ($cellW + $gap) + $gap), ($rows * ($cellH + $label + $gap) + $gap))
        $g = [Drawing.Graphics]::FromImage($sheet)
        $g.InterpolationMode = 'HighQualityBicubic'
        $g.Clear($(if ($theme -eq 'light') { [Drawing.Color]::FromArgb(255, 210, 210, 210) } else { [Drawing.Color]::FromArgb(255, 18, 18, 18) }))
        $font = New-Object Drawing.Font('Segoe UI', 10, [Drawing.FontStyle]::Bold, [Drawing.GraphicsUnit]::Pixel)
        $ink = $(if ($theme -eq 'light') { [Drawing.Brushes]::Black } else { [Drawing.Brushes]::White })
        for ($i = 0; $i -lt $rendered.Count; $i++) {
            $n = $rendered[$i][0]; $b = $rendered[$i][1]
            $x = $gap + ($i % $cols) * ($cellW + $gap)
            $y = $gap + [Math]::Floor($i / $cols) * ($cellH + $label + $gap)
            $g.DrawString("$n  ($($b.Width)x$($b.Height))", $font, $ink, $x, $y + 4)
            $k = [Math]::Min(1.0, [Math]::Min($cellW / $b.Width, $cellH / $b.Height))
            $g.DrawImage($b, [single]$x, [single]($y + $label), [single]($b.Width * $k), [single]($b.Height * $k))
            $b.Dispose()
        }
        $font.Dispose(); $g.Dispose()
        $sheet.Save((Join-Path $OutDir "contact-$theme.png"), [Drawing.Imaging.ImageFormat]::Png)
        $sheet.Dispose()
    }
}
if ($script:isle) { $script:isle.Dispose() }
$ok = ($report | Where-Object { $_ -like 'OK*' }).Count
$fail = ($report | Where-Object { $_ -like 'FAIL*' }).Count
$report.Add("TOTAL ok=$ok fail=$fail elapsed=$([Math]::Round($sw.Elapsed.TotalSeconds, 1))s")
$report | Set-Content -LiteralPath (Join-Path $OutDir 'report.txt') -Encoding UTF8
Write-Host "TOTAL ok=$ok fail=$fail"
exit ([int]($fail -gt 0))
