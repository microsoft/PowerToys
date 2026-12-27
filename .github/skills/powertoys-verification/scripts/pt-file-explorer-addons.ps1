# File Explorer Add-ons (Preview Pane & Thumbnail Provider) helpers.
# Observations and state restoration only; no verdicts, no unowned Explorer/process termination.

$script:PtFeaPreviewHandlerGuid = '{8895b1c6-b41f-4c1c-a562-0d564250836f}'
$script:PtFeaThumbnailProviderGuid = '{e357fccd-a995-4576-b01f-234630154e96}'

$script:PtFeaCatalog = @{
    Preview = @{
        '.md'     = @{ Clsid = '{60789D87-9C3C-44AF-B18C-3DE2C2820ED3}'; Exe = 'PowerToys.MarkdownPreviewHandler.exe'; LogDir = 'MDPrevHandler'; Setting = 'md-previewer-toggle-setting'; ParentAid = 'FileExplorerPreviewToggleSwitchPreviewMD'; GroupIndex = 0; ToggleName = 'Markdown' }
        '.svg'    = @{ Clsid = '{FCDD4EED-41AA-492F-8A84-31A1546226E0}'; Exe = 'PowerToys.SvgPreviewHandler.exe';      LogDir = 'SvgPrevHandler'; Setting = 'svg-previewer-toggle-setting'; ParentAid = 'FileExplorerPreviewToggleSwitchPreviewSVG'; GroupIndex = 0; ToggleName = 'Scalable Vector Graphics' }
        '.pdf'    = @{ Clsid = '{A5A41CC7-02CB-41D4-8C9B-9087040D6098}'; Exe = 'PowerToys.PdfPreviewHandler.exe';      LogDir = 'PdfPrevHandler'; Setting = 'pdf-previewer-toggle-setting'; ParentAid = 'FileExplorerPreviewToggleSwitchPreviewPDF'; GroupIndex = 0; ToggleName = 'Portable Document Format' }
        '.gcode'  = @{ Clsid = '{A0257634-8812-4CE8-AF11-FA69ACAEAFAE}'; Exe = 'PowerToys.GcodePreviewHandler.exe';    LogDir = 'GcodePreviewHandler'; Setting = 'gcode-previewer-toggle-setting'; ParentAid = 'FileExplorerPreviewToggleSwitchPreviewGCODE'; GroupIndex = 0; ToggleName = 'Geometric Code' }
        '.cpp'    = @{ Clsid = '{D8034CFA-F34B-41FE-AD45-62FCBB52A6DA}'; Exe = 'PowerToys.MonacoPreviewHandler.exe';   LogDir = 'MonacoPrevHandler'; Setting = 'monaco-previewer-toggle-setting'; ParentAid = 'FileExplorerPreviewToggleSwitchPreviewMonaco'; GroupIndex = 0; ToggleName = 'Source code files (Monaco)' }
        '.bgcode' = @{ Clsid = '{0e6d5bdd-d5f8-4692-a089-8bb88cdd37f4}'; Exe = 'PowerToys.BgcodePreviewHandler.exe';   LogDir = 'BgcodePreviewHandler'; Setting = 'bgcode-previewer-toggle-setting'; ParentAid = $null; GroupIndex = 0; ToggleName = 'Binary Geometric Code' }
        '.qoi'    = @{ Clsid = '{729B72CD-B72E-4FE9-BCBF-E954B33FE699}'; Exe = 'PowerToys.QoiPreviewHandler.exe';      LogDir = 'QoiPreviewHandler'; Setting = 'qoi-previewer-toggle-setting'; ParentAid = $null; GroupIndex = 0; ToggleName = 'Quite Ok Image' }
    }
    Thumbnail = @{
        '.svg'    = @{ Clsid = '{10144713-1526-46C9-88DA-1FB52807A9FF}'; Exe = 'PowerToys.SvgThumbnailProvider.exe';    LogDir = 'SvgThumbnailProvider';    Setting = 'svg-thumbnail-toggle-setting'; ParentAid = 'FileExplorerPreviewToggleSwitchThumbnailSVG'; GroupIndex = 1; ToggleName = 'Scalable Vector Graphics' }
        '.pdf'    = @{ Clsid = '{D8BB9942-93BD-412D-87E4-33FAB214DC1A}'; Exe = 'PowerToys.PdfThumbnailProvider.exe';    LogDir = 'PdfThumbnailProvider';    Setting = 'pdf-thumbnail-toggle-setting'; ParentAid = 'FileExplorerPreviewToggleSwitchThumbnailPDF'; GroupIndex = 1; ToggleName = 'Portable Document Format' }
        '.gcode'  = @{ Clsid = '{F2847CBE-CD03-4C83-A359-1A8052C1B9D5}'; Exe = 'PowerToys.GcodeThumbnailProvider.exe';  LogDir = 'GcodeThumbnailProvider';  Setting = 'gcode-thumbnail-toggle-setting'; ParentAid = 'FileExplorerPreviewToggleSwitchThumbnailGCODE'; GroupIndex = 1; ToggleName = 'Geometric Code' }
        '.bgcode' = @{ Clsid = '{5c93a1e4-99d0-4fb3-991c-6c296a27be21}'; Exe = 'PowerToys.BgcodeThumbnailProvider.exe'; LogDir = 'BgcodeThumbnailProvider'; Setting = 'bgcode-thumbnail-toggle-setting'; ParentAid = $null; GroupIndex = 1; ToggleName = 'Binary Geometric Code' }
        '.qoi'    = @{ Clsid = '{AD856B15-D25E-4008-AFB7-AFAA55586188}'; Exe = 'PowerToys.QoiThumbnailProvider.exe';    LogDir = 'QoiThumbnailProvider';    Setting = 'qoi-thumbnail-toggle-setting'; ParentAid = $null; GroupIndex = 1; ToggleName = 'Quite OK Image' }
        '.stl'    = @{ Clsid = '{77257004-6F25-4521-B602-50ECC6EC62A6}'; Exe = 'PowerToys.StlThumbnailProvider.exe';    LogDir = 'StlThumbnailProvider';    Setting = 'stl-thumbnail-toggle-setting'; ParentAid = 'FileExplorerPreviewToggleSwitchThumbnailSTL'; GroupIndex = 1; ToggleName = 'Stereolithography' }
    }
}

