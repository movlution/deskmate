# test_s06_tasks_notes.ps1
# Tier 4 scenario S06: task/note lifecycle, semantic status ink, and empty state.

$commonDir = Join-Path (Split-Path -Parent $PSScriptRoot) "common"
. (Join-Path $commonDir "TestHarness.ps1")
. (Join-Path $commonDir "DeskmateLoader.ps1")
if (-not $env:DESKMATE_DIR -or -not $env:DESKMATE_DIR.StartsWith(
    (Join-Path ([IO.Path]::GetTempPath()) "Deskmate\tests\"), [StringComparison]::OrdinalIgnoreCase)) {
    throw "Run this suite via tests/run_e2e.ps1 so task files are isolated."
}
Add-Type -AssemblyName WindowsBase, PresentationCore, PresentationFramework, WindowsFormsIntegration

Describe "Tier 4 Scenario: S06 Task And Note Lifecycle" {
    $flags = [System.Reflection.BindingFlags]'Public,NonPublic,Instance,Static'

    function Invoke-Declared($target, $name, [object[]]$arguments) {
        $method = $target.GetType().GetMethod($name, [System.Reflection.BindingFlags]'Public,NonPublic,Instance')
        if (-not $method) { throw "Method $name not found on $($target.GetType().Name)" }
        return $method.Invoke($target, $arguments)
    }

    function Read-DeclaredField($target, $name) {
        return $target.GetType().GetField($name, [System.Reflection.BindingFlags]'Public,NonPublic,Instance').GetValue($target)
    }

    function New-EmptyList($itemType) {
        $listType = [System.Collections.Generic.List``1].MakeGenericType($itemType)
        return ,([Activator]::CreateInstance($listType))
    }

    function New-TestPngBytes {
        $bmp = New-Object System.Drawing.Bitmap 6, 6
        try {
            $g = [System.Drawing.Graphics]::FromImage($bmp)
            try { $g.Clear([System.Drawing.Color]::FromArgb(255, 36, 118, 220)) }
            finally { $g.Dispose() }
            $stream = New-Object System.IO.MemoryStream
            try {
                $bmp.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
                return $stream.ToArray()
            }
            finally { $stream.Dispose() }
        }
        finally { $bmp.Dispose() }
    }

    BeforeEach {
        Reset-DeskmateTheme -Light $false
        $langType = Get-DeskmateType "Lang"
        if ($langType) { $langType.GetField("English", $flags).SetValue($null, $false) }
    }

    It "validates a task draft, marks overdue status in Negative ink, and renders a unified empty state" {
        $todoType = Get-DeskmateType "TodoItem"
        $editorType = Get-DeskmateType "TaskEditor"
        foreach ($light in @($false, $true)) {
            Reset-DeskmateTheme -Light $light
            $negative = (Get-DeskmateStaticField "Ink" "Base").Negative
            $window = Get-DeskmateStaticProperty "KitInk" "Window"

            $emptyItem = [Activator]::CreateInstance($todoType, $true)
            $editor = [Activator]::CreateInstance($editorType, $flags, $null, @($emptyItem), $null)
            try {
                [void](Invoke-Declared $editor "SaveDraft" @())
                $warning = Read-DeclaredField $editor "warning"
                Assert-Equal "Judul wajib diisi" $warning.Text "Empty save must show the title warning"
                Assert-Equal $negative.ToArgb() $warning.ForeColor.ToArgb() "Title warning must use Ink.Base.Negative"
                Assert-True ((Get-DeskmateContrast $warning.ForeColor $window) -ge 4.5) "Title warning contrast must be >= 4.5:1"
                (Read-DeclaredField $editor "title").Text = "Tugas baru"
                Assert-Equal "" $warning.Text "A valid title must clear the warning"
            }
            finally { $editor.Dispose() }

            $lateItem = [Activator]::CreateInstance($todoType, $true)
            $lateItem.Title = "Tugas terlambat"
            $lateItem.Due = [DateTime]::Now.AddDays(-2)
            $lateEditor = [Activator]::CreateInstance($editorType, $flags, $null, @($lateItem), $null)
            try {
                $lateWarning = Read-DeclaredField $lateEditor "warning"
                Assert-True ($lateWarning.Text.Length -gt 0) "Overdue task must show a due warning"
                Assert-Equal $negative.ToArgb() $lateWarning.ForeColor.ToArgb() "Overdue warning must use Ink.Base.Negative"
                Assert-True ((Get-DeskmateContrast $lateWarning.ForeColor $window) -ge 4.5) "Overdue warning contrast must be >= 4.5:1"
            }
            finally { $lateEditor.Dispose() }

            $view = New-DeskmateControl "TaskView"
            try {
                $open = New-EmptyList (Get-DeskmateType "TaskRow")
                $done = New-EmptyList $todoType
                $view.SetData($open, $done, $false, $true, "Belum ada tugas", "Tambahkan tugas baru")
                Assert-Equal 0 $view.RowCount "Empty task list must use the dedicated empty state, not a fake row"
                $bmp = Render-DeskmateControlToBitmap -Control $view -Width 380 -Height 220
                try {
                    $nonEmpty = 0
                    for ($y = 0; $y -lt $bmp.Height; $y += 3) {
                        for ($x = 0; $x -lt $bmp.Width; $x += 3) {
                            $c = $bmp.GetPixel($x, $y)
                            if ($c.R -ne $c.G -or $c.G -ne $c.B -or $c.R -gt 20) { $nonEmpty++ }
                        }
                    }
                    Assert-True ($nonEmpty -gt 20) "Empty task state must render its icon and typography (light=$light)"
                }
                finally { $bmp.Dispose() }
            }
            finally { $view.Dispose() }
        }
    }

    It "offers local tasks before optional integrations while leaving Schedule's integration action in place" {
        $isle = [Activator]::CreateInstance((Get-DeskmateType "Island"), $true)
        $work = $null
        $bmp = New-Object Drawing.Bitmap 560, 320
        $g = [Drawing.Graphics]::FromImage($bmp)
        try {
            $t = $isle.GetType()
            $painter = Read-DeclaredField $isle "p"
            $painter.G = $g
            $t.GetField("hitsOn", $flags).SetValue($isle, $true)
            $t.GetField("page", $flags).SetValue($isle, $t.GetField("PageClass", $flags).GetValue($null))
            $hitList = $t.GetField("hits", $flags).GetValue($isle)
            [void](Invoke-Declared $isle "DrawTasksPage" @([single]560, [single]252, [DateTime]::Now))
            Assert-Equal (($hitList | ForEach-Object { $_.Id }) -join "|") "openLocalTasks|linkTasks" "Off-state Tasks renders local then external actions in keyboard order"
            $local = $hitList[0]
            $label = $t.GetMethod("Label", $flags, $null, [type[]]@([string]), $null)
            Assert-Equal ($label.Invoke($isle, @($local.Id))) "Buka tugas lokal" "The first hit has a localized accessible name"
            Assert-Equal ($label.Invoke($isle, @($hitList[1].Id))) "Buka integrasi" "The secondary hit is named for integrations"
            Assert-True ($local.Rect.Right -lt $hitList[1].Rect.Left) "Both actions have separate hit regions"

            $hitList.Clear()
            $t.GetField("classSeg", $flags).SetValue($isle, 2)
            [void](Invoke-Declared $isle "DrawSchedulePage" @([single]560, [single]252, [DateTime]::Now))
            Assert-Equal (($hitList | ForEach-Object { $_.Id }) -join "|") "linkSchedule" "Off-state Schedule still offers only integrations"

            [void](Invoke-Declared $isle "EnsureWorkData" @())
            $work = [Activator]::CreateInstance((Get-DeskmateType "WorkWindow"), $flags, $null, @($isle), $null)
            $work.StartPosition = "Manual"
            $work.Location = New-Object Drawing.Point(-32000, -32000)
            $work.ShowInTaskbar = $false
            $t.GetField("workWin", $flags).SetValue($isle, $work)
            $work.Show()
            $work.SelectTab(1)
            $local.Act.Invoke()
            Assert-Equal ($t.GetField("workWin", $flags).GetValue($isle)) $work "The CTA reuses the existing local Work window"
            Assert-Equal ($work.GetType().GetProperty("CurrentTab", $flags).GetValue($work, $null)) 0 "The CTA brings up Tasks instead of the last-used Notes tab"
        }
        finally {
            if ($work) { $work.Dispose() }
            if ($painter) { $painter.G = $null }
            $isle.Dispose()
            $g.Dispose()
            $bmp.Dispose()
        }
    }

    It "keeps a quick note until its destination confirms a successful save" {
        $noteType = Get-DeskmateType "NoteBox"
        $targets = New-EmptyList ([string])
        $targets.Add("rak")
        $targets.Add("todoist")
        $draft = "  Keep this draft exactly  "
        $attempts = New-Object 'System.Collections.Generic.List[object]'
        $handler = {
            param($text, $target, $complete)
            $attempts.Add(@{ Text = $text; Target = $target; Complete = $complete })
        }.GetNewClosure()
        $submit = [System.Management.Automation.LanguagePrimitives]::ConvertTo(
            $handler, [Action[string,string,Action[bool]]])
        $note = [Activator]::CreateInstance($noteType, $flags, $null, @($targets, "todoist", $submit, $draft), $null)
        try {
            $null = $note.Handle
            [void](Invoke-Declared $note "Commit" @())
            Assert-Equal $attempts.Count 1 "The first submit starts one save"
            Assert-Equal $attempts[0].Target "todoist"
            Assert-True ([string]::Equals($attempts[0].Text, $draft, [StringComparison]::Ordinal)) "The pending save receives the exact draft"
            Assert-False $note.IsDisposed "Enqueueing must not close the note"
            Assert-True ([string]::Equals($note.Draft, $draft, [StringComparison]::Ordinal)) "The draft survives while pending"

            [void](Invoke-Declared $note "Commit" @())
            Assert-Equal $attempts.Count 1 "A second submit cannot enqueue another save while pending"
            $attempts[0].Complete.Invoke($false)
            Assert-False $note.IsDisposed "Failure must not close the note"
            Assert-True ([string]::Equals($note.Draft, $draft, [StringComparison]::Ordinal)) "Failure keeps the exact text"

            [void](Invoke-Declared $note "Commit" @())
            Assert-Equal $attempts.Count 2 "Failure allows an explicit retry"
            Assert-True ([string]::Equals($attempts[1].Text, $draft, [StringComparison]::Ordinal)) "Retry receives the same draft"
            $attempts[1].Complete.Invoke($true)
            Assert-Equal $note.Draft "" "Only success clears the draft"
            Assert-True $note.IsDisposed "Success closes the note"
        }
        finally { $note.Dispose() }
    }

    It "keeps an imported note image addressable and replaces a deleted cache file with the offline placeholder" {
        $imagesType = Get-DeskmateType "TaskNoteImages"
        $bytes = New-TestPngBytes
        $cache = $null
        try {
            $source = $imagesType.GetMethod("Decode", $flags).Invoke($null, @(,[byte[]]$bytes))
            $token = [string]$imagesType.GetMethod("Import", $flags).Invoke($null, @($source))
            $hash = [regex]::Match($token, 'deskmate-image:([a-f0-9]{64})').Groups[1].Value
            Assert-True ($hash.Length -eq 64) "Imported image must keep its content-addressed hash"
            $cache = Join-Path (Join-Path $env:DESKMATE_DIR "task-images") ($hash + ".png")
            Assert-True (Test-Path -LiteralPath $cache) "Imported image must be cached locally"

            Remove-Item -LiteralPath $cache -Force
            $container = $imagesType.GetMethod("Inline", $flags).Invoke($null, @([string]$token, $null))
            Assert-NotNull $container "Deleting the cache must still leave a rendered placeholder"
            Assert-Equal $token $container.Tag "The placeholder must retain the deleted image token"
            $child = $container.Child
            Assert-Equal "TextBlock" $child.GetType().Name "A missing cache file must render a text placeholder"
            Assert-True ($child.Text.Contains("Gambar belum tersedia")) "The placeholder must explain that the image is unavailable"
        }
        finally {
            if ($cache) { Remove-Item -LiteralPath $cache -Force -ErrorAction SilentlyContinue }
        }
    }
}
