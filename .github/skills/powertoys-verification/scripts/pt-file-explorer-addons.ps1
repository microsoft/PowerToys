# File Explorer Add-ons (Preview Pane & Thumbnail Provider) helpers.
# Observations and state restoration only; no verdicts, no unowned Explorer/process termination.

function Get-PtFileExplorerShellexGuids {
    @{
        Preview   = '{8895b1c6-b41f-4c1c-a562-0d564250836f}'
        Thumbnail = '{e357fccd-a995-4576-b01f-234630154e96}'
    }
}

function Get-PtFileExplorerHandlerCatalog {
    @{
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
}

function Initialize-PtFileExplorerAddonsNative {
    if (([System.Management.Automation.PSTypeName]'PtFeaNative').Type) { return }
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
    public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    public static int[] GetDefaultExplorerPhysicalSize(IntPtr hwnd, int targetDipWidth, int targetDipHeight) {
        var prev = SetThreadDpiAwarenessContext((IntPtr)(-4));
        try {
            uint dpi = GetDpiForWindow(hwnd);
            if (dpi == 0) dpi = 96;
            int w = (int)Math.Round(targetDipWidth * (dpi / 96.0));
            int h = (int)Math.Round(targetDipHeight * (dpi / 96.0));
            IntPtr mon = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
            if (mon != IntPtr.Zero) {
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (GetMonitorInfo(mon, ref mi)) {
                    int maxW = Math.Max(400, (mi.rcWork.Right - mi.rcWork.Left) - 120);
                    int maxH = Math.Max(300, (mi.rcWork.Bottom - mi.rcWork.Top) - 100);
                    w = Math.Min(w, maxW);
                    h = Math.Min(h, maxH);
                }
            }
            return new[] { w, h };
        } finally {
            if (prev != IntPtr.Zero) SetThreadDpiAwarenessContext(prev);
        }
    }

    public static void NotifyAssocChanged() {
        SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
    }

    public static void RaiseWindowTop(IntPtr hwnd) {
        const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001, SWP_SHOWWINDOW = 0x0040;
        SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
        SetWindowPos(hwnd, new IntPtr(-2), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
        SetForegroundWindow(hwnd);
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
    $guids = Get-PtFileExplorerShellexGuids
    $guid = $guids[$Kind]
    $path = if ($Hive -eq 'HKCR') {
        "Registry::HKEY_CLASSES_ROOT\$Extension\shellex\$guid"
    } else {
        "HKCU:\Software\Classes\$Extension\shellex\$guid"
    }
    $item = Get-ItemProperty -LiteralPath $path -ErrorAction SilentlyContinue
    if ($null -eq $item) { return $null }
    $item.'(default)'
}

function Resolve-PtRegistryHiveRoot {
    param([Parameter(Mandatory)][ValidateSet('HKCU','HKLM')][string]$Hive)
    if ($Hive -eq 'HKCU') { [Microsoft.Win32.Registry]::CurrentUser } else { [Microsoft.Win32.Registry]::LocalMachine }
}

function Get-PtRegistryValueState {
    param(
        [Parameter(Mandatory)][ValidateSet('HKCU','HKLM')][string]$Hive,
        [Parameter(Mandatory)][string]$SubKeyPath,
        [AllowEmptyString()][string]$ValueName = ''
    )
    $root = Resolve-PtRegistryHiveRoot -Hive $Hive
    $key = $root.OpenSubKey($SubKeyPath, $false)
    if ($null -eq $key) {
        return [pscustomobject]@{ KeyExists = $false; ValueExists = $false; Kind = $null; Value = $null }
    }
    try {
        if (@($key.GetValueNames()) -contains $ValueName) {
            $kind = $key.GetValueKind($ValueName).ToString()
            $val = $key.GetValue($ValueName, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
            return [pscustomobject]@{ KeyExists = $true; ValueExists = $true; Kind = $kind; Value = [string]$val }
        }
        [pscustomobject]@{ KeyExists = $true; ValueExists = $false; Kind = $null; Value = $null }
    } finally {
        $key.Dispose()
    }
}

function Get-PtFileExplorerShellexSnapshot {
    <# .SYNOPSIS
    Capture targeted in-place HKCU shellex/(default), .svg/.qoi PerceivedType, and (when elevated) HKLM KindMap values for File Explorer Add-ons.
    #>
    [CmdletBinding()]
    param(
        [string[]]$Extensions = @('.md', '.svg', '.pdf', '.gcode', '.bgcode', '.qoi', '.stl', '.cpp', 'regfile'),
        [switch]$IncludeHklmKindMap
    )
    $shellElevated = [bool]((Get-Command Test-PtAdmin -ErrorAction Ignore) -and (Test-PtAdmin))
    if ($IncludeHklmKindMap.IsPresent -and -not $shellElevated) {
        throw 'IncludeHklmKindMap requires an elevated session capable of restoring HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\KindMap.'
    }
    if (-not $shellElevated) {
        if (-not (Get-Command Test-PtRunnerAdmin -ErrorAction Ignore)) {
            throw 'Cannot establish PowerToys Runner elevation (Test-PtRunnerAdmin unavailable); refusing incomplete non-elevated registry scope.'
        }
        $rInfo = Test-PtRunnerAdmin
        if (-not $rInfo -or -not $rInfo.Found -or ($rInfo.Elevated -ne $false)) {
            $stateDesc = if (-not $rInfo -or -not $rInfo.Found) { 'not found' } elseif ($null -eq $rInfo.Elevated) { 'unknown (token query failed)' } else { 'elevated' }
            throw "Refusing non-elevated registry scope because PowerToys Runner elevation is $stateDesc; Runner could mutate HKLM KindMap without an authorized restoration path."
        }
    }

    $guids = Get-PtFileExplorerShellexGuids
    $entries = @()
    foreach ($ext in $Extensions) {
        foreach ($guid in @($guids.Preview, $guids.Thumbnail)) {
            if ($ext -ieq 'regfile' -and $guid -eq $guids.Thumbnail) { continue }
            $sub = "Software\Classes\$ext\shellex\$guid"
            $entries += [pscustomobject]@{
                Hive = 'HKCU'; SubKeyPath = $sub; ValueName = ''
                State = (Get-PtRegistryValueState -Hive HKCU -SubKeyPath $sub -ValueName '')
            }
        }
    }
    foreach ($ext in @('.svg', '.qoi')) {
        $sub = "Software\Classes\$ext"
        $entries += [pscustomobject]@{
            Hive = 'HKCU'; SubKeyPath = $sub; ValueName = 'PerceivedType'
            State = (Get-PtRegistryValueState -Hive HKCU -SubKeyPath $sub -ValueName 'PerceivedType')
        }
    }
    if ($shellElevated -or $IncludeHklmKindMap.IsPresent) {
        foreach ($ext in @('.svg', '.qoi')) {
            $sub = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\KindMap'
            $entries += [pscustomobject]@{
                Hive = 'HKLM'; SubKeyPath = $sub; ValueName = $ext
                State = (Get-PtRegistryValueState -Hive HKLM -SubKeyPath $sub -ValueName $ext)
            }
        }
    }
    [pscustomobject]@{ Schema = 'PtFeaRegistrySnapshot.v3'; Entries = $entries }
}

function Restore-PtFileExplorerShellexSnapshot {
    <# .SYNOPSIS
    Restore captured HKCU shellex/PerceivedType (and elevated HKLM KindMap) values in place without wiping sibling values/subkeys; optional -ExpectedState guards concurrent edits.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Snapshot,
        $ExpectedState = $null
    )
    Initialize-PtFileExplorerAddonsNative
    if ($Snapshot.Schema -cne 'PtFeaRegistrySnapshot.v3') {
        throw 'Restore-PtFileExplorerShellexSnapshot requires a PtFeaRegistrySnapshot.v3 baseline.'
    }
    $base = @($Snapshot.Entries)
    if ($null -ne $ExpectedState) {
        if ($ExpectedState.Schema -cne 'PtFeaRegistrySnapshot.v3' -or @($ExpectedState.Entries).Count -ne $base.Count) {
            throw 'ExpectedState must be a matching PtFeaRegistrySnapshot.v3 snapshot.'
        }
        $exp = @($ExpectedState.Entries)
        for ($i = 0; $i -lt $base.Count; $i++) {
            $b = $base[$i]; $e = $exp[$i]
            $cur = Get-PtRegistryValueState -Hive $b.Hive -SubKeyPath $b.SubKeyPath -ValueName $b.ValueName
            $eqBase = ($cur.ValueExists -eq $b.State.ValueExists) -and ($cur.Value -ceq $b.State.Value) -and ($cur.Kind -ceq $b.State.Kind)
            $eqExp  = ($cur.ValueExists -eq $e.State.ValueExists) -and ($cur.Value -ceq $e.State.Value) -and ($cur.Kind -ceq $e.State.Kind)
            if (-not $eqBase -and -not $eqExp) {
                throw "Concurrent registry conflict at $($b.Hive)\$($b.SubKeyPath)\$($b.ValueName); aborting restore before writing."
            }
        }
    }

    $changed = $false
    foreach ($entry in $base) {
        $root = Resolve-PtRegistryHiveRoot -Hive $entry.Hive
        $cur = Get-PtRegistryValueState -Hive $entry.Hive -SubKeyPath $entry.SubKeyPath -ValueName $entry.ValueName
        if ($entry.State.ValueExists) {
            if ($cur.ValueExists -and $cur.Value -ceq $entry.State.Value -and $cur.Kind -ceq $entry.State.Kind) { continue }
            $kind = if ($entry.State.Kind) { [Microsoft.Win32.RegistryValueKind]::Parse([Microsoft.Win32.RegistryValueKind], $entry.State.Kind) } else { [Microsoft.Win32.RegistryValueKind]::String }
            $key = $root.CreateSubKey($entry.SubKeyPath, $true)
            try { $key.SetValue($entry.ValueName, $entry.State.Value, $kind) } finally { $key.Dispose() }
            $changed = $true
        } else {
            if ($cur.ValueExists) {
                $key = $root.OpenSubKey($entry.SubKeyPath, $true)
                if ($null -ne $key) {
                    try { $key.DeleteValue($entry.ValueName, $false) } finally { $key.Dispose() }
                    $changed = $true
                }
            }
            if (-not $entry.State.KeyExists) {
                # Remove run-created key (and empty shellex parent if leaf) only when completely empty
                $k = $root.OpenSubKey($entry.SubKeyPath, $false)
                if ($null -ne $k) {
                    $empty = $false
                    try { $empty = ($k.ValueCount -eq 0 -and $k.SubKeyCount -eq 0) } finally { $k.Dispose() }
                    if ($empty) { $root.DeleteSubKey($entry.SubKeyPath, $false); $changed = $true }
                }
                if ($entry.SubKeyPath -match '^(Software\\Classes\\[^\\]+)\\shellex\\\{[^\\]+\}$') {
                    $shPath = "$($Matches[1])\shellex"
                    $sk = $root.OpenSubKey($shPath, $false)
                    if ($null -ne $sk) {
                        $sEmpty = $false
                        try { $sEmpty = ($sk.ValueCount -eq 0 -and $sk.SubKeyCount -eq 0) } finally { $sk.Dispose() }
                        if ($sEmpty) { $root.DeleteSubKey($shPath, $false); $changed = $true }
                    }
                }
            }
        }
    }
    if ($changed) { [PtFeaNative]::NotifyAssocChanged() }
    $changed
}

function Test-PtFileExplorerShellexEqual {
    <# .SYNOPSIS
    Compare current targeted HKCU shellex/PerceivedType (and elevated HKLM KindMap) values against a captured baseline; returns mismatches.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Snapshot)
    if ($Snapshot.Schema -cne 'PtFeaRegistrySnapshot.v3') {
        throw 'Test-PtFileExplorerShellexEqual requires a PtFeaRegistrySnapshot.v3 baseline.'
    }
    $mismatches = @()
    foreach ($entry in @($Snapshot.Entries)) {
        $cur = Get-PtRegistryValueState -Hive $entry.Hive -SubKeyPath $entry.SubKeyPath -ValueName $entry.ValueName
        $lbl = "$($entry.Hive)\$($entry.SubKeyPath)\$($entry.ValueName)"
        if ($cur.ValueExists -ne $entry.State.ValueExists -or $cur.Value -cne $entry.State.Value -or $cur.Kind -cne $entry.State.Kind) {
            $mismatches += "${lbl}: expected Exists=$($entry.State.ValueExists) Value='$($entry.State.Value)', actual Exists=$($cur.ValueExists) Value='$($cur.Value)'"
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
    Read only newly appended log bytes since cursor creation; rethrows on persistent I/O errors so evidence loss is never hidden.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Cursor)
    if (-not (Test-Path -LiteralPath $Cursor.Directory)) { return '' }
    $parts = @()
    foreach ($file in (Get-ChildItem -LiteralPath $Cursor.Directory -Filter '*.log' -File)) {
        $start = if ($Cursor.Offsets.ContainsKey($file.FullName)) { [long]$Cursor.Offsets[$file.FullName] } else { 0L }
        $readOk = $false
        $lastErr = $null
        for ($try = 0; $try -lt 10; $try++) {
            try {
                $fs = [IO.FileStream]::new($file.FullName, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
                try {
                    if ($start -le $fs.Length) { $fs.Position = $start }
                    $sr = [IO.StreamReader]::new($fs)
                    $txt = $sr.ReadToEnd()
                    if ($txt.Length -gt 0) { $parts += $txt }
                } finally { $fs.Dispose() }
                $readOk = $true
                break
            } catch [IO.IOException] {
                $lastErr = $_
                Start-Sleep -Milliseconds 50
            }
        }
        if (-not $readOk) { throw $lastErr }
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

function Assert-PtOwnedExplorerWindowIdentity {
    param($WindowIdentity, [long]$Hwnd = 0)
    $session = Get-PtActiveResourceSession
    if (-not $session) { throw 'Owned Explorer window operation requires an active resource session.' }
    Assert-PtResourceSession $session
    if ($null -eq $WindowIdentity) {
        if ($Hwnd -le 0) { throw 'Supply -WindowIdentity or a positive -Hwnd of a recorded owned Explorer window.' }
        $rec = @($session.Windows | Where-Object { $_.Ownership -eq 'Owned' -and -not $_.Closed -and $_.Identity.hwnd -eq $Hwnd })
        if ($rec.Count -ne 1) { throw "No unique active owned Explorer record found for HWND $Hwnd." }
        $WindowIdentity = $rec[0].Identity
    } else {
        $rec = @($session.Windows | Where-Object { $_.Ownership -eq 'Owned' -and -not $_.Closed -and $_.Identity.hwnd -eq $WindowIdentity.hwnd })
        if ($rec.Count -ne 1 -or (ConvertTo-Json $rec[0].Identity -Compress) -cne (ConvertTo-Json $WindowIdentity -Compress)) {
            throw 'Supplied WindowIdentity does not match an active recorded owned Explorer window.'
        }
    }
    Assert-PtWindowIdentity $WindowIdentity
    $ownerProc = Get-Process -Id $WindowIdentity.processId -ErrorAction Stop
    if ($WindowIdentity.className -ine 'CabinetWClass' -or $ownerProc.ProcessName -ine 'explorer') {
        throw "Owned window HWND $($WindowIdentity.hwnd) is not a File Explorer window ($($WindowIdentity.className) / $($ownerProc.ProcessName))."
    }
    $WindowIdentity
}

function Set-PtExplorerWindowPhysicalBounds {
    <# .SYNOPSIS
    Position and resize an owned Explorer window in physical pixels (defaulting to ~1100x650 DIPs scaled for monitor DPI and clamped to work area).
    #>
    [CmdletBinding()]
    param(
        $WindowIdentity,
        [long]$Hwnd = 0,
        [int]$X = 80,
        [int]$Y = 60,
        [int]$Width = 0,
        [int]$Height = 0
    )
    Initialize-PtFileExplorerAddonsNative
    $id = Assert-PtOwnedExplorerWindowIdentity -WindowIdentity $WindowIdentity -Hwnd $Hwnd
    if ($Width -le 0 -or $Height -le 0) {
        $sz = [PtFeaNative]::GetDefaultExplorerPhysicalSize([IntPtr][long]$id.hwnd, 1100, 650)
        if ($Width -le 0)  { $Width  = $sz[0] }
        if ($Height -le 0) { $Height = $sz[1] }
    }
    [PtFeaNative]::MoveWindowPhysical([IntPtr][long]$id.hwnd, $X, $Y, $Width, $Height)
    Start-Sleep -Milliseconds 350
    [PtFeaNative]::GetPhysicalWindowRect([IntPtr][long]$id.hwnd)
}

function Set-PtExplorerIconView {
    <# .SYNOPSIS
    Set an owned Explorer window's Shell COM CurrentViewMode and IconSize (e.g., 1 + 256/96/48).
    #>
    [CmdletBinding()]
    param(
        $WindowIdentity,
        [long]$Hwnd = 0,
        [int]$ViewMode = 1,
        [int]$IconSize = 256
    )
    $id = Assert-PtOwnedExplorerWindowIdentity -WindowIdentity $WindowIdentity -Hwnd $Hwnd
    $shell = New-Object -ComObject Shell.Application
    $win = @($shell.Windows() | Where-Object { [long]$_.HWND -eq [long]$id.hwnd }) | Select-Object -First 1
    if (-not $win) { throw "Explorer COM window not found for owned HWND $($id.hwnd)" }
    $doc = $win.Document
    $doc.CurrentViewMode = $ViewMode
    $doc.IconSize = $IconSize
    Start-Sleep -Milliseconds 400
    [pscustomobject]@{ ViewMode = $doc.CurrentViewMode; IconSize = $doc.IconSize }
}

function Get-PtExplorerListItemBounds {
    <# .SYNOPSIS
    Resolve physical UIA BoundingRectangle for a visible file ListItem; prefers unique full-filename match and rejects ambiguous stem matches.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [Parameter(Mandatory)][string]$FileName
    )
    if (-not (Get-Command Initialize-PtUiAutomation -ErrorAction Ignore)) { . "$PSScriptRoot\pt-uia.ps1" }
    Initialize-PtUiAutomation
    $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$Hwnd)
    $baseName = [IO.Path]::GetFileNameWithoutExtension($FileName)
    $cond = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)
    $exactMatches = @()
    $stemMatches = @()
    foreach ($it in $root.FindAll([Windows.Automation.TreeScope]::Descendants, $cond)) {
        try {
            $n = $it.Current.Name
            $r = $it.Current.BoundingRectangle
            if ($r.Width -le 0 -or $r.Height -le 0) { continue }
            $rec = [pscustomobject]@{ Name = $n; X = [int]$r.X; Y = [int]$r.Y; Width = [int]$r.Width; Height = [int]$r.Height }
            if ($n -ieq $FileName) { $exactMatches += $rec }
            elseif ($n -ieq $baseName) { $stemMatches += $rec }
        } catch { }
    }
    if ($exactMatches.Count -eq 1) { return $exactMatches[0] }
    if ($exactMatches.Count -gt 1) { throw "Ambiguous Explorer ListItem match for exact filename '$FileName' ($($exactMatches.Count) visible items)." }
    if ($stemMatches.Count -eq 1) { return $stemMatches[0] }
    if ($stemMatches.Count -gt 1) { throw "Ambiguous Explorer ListItem stem match '$baseName' for '$FileName' ($($stemMatches.Count) visible items; show extensions or use unique stems)." }
    $null
}

function Save-PtExplorerRegionCapture {
    <# .SYNOPSIS
    Raise an owned Explorer window above siblings and capture a verified, unoccluded crop via Save-PtOwnedScreenshot.
    #>
    [CmdletBinding()]
    param(
        $WindowIdentity,
        [long]$Hwnd = 0,
        [Parameter(Mandatory)][int]$X,
        [Parameter(Mandatory)][int]$Y,
        [Parameter(Mandatory)][int]$Width,
        [Parameter(Mandatory)][int]$Height,
        [Parameter(Mandatory)][string]$Path
    )
    Initialize-PtFileExplorerAddonsNative
    $WindowIdentity = Assert-PtOwnedExplorerWindowIdentity -WindowIdentity $WindowIdentity -Hwnd $Hwnd
    [PtFeaNative]::RaiseWindowTop([IntPtr][long]$WindowIdentity.hwnd)
    Start-Sleep -Milliseconds 300
    $region = [pscustomobject]@{ Left = $X; Top = $Y; Width = $Width; Height = $Height }
    Save-PtOwnedScreenshot -Path $Path -WindowIdentity @($WindowIdentity) -OpaqueBackgroundIdentity $WindowIdentity -Region $region | Out-Null
    $Path
}

function Measure-PtFileExplorerImageMetrics {
    <# .SYNOPSIS
    Compute pixel diff percentage between two PNGs, color-bucket richness, an explicit interior sample pixel, and center mean RGB.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [string]$BaselinePath = '',
        [int]$StartXPercent = 0,
        [int]$StartYPercent = 0,
        [ValidateRange(0,100)][int]$SampleXPercent = 18,
        [ValidateRange(0,100)][int]$SampleYPercent = 18
    )
    Initialize-PtFileExplorerAddonsNative
    $diff = if ($BaselinePath) { [PtFeaNative]::CalcDiffPercent($BaselinePath, $Path, $StartXPercent, $StartYPercent) } else { $null }
    $buckets = [PtFeaNative]::CountColorBuckets($Path)
    $bmp = [System.Drawing.Bitmap]::new($Path)
    try {
        $sx = [int]($bmp.Width * $SampleXPercent / 100)
        $sy = [int]($bmp.Height * $SampleYPercent / 100)
    } finally { $bmp.Dispose() }
    $sampleRgb = [PtFeaNative]::SampleRgb($Path, $sx, $sy)
    $center = [PtFeaNative]::SampleMeanRgb($Path, 25, 75, 25, 75)
    [pscustomobject]@{
        DiffPercent = if ($null -ne $diff) { [Math]::Round($diff, 2) } else { $null }
        ColorBuckets = $buckets
        SampleRgb = $sampleRgb
        CenterMeanRgb = @([Math]::Round($center[0],1), [Math]::Round($center[1],1), [Math]::Round($center[2],1))
    }
}