function Initialize-PtFileExplorerAddonsNative {
    if ([System.Management.Automation.PSTypeName]'PtFeaNative'.Type) { return }
    Add-Type -AssemblyName System.Drawing
    $null = [System.Drawing.Bitmap]; $null = [System.Drawing.Graphics]; $null = [System.Drawing.Size]
    $refs = @([AppDomain]::CurrentDomain.GetAssemblies() |
        Where-Object { $_.GetName().Name -match '^System\.(Drawing|Private\.Windows)' -and $_.Location } |
        ForEach-Object Location | Select-Object -Unique)
    Add-Type -ReferencedAssemblies $refs -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class PtFeaNative {
    [DllImport("shell32.dll")]
    public static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    public static extern IntPtr WindowFromPoint(POINT pt);

    [DllImport("user32.dll")]
    public static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("user32.dll")]
    public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    public static void NotifyAssocChanged() {
        SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
    }

    public static void RaiseWindowTop(IntPtr hwnd) {
        // Momentary HWND_TOPMOST -> HWND_NOTOPMOST brings the window above sibling normal windows
        // even when Windows ForegroundLockTimeout blocks SetForegroundWindow.
        const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001, SWP_SHOWWINDOW = 0x0040;
        SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
        SetWindowPos(hwnd, new IntPtr(-2), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
        SetForegroundWindow(hwnd);
    }

    public static bool IsPointOwnedByWindow(IntPtr expectedRootHwnd, int x, int y) {
        var prev = SetThreadDpiAwarenessContext((IntPtr)(-4));
        try {
            var hit = WindowFromPoint(new POINT { X = x, Y = y });
            if (hit == IntPtr.Zero) return false;
            var root = GetAncestor(hit, 2); // GA_ROOT
            return root == expectedRootHwnd || hit == expectedRootHwnd;
        } finally {
            if (prev != IntPtr.Zero) SetThreadDpiAwarenessContext(prev);
        }
    }

    public static RECT GetPhysicalWindowRect(IntPtr hwnd) {
        var prev = SetThreadDpiAwarenessContext((IntPtr)(-4));
        try {
            RECT r;
            GetWindowRect(hwnd, out r);
            return r;
        } finally {
            if (prev != IntPtr.Zero) SetThreadDpiAwarenessContext(prev);
        }
    }

    public static void MoveWindowPhysical(IntPtr hwnd, int x, int y, int w, int h) {
        var prev = SetThreadDpiAwarenessContext((IntPtr)(-4));
        try {
            MoveWindow(hwnd, x, y, w, h, true);
        } finally {
            if (prev != IntPtr.Zero) SetThreadDpiAwarenessContext(prev);
        }
    }

    public static void CaptureRectPng(int x, int y, int w, int h, string path) {
        var prev = SetThreadDpiAwarenessContext((IntPtr)(-4));
        try {
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb)) {
                using (var g = Graphics.FromImage(bmp)) {
                    g.CopyFromScreen(x, y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                }
                bmp.Save(path, ImageFormat.Png);
            }
        } finally {
            if (prev != IntPtr.Zero) SetThreadDpiAwarenessContext(prev);
        }
    }

    public static double CalcDiffPercent(string pathA, string pathB, int startXPercent, int startYPercent) {
        using (var a = new Bitmap(pathA))
        using (var b = new Bitmap(pathB)) {
            if (a.Width != b.Width || a.Height != b.Height) return 100.0;
            int sx = a.Width * startXPercent / 100;
            int sy = a.Height * startYPercent / 100;
            int changed = 0, total = 0;
            for (int y = sy; y < a.Height; y += 3) {
                for (int x = sx; x < a.Width; x += 3) {
                    var ca = a.GetPixel(x, y);
                    var cb = b.GetPixel(x, y);
                    int d = Math.Abs(ca.R - cb.R) + Math.Abs(ca.G - cb.G) + Math.Abs(ca.B - cb.B);
                    if (d >= 45) changed++;
                    total++;
                }
            }
            return total == 0 ? 0.0 : (changed * 100.0 / total);
        }
    }

    public static int CountColorBuckets(string path) {
        using (var bmp = new Bitmap(path)) {
            var seen = new bool[512];
            int count = 0;
            for (int y = 0; y < bmp.Height; y += 2) {
                for (int x = 0; x < bmp.Width; x += 2) {
                    var c = bmp.GetPixel(x, y);
                    int idx = ((c.R >> 5) << 6) | ((c.G >> 5) << 3) | (c.B >> 5);
                    if (!seen[idx]) { seen[idx] = true; count++; }
                }
            }
            return count;
        }
    }

    public static int[] SampleRgb(string path, int x, int y) {
        using (var bmp = new Bitmap(path)) {
            int cx = Math.Min(Math.Max(0, x), bmp.Width - 1);
            int cy = Math.Min(Math.Max(0, y), bmp.Height - 1);
            var c = bmp.GetPixel(cx, cy);
            return new[] { (int)c.R, (int)c.G, (int)c.B };
        }
    }

    public static double[] SampleMeanRgb(string path, int startXPercent, int endXPercent, int startYPercent, int endYPercent) {
        using (var bmp = new Bitmap(path)) {
            int x0 = bmp.Width * startXPercent / 100;
            int x1 = Math.Max(x0 + 1, bmp.Width * endXPercent / 100);
            int y0 = bmp.Height * startYPercent / 100;
            int y1 = Math.Max(y0 + 1, bmp.Height * endYPercent / 100);
            long sr = 0, sg = 0, sb = 0, n = 0;
            for (int y = y0; y < y1; y += 2) {
                for (int x = x0; x < x1; x += 2) {
                    var c = bmp.GetPixel(x, y);
                    sr += c.R; sg += c.G; sb += c.B; n++;
                }
            }
            if (n == 0) return new[] { 0.0, 0.0, 0.0 };
            return new[] { (double)sr / n, (double)sg / n, (double)sb / n };
        }
    }
}
'@
}

