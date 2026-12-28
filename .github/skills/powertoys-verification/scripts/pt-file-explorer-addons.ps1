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

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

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

function Resolve-PtRegistryHiveRoot {
    param([Parameter(Mandatory)][ValidateSet('HKCU','HKLM')][string]$Hive)
    if ($Hive -eq 'HKCU') { [Microsoft.Win32.Registry]::CurrentUser } else { [Microsoft.Win32.Registry]::LocalMachine }
}

function ConvertTo-PtTypedRegistryValue {
    param([AllowNull()]$RawValue, [Parameter(Mandatory)][Microsoft.Win32.RegistryValueKind]$Kind)
    switch ($Kind) {
        'String'       { return [pscustomobject]@{ Kind = 'String';       Data = [string]$RawValue } }
        'ExpandString' { return [pscustomobject]@{ Kind = 'ExpandString'; Data = [string]$RawValue } }
        'DWord'        { return [pscustomobject]@{ Kind = 'DWord';        Data = [int]$RawValue } }
        'QWord'        { return [pscustomobject]@{ Kind = 'QWord';        Data = [long]$RawValue } }
        'MultiString'  {
            $items = @($RawValue | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ })
            return [pscustomobject]@{ Kind = 'MultiString'; Data = $items }
        }
        { $_ -in 'Binary','None' } {
            [byte[]]$bytes = [byte[]]::new(0)
            if ($null -ne $RawValue) { [byte[]]$bytes = [byte[]]$RawValue }
            return [pscustomobject]@{ Kind = $Kind.ToString(); Data = [Convert]::ToBase64String($bytes) }
        }
        default        { throw "Unsupported registry value kind '$Kind' in borrowed baseline; refusing lossy snapshot." }
    }
}

function ConvertFrom-PtTypedRegistryValue {
    param([Parameter(Mandatory)]$Entry)
    $kind = [Microsoft.Win32.RegistryValueKind]::Parse([Microsoft.Win32.RegistryValueKind], $Entry.Kind)
    switch ($Entry.Kind) {
        'String'       { return [pscustomobject]@{ Kind = $kind; Data = [string]$Entry.Data } }
        'ExpandString' { return [pscustomobject]@{ Kind = $kind; Data = [string]$Entry.Data } }
        'DWord'        { return [pscustomobject]@{ Kind = $kind; Data = [int]$Entry.Data } }
        'QWord'        { return [pscustomobject]@{ Kind = $kind; Data = [long]$Entry.Data } }
        'MultiString'  {
            $items = @($Entry.Data | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ })
            $arr = [string[]]::new($items.Count)
            for ($i = 0; $i -lt $items.Count; $i++) { $arr[$i] = $items[$i] }
            return [pscustomobject]@{ Kind = $kind; Data = $arr }
        }
        { $_ -in 'Binary','None' } {
            $bytes = [byte[]]::new(0)
            if (-not [string]::IsNullOrEmpty($Entry.Data)) { $bytes = [Convert]::FromBase64String([string]$Entry.Data) }
            return [pscustomobject]@{ Kind = $kind; Data = $bytes }
        }
        default        { throw "Unsupported serialized registry value kind '$($Entry.Kind)'." }
    }
}

function Test-PtTypedRegistryValueEqual {
    param($Left, $Right)
    if ($null -eq $Left -and $null -eq $Right) { return $true }
    if ($null -eq $Left -or $null -eq $Right) { return $false }
    if ($Left.Kind -cne $Right.Kind) { return $false }
    if ($Left.Kind -eq 'MultiString') {
        $a = @($Left.Data); $b = @($Right.Data)
        if ($a.Count -ne $b.Count) { return $false }
        for ($i = 0; $i -lt $a.Count; $i++) { if ($a[$i] -cne $b[$i]) { return $false } }
        return $true
    }
    return ($Left.Data -ceq $Right.Data)
}