function Get-PtFileExplorerHandlerCatalog {
    $script:PtFeaCatalog
}

function Get-PtFileExplorerShellexClsid {
    <# .SYNOPSIS
    Read the effective HKCR or per-user HKCU shellex CLSID for a file extension and handler kind.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Extension,
        [Parameter(Mandatory)][ValidateSet('Preview','Thumbnail')][string]$Kind,
        [ValidateSet('HKCR','HKCU')][string]$Hive = 'HKCR'
    )
    $guid = if ($Kind -eq 'Preview') { $script:PtFeaPreviewHandlerGuid } else { $script:PtFeaThumbnailProviderGuid }
    $path = if ($Hive -eq 'HKCR') {
        "Registry::HKEY_CLASSES_ROOT\$Extension\shellex\$guid"
    } else {
        "HKCU:\Software\Classes\$Extension\shellex\$guid"
    }
    $item = Get-ItemProperty -LiteralPath $path -ErrorAction SilentlyContinue
    if ($null -eq $item) { return $null }
    $item.'(default)'
}

function Get-PtFileExplorerShellexSnapshot {
    <# .SYNOPSIS
    Capture exact pre-run existence and default values for per-user HKCU shellex entries across extensions.
    #>
    [CmdletBinding()]
    param(
        [string[]]$Extensions = @('.md', '.svg', '.pdf', '.gcode', '.bgcode', '.qoi', '.stl', '.cpp')
    )
    $rows = @()
    foreach ($ext in $Extensions) {
        foreach ($guid in @($script:PtFeaPreviewHandlerGuid, $script:PtFeaThumbnailProviderGuid)) {
            $path = "HKCU:\Software\Classes\$ext\shellex\$guid"
            $exists = Test-Path -LiteralPath $path
            $val = if ($exists) { (Get-ItemProperty -LiteralPath $path -ErrorAction SilentlyContinue).'(default)' } else { $null }
            $rows += [pscustomobject]@{ Extension = $ext; Guid = $guid; Path = $path; Exists = $exists; Value = $val }
        }
    }
    $rows
}

function Restore-PtFileExplorerShellexSnapshot {
    <# .SYNOPSIS
    Restore exact per-user HKCU shellex entries captured before mutation and notify Shell on change.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object[]]$Snapshot)
    Initialize-PtFileExplorerAddonsNative
    $changed = $false
    foreach ($entry in $Snapshot) {
        $curExists = Test-Path -LiteralPath $entry.Path
        $curVal = if ($curExists) { (Get-ItemProperty -LiteralPath $entry.Path -ErrorAction SilentlyContinue).'(default)' } else { $null }
        if ($entry.Exists) {
            if (-not $curExists -or $curVal -cne $entry.Value) {
                New-Item -Path $entry.Path -Force | Out-Null
                if ($null -ne $entry.Value) {
                    Set-ItemProperty -LiteralPath $entry.Path -Name '(default)' -Value $entry.Value
                }
                $changed = $true
            }
        } else {
            if ($curExists) {
                Remove-Item -LiteralPath $entry.Path -Recurse -Force -ErrorAction SilentlyContinue
                $changed = $true
            }
        }
    }
    if ($changed) { [PtFeaNative]::NotifyAssocChanged() }
    $changed
}

function Test-PtFileExplorerShellexEqual {
    <# .SYNOPSIS
    Compare current HKCU shellex entries against a captured baseline snapshot; returns any mismatches.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object[]]$Snapshot)
    $mismatches = @()
    foreach ($entry in $Snapshot) {
        $curExists = Test-Path -LiteralPath $entry.Path
        $curVal = if ($curExists) { (Get-ItemProperty -LiteralPath $entry.Path -ErrorAction SilentlyContinue).'(default)' } else { $null }
        if ($curExists -ne $entry.Exists -or $curVal -cne $entry.Value) {
            $mismatches += "$($entry.Extension) $($entry.Guid): expected Exists=$($entry.Exists) Value='$($entry.Value)', actual Exists=$curExists Value='$curVal'"
        }
    }
    $mismatches
}