function Get-PtRegistryKeyTreeSnapshot {
    param(
        [Parameter(Mandatory)][ValidateSet('HKCU','HKLM')][string]$Hive,
        [Parameter(Mandatory)][string]$SubKeyPath
    )
    $root = Resolve-PtRegistryHiveRoot -Hive $Hive
    $key = $root.OpenSubKey($SubKeyPath, $false)
    if ($null -eq $key) {
        return [pscustomobject]@{ Exists = $false; Values = @(); SubKeys = @() }
    }
    try {
        $vals = @()
        foreach ($vName in ($key.GetValueNames() | Sort-Object)) {
            $kind = $key.GetValueKind($vName)
            $raw = $key.GetValue($vName, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
            $enc = ConvertTo-PtTypedRegistryValue -RawValue $raw -Kind $kind
            $vals += [pscustomobject]@{ Name = $vName; Kind = $enc.Kind; Data = $enc.Data }
        }
        $subs = @()
        foreach ($subName in ($key.GetSubKeyNames() | Sort-Object)) {
            $subs += [pscustomobject]@{
                Name = $subName
                Tree = (Get-PtRegistryKeyTreeSnapshot -Hive $Hive -SubKeyPath "$SubKeyPath\$subName")
            }
        }
        [pscustomobject]@{ Exists = $true; Values = $vals; SubKeys = $subs }
    } finally {
        $key.Dispose()
    }
}

function Restore-PtRegistryKeyTreeSnapshot {
    param(
        [Parameter(Mandatory)][ValidateSet('HKCU','HKLM')][string]$Hive,
        [Parameter(Mandatory)][string]$SubKeyPath,
        [Parameter(Mandatory)]$Tree
    )
    $root = Resolve-PtRegistryHiveRoot -Hive $Hive
    $changed = $false
    if (-not $Tree.Exists) {
        $existing = $root.OpenSubKey($SubKeyPath, $false)
        if ($null -ne $existing) {
            $existing.Dispose()
            $root.DeleteSubKeyTree($SubKeyPath, $false)
            return $true
        }
        return $false
    }
    # CreateSubKey opens an existing key in place without deleting sibling values or subkeys
    $existedBefore = $false
    $probe = $root.OpenSubKey($SubKeyPath, $false)
    if ($null -ne $probe) { $existedBefore = $true; $probe.Dispose() }
    $key = $root.CreateSubKey($SubKeyPath, $true)
    if (-not $existedBefore) { $changed = $true }
    try {
        $expectedValNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($v in @($Tree.Values)) { [void]$expectedValNames.Add($v.Name) }
        foreach ($curName in @($key.GetValueNames())) {
            if (-not $expectedValNames.Contains($curName)) {
                $key.DeleteValue($curName, $false)
                $changed = $true
            }
        }
        foreach ($v in @($Tree.Values)) {
            $needSet = $true
            if (@($key.GetValueNames()) -contains $v.Name) {
                $curKind = $key.GetValueKind($v.Name)
                $curRaw = $key.GetValue($v.Name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
                $curEnc = ConvertTo-PtTypedRegistryValue -RawValue $curRaw -Kind $curKind
                if (Test-PtTypedRegistryValueEqual -Left $curEnc -Right $v) { $needSet = $false }
            }
            if ($needSet) {
                $dec = ConvertFrom-PtTypedRegistryValue -Entry $v
                $key.SetValue($v.Name, $dec.Data, $dec.Kind)
                $changed = $true
            }
        }
        $expectedSubNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($s in @($Tree.SubKeys)) { [void]$expectedSubNames.Add($s.Name) }
        foreach ($curSub in @($key.GetSubKeyNames())) {
            if (-not $expectedSubNames.Contains($curSub)) {
                $key.DeleteSubKeyTree($curSub, $false)
                $changed = $true
            }
        }
        foreach ($s in @($Tree.SubKeys)) {
            if (Restore-PtRegistryKeyTreeSnapshot -Hive $Hive -SubKeyPath "$SubKeyPath\$($s.Name)" -Tree $s.Tree) {
                $changed = $true
            }
        }
    } finally {
        $key.Dispose()
    }
    $changed
}

function Compare-PtRegistryKeyTreeSnapshot {
    param(
        [Parameter(Mandatory)][string]$Label,
        [Parameter(Mandatory)]$Expected,
        [Parameter(Mandatory)]$Actual
    )
    $diffs = @()
    if ($Expected.Exists -ne $Actual.Exists) {
        return @("${Label}: expected Exists=$($Expected.Exists), actual Exists=$($Actual.Exists)")
    }
    if (-not $Expected.Exists) { return @() }
    $expVals = @{}; foreach ($v in @($Expected.Values)) { $expVals[$v.Name.ToLowerInvariant()] = $v }
    $actVals = @{}; foreach ($v in @($Actual.Values))   { $actVals[$v.Name.ToLowerInvariant()] = $v }
    foreach ($k in ($expVals.Keys + $actVals.Keys | Select-Object -Unique)) {
        if (-not $expVals.ContainsKey($k)) { $diffs += "${Label}\value[$($actVals[$k].Name)]: unexpected value present" }
        elseif (-not $actVals.ContainsKey($k)) { $diffs += "${Label}\value[$($expVals[$k].Name)]: missing expected value" }
        elseif (-not (Test-PtTypedRegistryValueEqual -Left $expVals[$k] -Right $actVals[$k])) {
            $diffs += "${Label}\value[$($expVals[$k].Name)]: kind/data mismatch (expected $($expVals[$k].Kind), got $($actVals[$k].Kind))"
        }
    }
    $expSubs = @{}; foreach ($s in @($Expected.SubKeys)) { $expSubs[$s.Name.ToLowerInvariant()] = $s }
    $actSubs = @{}; foreach ($s in @($Actual.SubKeys))   { $actSubs[$s.Name.ToLowerInvariant()] = $s }
    foreach ($k in ($expSubs.Keys + $actSubs.Keys | Select-Object -Unique)) {
        if (-not $expSubs.ContainsKey($k)) { $diffs += "${Label}\$($actSubs[$k].Name): unexpected subkey present" }
        elseif (-not $actSubs.ContainsKey($k)) { $diffs += "${Label}\$($expSubs[$k].Name): missing expected subkey" }
        else { $diffs += @(Compare-PtRegistryKeyTreeSnapshot -Label "${Label}\$($expSubs[$k].Name)" -Expected $expSubs[$k].Tree -Actual $actSubs[$k].Tree) }
    }
    $diffs
}

function Get-PtFileExplorerAffectedRegistryTargets {
    <# .SYNOPSIS
    Enumerate every HKCU extension/CLSID/shellex tree, PreviewHandlers list value, and elevated HKLM KindMap value touched by PowerPreviewModule.
    #>
    [CmdletBinding()]
    param(
        [string]$InstallDir = '',
        [switch]$IncludeHklmKindMap
    )
    if ([string]::IsNullOrWhiteSpace($InstallDir)) {
        $runner = Get-Process -Name 'PowerToys' -ErrorAction SilentlyContinue | Where-Object { $_.Path } | Select-Object -First 1
        if (-not $runner) { throw 'Cannot resolve PowerToys install directory: pass -InstallDir or ensure PowerToys.exe is running.' }
        $InstallDir = Split-Path -Parent $runner.Path
    }
    $monacoJsonPath = Join-Path $InstallDir 'Assets\Monaco\monaco_languages.json'
    if (-not (Test-Path -LiteralPath $monacoJsonPath)) {
        throw "Installed Monaco language list not found: $monacoJsonPath"
    }

    # Positively verify Runner elevation before omitting HKLM KindMap from a non-elevated snapshot.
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

    $extMarkdown = @('.md', '.markdown', '.mdown', '.mkdn', '.mkd', '.mdwn', '.mdtxt', '.mdtext')
    $extExcludedFromMonaco = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($e in ($extMarkdown + @('.svg', '.svgz'))) { [void]$extExcludedFromMonaco.Add($e) }

    $monacoExts = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $monacoJson = ConvertFrom-Json (Read-PtSharedFileText -Path $monacoJsonPath)
    foreach ($entry in @($monacoJson.list)) {
        foreach ($ext in @($entry.extensions)) {
            if ($ext -and -not $extExcludedFromMonaco.Contains($ext)) { [void]$monacoExts.Add($ext) }
        }
    }

    # Full extension trees for .svg and .qoi (disabling PerceivedType can delete the entire extension key tree)
    $fullExtTrees = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($e in @('.svg', '.qoi')) { [void]$fullExtTrees.Add($e) }

    $previewClasses = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($e in ($extMarkdown + @('.pdf', '.gcode', '.bgcode') + @($monacoExts))) {
        if (-not $fullExtTrees.Contains($e)) { [void]$previewClasses.Add($e) }
    }
    if ($monacoExts.Contains('.reg')) { [void]$previewClasses.Add('regfile') }

    $thumbExts = @('.pdf', '.gcode', '.bgcode', '.stl')
    $keyTargets = @()
    foreach ($ext in ($fullExtTrees | Sort-Object)) {
        $keyTargets += [pscustomobject]@{ Kind = 'KeyTree'; Hive = 'HKCU'; SubKeyPath = "Software\Classes\$ext" }
    }
    foreach ($cls in ($previewClasses | Sort-Object)) {
        $keyTargets += [pscustomobject]@{ Kind = 'KeyTree'; Hive = 'HKCU'; SubKeyPath = "Software\Classes\$cls\shellex\$script:PtFeaPreviewHandlerGuid" }
    }
    foreach ($ext in $thumbExts) {
        $keyTargets += [pscustomobject]@{ Kind = 'KeyTree'; Hive = 'HKCU'; SubKeyPath = "Software\Classes\$ext\shellex\$script:PtFeaThumbnailProviderGuid" }
    }
    # All 13 handler CLSID trees under HKCU\Software\Classes\CLSID
    $clsidSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($kind in @('Preview','Thumbnail')) {
        foreach ($ext in $script:PtFeaCatalog[$kind].Keys) {
            [void]$clsidSet.Add($script:PtFeaCatalog[$kind][$ext].Clsid)
        }
    }
    foreach ($clsid in ($clsidSet | Sort-Object)) {
        $keyTargets += [pscustomobject]@{ Kind = 'KeyTree'; Hive = 'HKCU'; SubKeyPath = "Software\Classes\CLSID\$clsid" }
    }

    # PreviewHandlers registration list values under HKCU
    $valueTargets = @()
    foreach ($ext in ($script:PtFeaCatalog.Preview.Keys | Sort-Object)) {
        $valueTargets += [pscustomobject]@{
            Kind = 'SingleValue'; Hive = 'HKCU'
            SubKeyPath = 'Software\Microsoft\Windows\CurrentVersion\PreviewHandlers'
            ValueName = $script:PtFeaCatalog.Preview[$ext].Clsid
        }
    }
    if ($shellElevated -or $IncludeHklmKindMap.IsPresent) {
        $valueTargets += @(
            [pscustomobject]@{ Kind = 'SingleValue'; Hive = 'HKLM'; SubKeyPath = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\KindMap'; ValueName = '.svg' }
            [pscustomobject]@{ Kind = 'SingleValue'; Hive = 'HKLM'; SubKeyPath = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\KindMap'; ValueName = '.qoi' }
        )
    }
    [pscustomobject]@{ InstallDir = $InstallDir; KeyTargets = $keyTargets; ValueTargets = $valueTargets }
}

function Get-PtSingleRegistryValueSnapshot {
    param(
        [Parameter(Mandatory)][ValidateSet('HKCU','HKLM')][string]$Hive,
        [Parameter(Mandatory)][string]$SubKeyPath,
        [Parameter(Mandatory)][string]$ValueName
    )
    $root = Resolve-PtRegistryHiveRoot -Hive $Hive
    $key = $root.OpenSubKey($SubKeyPath, $false)
    if ($null -eq $key) {
        return [pscustomobject]@{ KeyExists = $false; ValueExists = $false; Value = $null }
    }
    try {
        if (@($key.GetValueNames()) -contains $ValueName) {
            $kind = $key.GetValueKind($ValueName)
            $raw = $key.GetValue($ValueName, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
            return [pscustomobject]@{ KeyExists = $true; ValueExists = $true; Value = (ConvertTo-PtTypedRegistryValue -RawValue $raw -Kind $kind) }
        }
        [pscustomobject]@{ KeyExists = $true; ValueExists = $false; Value = $null }
    } finally {
        $key.Dispose()
    }
}

function Restore-PtSingleRegistryValueSnapshot {
    param(
        [Parameter(Mandatory)][ValidateSet('HKCU','HKLM')][string]$Hive,
        [Parameter(Mandatory)][string]$SubKeyPath,
        [Parameter(Mandatory)][string]$ValueName,
        [Parameter(Mandatory)]$Snapshot
    )
    $root = Resolve-PtRegistryHiveRoot -Hive $Hive
    $cur = Get-PtSingleRegistryValueSnapshot -Hive $Hive -SubKeyPath $SubKeyPath -ValueName $ValueName
    if ($Snapshot.ValueExists) {
        if ($cur.ValueExists -and (Test-PtTypedRegistryValueEqual -Left $cur.Value -Right $Snapshot.Value)) { return $false }
        $key = $root.CreateSubKey($SubKeyPath, $true)
        try {
            $dec = ConvertFrom-PtTypedRegistryValue -Entry $Snapshot.Value
            $key.SetValue($ValueName, $dec.Data, $dec.Kind)
        } finally { $key.Dispose() }
        return $true
    }
    if (-not $cur.ValueExists) { return $false }
    $key = $root.OpenSubKey($SubKeyPath, $true)
    if ($null -eq $key) { return $false }
    try {
        $key.DeleteValue($ValueName, $false)
    } finally { $key.Dispose() }
    $true
}

function Get-PtFileExplorerShellexSnapshot {
    <# .SYNOPSIS
    Capture complete typed registry key trees and PerceivedType/KindMap values across all File Explorer Add-ons associations.
    #>
    [CmdletBinding()]
    param(
        [string]$InstallDir = '',
        [switch]$IncludeHklmKindMap
    )
    $targets = Get-PtFileExplorerAffectedRegistryTargets -InstallDir $InstallDir -IncludeHklmKindMap:$IncludeHklmKindMap
    $keyEntries = @()
    foreach ($t in $targets.KeyTargets) {
        $keyEntries += [pscustomobject]@{
            Kind = 'KeyTree'; Hive = $t.Hive; SubKeyPath = $t.SubKeyPath
            Tree = (Get-PtRegistryKeyTreeSnapshot -Hive $t.Hive -SubKeyPath $t.SubKeyPath)
        }
    }
    $valEntries = @()
    foreach ($t in $targets.ValueTargets) {
        $valEntries += [pscustomobject]@{
            Kind = 'SingleValue'; Hive = $t.Hive; SubKeyPath = $t.SubKeyPath; ValueName = $t.ValueName
            State = (Get-PtSingleRegistryValueSnapshot -Hive $t.Hive -SubKeyPath $t.SubKeyPath -ValueName $t.ValueName)
        }
    }
    [pscustomobject]@{
        Schema = 'PtFeaRegistrySnapshot.v2'
        InstallDir = $targets.InstallDir
        Keys = $keyEntries
        Values = $valEntries
    }
}

function Restore-PtFileExplorerShellexSnapshot {
    <# .SYNOPSIS
    Conflict-guarded in-place restoration of typed registry key trees and values against an attributed -ExpectedState post-snapshot.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Snapshot,
        [Parameter(Mandatory)]$ExpectedState
    )
    Initialize-PtFileExplorerAddonsNative
    if ($Snapshot.Schema -cne 'PtFeaRegistrySnapshot.v2' -or $ExpectedState.Schema -cne 'PtFeaRegistrySnapshot.v2') {
        throw 'Restore-PtFileExplorerShellexSnapshot requires PtFeaRegistrySnapshot.v2 baseline and ExpectedState snapshots.'
    }
    $baseKeys = @($Snapshot.Keys); $expKeys = @($ExpectedState.Keys)
    $baseVals = @($Snapshot.Values); $expVals = @($ExpectedState.Values)
    if ($baseKeys.Count -ne $expKeys.Count -or $baseVals.Count -ne $expVals.Count) {
        throw 'Baseline and ExpectedState registry snapshots must cover the exact same target sets.'
    }

    # Pre-check every target before mutating any registry entry: reject concurrent changes that match neither baseline nor ExpectedState.
    $conflicts = @()
    $keysToRestore = @()
    for ($i = 0; $i -lt $baseKeys.Count; $i++) {
        $bk = $baseKeys[$i]; $ek = $expKeys[$i]
        if ($bk.Hive -cne $ek.Hive -or $bk.SubKeyPath -ine $ek.SubKeyPath) {
            throw "Target order mismatch between baseline and ExpectedState at key index $i."
        }
        $lbl = "$($bk.Hive)\$($bk.SubKeyPath)"
        $cur = Get-PtRegistryKeyTreeSnapshot -Hive $bk.Hive -SubKeyPath $bk.SubKeyPath
        if (@(Compare-PtRegistryKeyTreeSnapshot -Label $lbl -Expected $bk.Tree -Actual $cur).Count -eq 0) { continue }
        $expDiff = @(Compare-PtRegistryKeyTreeSnapshot -Label $lbl -Expected $ek.Tree -Actual $cur)
        if ($expDiff.Count -gt 0) {
            $conflicts += "Concurrent registry conflict at ${lbl}: $($expDiff -join '; ')"
            continue
        }
        $keysToRestore += $bk
    }

    $valsToRestore = @()
    $parentGroups = [ordered]@{}
    for ($i = 0; $i -lt $baseVals.Count; $i++) {
        $bv = $baseVals[$i]; $ev = $expVals[$i]
        if ($bv.Hive -cne $ev.Hive -or $bv.SubKeyPath -ine $ev.SubKeyPath -or $bv.ValueName -cne $ev.ValueName) {
            throw "Target order mismatch between baseline and ExpectedState at value index $i."
        }
        $gKey = "$($bv.Hive)\$($bv.SubKeyPath)".ToLowerInvariant()
        if (-not $parentGroups.Contains($gKey)) {
            $parentGroups[$gKey] = [pscustomobject]@{
                Hive = $bv.Hive; SubKeyPath = $bv.SubKeyPath
                BaseKeyExists = [bool]$bv.State.KeyExists
                ExpKeyExists = [bool]$ev.State.KeyExists
                ValueNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            }
        }
        [void]$parentGroups[$gKey].ValueNames.Add($bv.ValueName)

        $lbl = "$($bv.Hive)\$($bv.SubKeyPath)\$($bv.ValueName)"
        $cur = Get-PtSingleRegistryValueSnapshot -Hive $bv.Hive -SubKeyPath $bv.SubKeyPath -ValueName $bv.ValueName
        $matchesBase = ($bv.State.ValueExists -eq $cur.ValueExists) -and (-not $bv.State.ValueExists -or (Test-PtTypedRegistryValueEqual -Left $bv.State.Value -Right $cur.Value))
        if ($matchesBase) { continue }
        $matchesExp = ($ev.State.ValueExists -eq $cur.ValueExists) -and (-not $ev.State.ValueExists -or (Test-PtTypedRegistryValueEqual -Left $ev.State.Value -Right $cur.Value))
        if (-not $matchesExp) {
            $conflicts += "Concurrent registry conflict at ${lbl}: live state matches neither baseline nor ExpectedState."
            continue
        }
        $valsToRestore += $bv
    }

    # Pre-check parent-key existence (and refuse removing a run-created parent key that now holds unrelated contents)
    foreach ($grp in $parentGroups.Values) {
        $root = Resolve-PtRegistryHiveRoot -Hive $grp.Hive
        $k = $root.OpenSubKey($grp.SubKeyPath, $false)
        $curKeyExists = ($null -ne $k)
        $hasUnrelated = $false
        if ($curKeyExists) {
            try {
                if ($k.SubKeyCount -gt 0) { $hasUnrelated = $true }
                else {
                    foreach ($vn in @($k.GetValueNames())) {
                        if (-not $grp.ValueNames.Contains($vn)) { $hasUnrelated = $true; break }
                    }
                }
            } finally { $k.Dispose() }
        }
        $pLbl = "$($grp.Hive)\$($grp.SubKeyPath)"
        if ($curKeyExists -ne $grp.BaseKeyExists -and $curKeyExists -ne $grp.ExpKeyExists) {
            $conflicts += "Concurrent registry conflict at parent key ${pLbl}: KeyExists=$curKeyExists matches neither baseline ($($grp.BaseKeyExists)) nor ExpectedState ($($grp.ExpKeyExists))."
        } elseif (-not $grp.BaseKeyExists -and $curKeyExists -and $hasUnrelated) {
            $conflicts += "Concurrent registry conflict at parent key ${pLbl}: unrelated values or subkeys exist in run-created key."
        }
    }

    if ($conflicts.Count -gt 0) {
        throw ("Registry restoration aborted before writing due to concurrent changes: " + ($conflicts -join ' | '))
    }

    $changed = $false
    foreach ($entry in $keysToRestore) {
        if (Restore-PtRegistryKeyTreeSnapshot -Hive $entry.Hive -SubKeyPath $entry.SubKeyPath -Tree $entry.Tree) {
            $changed = $true
        }
    }
    foreach ($entry in $valsToRestore) {
        if (Restore-PtSingleRegistryValueSnapshot -Hive $entry.Hive -SubKeyPath $entry.SubKeyPath -ValueName $entry.ValueName -Snapshot $entry.State) {
            $changed = $true
        }
    }
    # Reconcile shared parent-key existence once all grouped values are restored
    foreach ($grp in $parentGroups.Values) {
        $root = Resolve-PtRegistryHiveRoot -Hive $grp.Hive
        $probe = $root.OpenSubKey($grp.SubKeyPath, $false)
        $curKeyExists = ($null -ne $probe)
        $isEmpty = $false
        if ($curKeyExists) {
            try { $isEmpty = ($probe.ValueCount -eq 0 -and $probe.SubKeyCount -eq 0) } finally { $probe.Dispose() }
        }
        if ($grp.BaseKeyExists -and -not $curKeyExists) {
            $created = $root.CreateSubKey($grp.SubKeyPath, $true)
            if ($null -ne $created) { $created.Dispose() }
            $changed = $true
        } elseif (-not $grp.BaseKeyExists -and $curKeyExists) {
            if (-not $isEmpty) {
                throw "Registry restore conflict: unrelated contents remain in $($grp.Hive)\$($grp.SubKeyPath)."
            }
            $root.DeleteSubKey($grp.SubKeyPath, $false)
            $changed = $true
        }
    }
    if ($changed) { [PtFeaNative]::NotifyAssocChanged() }
    $changed
}

function Test-PtFileExplorerShellexEqual {
    <# .SYNOPSIS
    Compare current typed registry key trees and PerceivedType/PreviewHandlers/KindMap values (including parent key existence) against a captured baseline; returns mismatches.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Snapshot)
    if ($Snapshot.Schema -cne 'PtFeaRegistrySnapshot.v2') {
        throw 'Test-PtFileExplorerShellexEqual requires a PtFeaRegistrySnapshot.v2 baseline.'
    }
    $mismatches = @()
    foreach ($entry in @($Snapshot.Keys)) {
        $curTree = Get-PtRegistryKeyTreeSnapshot -Hive $entry.Hive -SubKeyPath $entry.SubKeyPath
        $mismatches += @(Compare-PtRegistryKeyTreeSnapshot -Label "$($entry.Hive)\$($entry.SubKeyPath)" -Expected $entry.Tree -Actual $curTree)
    }
    $checkedParents = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in @($Snapshot.Values)) {
        $curVal = Get-PtSingleRegistryValueSnapshot -Hive $entry.Hive -SubKeyPath $entry.SubKeyPath -ValueName $entry.ValueName
        $pLbl = "$($entry.Hive)\$($entry.SubKeyPath)"
        if ($checkedParents.Add($pLbl) -and ([bool]$entry.State.KeyExists -ne [bool]$curVal.KeyExists)) {
            $mismatches += "${pLbl}: expected KeyExists=$($entry.State.KeyExists), actual KeyExists=$($curVal.KeyExists)"
        }
        $lbl = "${pLbl}\$($entry.ValueName)"
        if ($entry.State.ValueExists -ne $curVal.ValueExists) {
            $mismatches += "${lbl}: expected ValueExists=$($entry.State.ValueExists), actual ValueExists=$($curVal.ValueExists)"
        } elseif ($entry.State.ValueExists -and -not (Test-PtTypedRegistryValueEqual -Left $entry.State.Value -Right $curVal.Value)) {
            $mismatches += "${lbl}: value kind/data mismatch"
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
    $WindowIdentity
}

function Set-PtExplorerWindowPhysicalBounds {
    <# .SYNOPSIS
    Position and resize an owned Explorer window in physical pixels so Preview Pane and XL thumbnails are unclipped.
    #>
    [CmdletBinding()]
    param(
        $WindowIdentity,
        [long]$Hwnd = 0,
        [int]$X = 80,
        [int]$Y = 60,
        [int]$Width = 1600,
        [int]$Height = 950
    )
    Initialize-PtFileExplorerAddonsNative
    $id = Assert-PtOwnedExplorerWindowIdentity -WindowIdentity $WindowIdentity -Hwnd $Hwnd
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