function New-PtFileExplorerLogCursor {
    <# .SYNOPSIS
    Snapshot current byte offsets of LocalLow File Explorer handler logs before triggering an action.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$HandlerLogFolder)
    $dir = Join-Path $env:USERPROFILE "AppData\LocalLow\Microsoft\PowerToys\logs\FileExplorer_localLow\$HandlerLogFolder"
    $offsets = @{}
    if (Test-Path -LiteralPath $dir) {
        Get-ChildItem -LiteralPath $dir -Filter '*.log' -File | ForEach-Object { $offsets[$_.FullName] = $_.Length }
    }
    [pscustomobject]@{ Directory = $dir; Offsets = $offsets }
}

function Read-PtFileExplorerLogDelta {
    <# .SYNOPSIS
    Read only newly appended log bytes since cursor creation (safe while COM hosts hold log handles open).
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Cursor)
    if (-not (Test-Path -LiteralPath $Cursor.Directory)) { return '' }
    $parts = @()
    foreach ($file in (Get-ChildItem -LiteralPath $Cursor.Directory -Filter '*.log' -File)) {
        $start = if ($Cursor.Offsets.ContainsKey($file.FullName)) { [long]$Cursor.Offsets[$file.FullName] } else { 0L }
        for ($try = 0; $try -lt 10; $try++) {
            try {
                $fs = [IO.FileStream]::new($file.FullName, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
                try {
                    if ($start -le $fs.Length) { $fs.Position = $start }
                    $sr = [IO.StreamReader]::new($fs)
                    $txt = $sr.ReadToEnd()
                    if ($txt.Length -gt 0) { $parts += $txt }
                } finally { $fs.Dispose() }
                break
            } catch [IO.IOException] {
                Start-Sleep -Milliseconds 50
            }
        }
    }
    ($parts -join "`n")
}

function Wait-PtFileExplorerLogMatch {
    <# .SYNOPSIS
    Poll a LocalLow provider log cursor until Needle appears or TimeoutSeconds expires.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Cursor,
        [Parameter(Mandatory)][string]$Needle,
        [ValidateRange(1,120)][int]$TimeoutSeconds = 20
    )
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        $txt = Read-PtFileExplorerLogDelta -Cursor $Cursor
        if ($txt.IndexOf($Needle, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $txt }
        Start-Sleep -Milliseconds 200
    }
    $null
}

function Test-PtThumbnailProviderLogFailure {
    <# .SYNOPSIS
    Check newly read thumbnail provider log text for shim generation/exit failure lines.
    #>
    [CmdletBinding()]
    param(
        [string]$LogText = '',
        [Parameter(Mandatory)][string]$ProviderName
    )
    if ([string]::IsNullOrEmpty($LogText)) { return $false }
    $prefix = "Thumbnail provider PowerToys.$ProviderName.exe"
    ($LogText.IndexOf('Failed to copy thumbnail input.', [StringComparison]::OrdinalIgnoreCase) -ge 0) -or
    ($LogText.IndexOf("$prefix did not complete.", [StringComparison]::OrdinalIgnoreCase) -ge 0) -or
    ($LogText.IndexOf("$prefix exited with code ", [StringComparison]::OrdinalIgnoreCase) -ge 0) -or
    ($LogText.IndexOf('Thumbnail bitmap was not generated or could not be loaded.', [StringComparison]::OrdinalIgnoreCase) -ge 0) -or
    ($LogText.IndexOf("$prefix failed.", [StringComparison]::OrdinalIgnoreCase) -ge 0)
}

function Set-PtExplorerWindowPhysicalBounds {
    <# .SYNOPSIS
    Position and resize an owned Explorer window in physical pixels so Preview Pane and XL thumbnails are unclipped.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [int]$X = 80,
        [int]$Y = 60,
        [int]$Width = 1600,
        [int]$Height = 950
    )
    Initialize-PtFileExplorerAddonsNative
    [PtFeaNative]::MoveWindowPhysical([IntPtr]$Hwnd, $X, $Y, $Width, $Height)
    Start-Sleep -Milliseconds 350
    [PtFeaNative]::GetPhysicalWindowRect([IntPtr]$Hwnd)
}

function Get-PtExplorerPreviewPaneState {
    <# .SYNOPSIS
    Inspect locale-independent Preview Pane UIA landmarks (PreviewThumbnailInner, RPaneCoverSheet_NoSel, PreviewPaneToggleButton).
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][long]$Hwnd)
    Initialize-PtUiAutomation
    $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$Hwnd)
    $all = $root.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)
    $region = $null
    $noSel = $null
    $toggleBtn = $null
    foreach ($el in $all) {
        try {
            $aid = $el.Current.AutomationId
            $cls = $el.Current.ClassName
            $r = $el.Current.BoundingRectangle
            if ($aid -eq 'PreviewThumbnailInner' -or $cls -eq 'PreviewThumbnailInner') {
                if ($r.Width -gt 80 -and $r.Height -gt 80) {
                    $region = [pscustomobject]@{ X = [int]$r.X; Y = [int]$r.Y; Width = [int]$r.Width; Height = [int]$r.Height }
                }
            } elseif ($aid -eq 'RPaneCoverSheet_NoSel') {
                if ($r.Width -gt 20 -and $r.Height -gt 10) {
                    $noSel = [pscustomobject]@{ Name = $el.Current.Name; X = [int]$r.X; Y = [int]$r.Y; Width = [int]$r.Width; Height = [int]$r.Height }
                }
            } elseif ($aid -eq 'PreviewPaneToggleButton') {
                $toggleBtn = $el
            }
        } catch { }
    }
    [pscustomobject]@{
        IsOpen = ($null -ne $region) -or ($null -ne $noSel)
        PreviewRegion = $region
        NoSelectionBanner = $noSel
        HasToggleButton = ($null -ne $toggleBtn)
    }
}

function Set-PtExplorerPreviewPaneOpen {
    <# .SYNOPSIS
    Ensure Explorer Preview Pane is open or closed using UIA PreviewPaneToggleButton (falling back to Alt+P).
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [Parameter(Mandatory)][bool]$Open
    )
    Initialize-PtFileExplorerAddonsNative
    Initialize-PtUiAutomation
    $before = Get-PtExplorerPreviewPaneState -Hwnd $Hwnd
    $route = 'AlreadyDesired'
    if ($before.IsOpen -ne $Open) {
        $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$Hwnd)
        $btnCond = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'PreviewPaneToggleButton')
        $btn = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $btnCond)
        if ($btn) {
            $btn.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            $route = 'UIA-PreviewPaneToggleButton'
        } else {
            [PtFeaNative]::SetForegroundWindow([IntPtr]$Hwnd) | Out-Null
            Start-Sleep -Milliseconds 250
            Send-PtChord -Mods @(0x12) -Key 0x50 -Hwnd $Hwnd | Out-Null
            $route = 'Chord-AltP'
        }
        Start-Sleep -Milliseconds 900
    }
    $after = Get-PtExplorerPreviewPaneState -Hwnd $Hwnd
    [pscustomobject]@{
        WasOpen = $before.IsOpen
        IsOpen = $after.IsOpen
        Toggled = ($before.IsOpen -ne $after.IsOpen)
        Route = $route
        PreviewRegion = $after.PreviewRegion
    }
}

function Set-PtExplorerIconView {
    <# .SYNOPSIS
    Set an owned Explorer window's Shell COM CurrentViewMode and IconSize (e.g., 1 + 256/96/48).
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [int]$ViewMode = 1,
        [int]$IconSize = 256
    )
    $shell = New-Object -ComObject Shell.Application
    $win = @($shell.Windows() | Where-Object { [long]$_.HWND -eq $Hwnd }) | Select-Object -First 1
    if (-not $win) { throw "Explorer COM window not found for HWND $Hwnd" }
    $doc = $win.Document
    $doc.CurrentViewMode = $ViewMode
    $doc.IconSize = $IconSize
    Start-Sleep -Milliseconds 400
    [pscustomobject]@{ ViewMode = $doc.CurrentViewMode; IconSize = $doc.IconSize }
}

function Select-PtExplorerSingleFile {
    <# .SYNOPSIS
    Select and focus a single file in an owned Explorer window via Shell COM (0x1D flags).
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [Parameter(Mandatory)][string]$FileName
    )
    $shell = New-Object -ComObject Shell.Application
    $win = @($shell.Windows() | Where-Object { [long]$_.HWND -eq $Hwnd }) | Select-Object -First 1
    if (-not $win) { throw "Explorer COM window not found for HWND $Hwnd" }
    $doc = $win.Document
    $item = $doc.Folder.ParseName($FileName)
    if (-not $item) { throw "FolderItem not found in Explorer COM: $FileName" }
    $doc.SelectItem($item, 0x1D)
    Start-Sleep -Milliseconds 350
    @($doc.SelectedItems() | ForEach-Object { $_.Name })
}

function Get-PtExplorerListItemBounds {
    <# .SYNOPSIS
    Resolve physical UIA BoundingRectangle for a visible file ListItem inside an owned Explorer window.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [Parameter(Mandatory)][string]$FileName
    )
    Initialize-PtUiAutomation
    $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$Hwnd)
    $baseName = [IO.Path]::GetFileNameWithoutExtension($FileName)
    $cond = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)
    foreach ($it in $root.FindAll([Windows.Automation.TreeScope]::Descendants, $cond)) {
        try {
            $n = $it.Current.Name
            if ($n -ieq $FileName -or $n -ieq $baseName) {
                $r = $it.Current.BoundingRectangle
                if ($r.Width -gt 0 -and $r.Height -gt 0) {
                    return [pscustomobject]@{ Name = $n; X = [int]$r.X; Y = [int]$r.Y; Width = [int]$r.Width; Height = [int]$r.Height }
                }
            }
        } catch { }
    }
    $null
}

function Save-PtExplorerRegionCapture {
    <# .SYNOPSIS
    Raise an owned Explorer window above siblings, verify unoccluded hit-test at the region center, and capture PNG.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [Parameter(Mandatory)][int]$X,
        [Parameter(Mandatory)][int]$Y,
        [Parameter(Mandatory)][int]$Width,
        [Parameter(Mandatory)][int]$Height,
        [Parameter(Mandatory)][string]$Path
    )
    Initialize-PtFileExplorerAddonsNative
    [PtFeaNative]::RaiseWindowTop([IntPtr]$Hwnd)
    Start-Sleep -Milliseconds 300
    $cx = $X + [int]($Width / 2)
    $cy = $Y + [int]($Height / 2)
    if (-not [PtFeaNative]::IsPointOwnedByWindow([IntPtr]$Hwnd, $cx, $cy)) {
        [PtFeaNative]::RaiseWindowTop([IntPtr]$Hwnd)
        Start-Sleep -Milliseconds 350
        if (-not [PtFeaNative]::IsPointOwnedByWindow([IntPtr]$Hwnd, $cx, $cy)) {
            throw "Capture region center ($cx,$cy) is occluded by another window (expected root HWND $Hwnd)."
        }
    }
    [PtFeaNative]::CaptureRectPng($X, $Y, $Width, $Height, $Path)
    $Path
}

function Measure-PtFileExplorerImageMetrics {
    <# .SYNOPSIS
    Compute pixel diff percentage between two PNGs and/or color-bucket count and corner/region RGB samples.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [string]$BaselinePath = '',
        [int]$StartXPercent = 0,
        [int]$StartYPercent = 0,
        [int]$CornerInset = 8
    )
    Initialize-PtFileExplorerAddonsNative
    $diff = if ($BaselinePath) { [PtFeaNative]::CalcDiffPercent($BaselinePath, $Path, $StartXPercent, $StartYPercent) } else { $null }
    $buckets = [PtFeaNative]::CountColorBuckets($Path)
    $tl = [PtFeaNative]::SampleRgb($Path, $CornerInset, $CornerInset)
    $center = [PtFeaNative]::SampleMeanRgb($Path, 25, 75, 25, 75)
    [pscustomobject]@{
        DiffPercent = if ($null -ne $diff) { [Math]::Round($diff, 2) } else { $null }
        ColorBuckets = $buckets
        TopLeftRgb = $tl
        CenterMeanRgb = @([Math]::Round($center[0],1), [Math]::Round($center[1],1), [Math]::Round($center[2],1))
    }
}
