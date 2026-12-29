#requires -Version 7.2
<#
.SYNOPSIS
Window Hopper (AltWindowCycle) verification helpers: DPI-aware dual-image WinForms fixtures,
overlay HWND/style/layout/pixel observers, and Settings page navigation.
.NOTES
Observations and mechanical setup only; never assigns PASS/FAIL verdicts, edits product settings
JSON, or terminates unowned processes. Defers Add-Type and assembly loads until invoked.
#>

function Initialize-PtWindowHopperNative {
    if (-not ('PtWindowHopperNative' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PtWindowHopperNative {
    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;
    public const uint WS_DISABLED = 0x08000000u;
    public const uint WS_EX_TOPMOST = 0x00000008u;
    public const uint WS_EX_TOOLWINDOW = 0x00000080u;
    public const uint WS_EX_LAYERED = 0x00080000u;
    public const uint WS_EX_NOACTIVATE = 0x08000000u;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfoW(IntPtr hMon, ref MONITORINFO mi);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr hMon, int dpiType, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    public static bool TryGetMonitorMetrics(long hwnd, out RECT workArea, out uint dpi) {
        IntPtr prev = SetThreadDpiAwarenessContext((IntPtr)(-4));
        try {
            IntPtr mon = MonitorFromWindow(new IntPtr(hwnd), 2u); // MONITOR_DEFAULTTONEAREST
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (mon == IntPtr.Zero || !GetMonitorInfoW(mon, ref mi)) {
                workArea = new RECT();
                dpi = 96;
                return false;
            }
            workArea = mi.rcWork;
            uint dx = 96, dy = 96;
            if (GetDpiForMonitor(mon, 0, out dx, out dy) == 0 && dx > 0) dpi = dx;
            else dpi = 96;
            return true;
        } finally {
            if (prev != IntPtr.Zero) SetThreadDpiAwarenessContext(prev);
        }
    }

    public static bool TryGetPhysicalRect(long hwnd, out RECT rect) {
        IntPtr prev = SetThreadDpiAwarenessContext((IntPtr)(-4));
        try { return GetWindowRect(new IntPtr(hwnd), out rect); }
        finally { if (prev != IntPtr.Zero) SetThreadDpiAwarenessContext(prev); }
    }
}
'@
    }
}

function New-PtWindowHopperFixtureBinaries {
    <#
    .SYNOPSIS
    Compile two distinct DPI-aware WinForms fixture executables (WhAppA.exe and WhAppB.exe)
    into a caller-owned directory for same-image vs different-image cycling verification.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$OutputDirectory)
    if (-not (Test-Path -LiteralPath $OutputDirectory)) {
        New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    }
    $dir = (Get-Item -LiteralPath $OutputDirectory -ErrorAction Stop).FullName
    $csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path -LiteralPath $csc)) {
        throw "Required .NET Framework C# compiler not found: $csc"
    }
    $source = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
internal static class Program {
    [DllImport("user32.dll")] static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);
    [STAThread]
    static void Main(string[] args) {
        try { SetProcessDpiAwarenessContext((IntPtr)(-4)); } catch {}
        string title = "WH-Fixture";
        string hex = "#B41E46";
        int x = 160, y = 140, w = 720, h = 420, extra = 0;
        for (int i = 0; i < args.Length - 1; i++) {
            if (args[i] == "--title") title = args[++i];
            else if (args[i] == "--color") hex = args[++i];
            else if (args[i] == "--x") x = int.Parse(args[++i]);
            else if (args[i] == "--y") y = int.Parse(args[++i]);
            else if (args[i] == "--w") w = int.Parse(args[++i]);
            else if (args[i] == "--h") h = int.Parse(args[++i]);
            else if (args[i] == "--extra") extra = int.Parse(args[++i]);
        }
        Application.EnableVisualStyles();
        var main = MakeForm(title, hex, x, y, w, h);
        var extras = new List<Form>();
        main.Shown += (s, e) => {
            for (int k = 1; k <= extra; k++) {
                var f = MakeForm(title + "-P" + (k + 1), hex, x + ((k % 8) * 24), y + ((k / 8) * 24), w, h);
                extras.Add(f);
                f.Show();
            }
            main.Activate();
        };
        main.FormClosed += (s, e) => {
            foreach (var f in extras) { if (!f.IsDisposed) f.Close(); }
        };
        Application.Run(main);
    }
    static Form MakeForm(string title, string hex, int x, int y, int w, int h) {
        return new Form {
            Text = title,
            BackColor = ColorTranslator.FromHtml(hex),
            StartPosition = FormStartPosition.Manual,
            Location = new Point(x, y),
            ClientSize = new Size(w, h),
            AutoScaleMode = AutoScaleMode.None,
            ShowInTaskbar = true
        };
    }
}
'@
    $csPath = Join-Path $dir 'WhFixture.cs'
    [IO.File]::WriteAllText($csPath, $source, [Text.UTF8Encoding]::new($false))
    $appA = Join-Path $dir 'WhAppA.exe'
    $appB = Join-Path $dir 'WhAppB.exe'
    $out = & $csc /nologo /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$appA" $csPath 2>&1
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $appA)) {
        throw "Failed to compile Window Hopper fixture executable: $($out -join ' ')"
    }
    Copy-Item -LiteralPath $appA -Destination $appB -Force
    [pscustomobject]@{
        Directory = $dir
        AppA      = $appA
        AppB      = $appB
        Source    = $csPath
    }
}

function Select-PtWindowHopperSettingsPage {
    <#
    .SYNOPSIS
    Restore a minimized borrowed Settings window if needed and select AltWindowCycleNavItem
    under WindowingAndLayoutsNavItem.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [ValidateRange(1,60)][int]$TimeoutSeconds = 10
    )
    Initialize-PtWindowHopperNative
    Initialize-PtUiAutomation
    if ([PtWindowHopperNative]::IsIconic([IntPtr]$Hwnd)) {
        [void][PtWindowHopperNative]::ShowWindow([IntPtr]$Hwnd, 9)
    }
    [void](Wait-PtCondition -Description "Settings HWND $Hwnd visible and not minimized" -TimeoutSeconds $TimeoutSeconds -PollMilliseconds 100 -Probe {
        $w = Get-PtNativeWindow -Hwnd $Hwnd
        $w -and $w.Visible -and -not $w.Minimized
    })
    $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$Hwnd)
    $navCond = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'AltWindowCycleNavItem')
    $nav = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $navCond)
    if (-not $nav) {
        $grpCond = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'WindowingAndLayoutsNavItem')
        $grp = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $grpCond)
        if (-not $grp) { throw 'WindowingAndLayoutsNavItem was not found in Settings.' }
        $grp.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        [void](Wait-PtCondition -Description 'AltWindowCycleNavItem appeared after expanding WindowingAndLayoutsNavItem' -TimeoutSeconds $TimeoutSeconds -PollMilliseconds 100 -Probe {
            $null -ne $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $navCond)
        })
        $nav = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $navCond)
    }
    $nav.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    [void](Wait-PtCondition -Description 'Settings selected AltWindowCycleNavItem' -TimeoutSeconds $TimeoutSeconds -PollMilliseconds 120 -Probe {
        (Read-PtSettingsUiState -Hwnd $Hwnd).PageAutomationId -ceq 'AltWindowCycleNavItem'
    })
    Read-PtSettingsUiState -Hwnd $Hwnd
}

function Get-PtWindowHopperOverlayState {
    <#
    .SYNOPSIS
    Read-only snapshot of Runner-hosted AltWindowCycleOverlay and AltWindowCycleThumbHost HWNDs,
    visibility, bounds, and Win32 window styles.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][int]$RunnerPid)
    Initialize-PtWindowHopperNative
    $overlays = @(Get-PtNativeWindow -ProcessId $RunnerPid -ClassName 'AltWindowCycleOverlay')
    $hosts = @(Get-PtNativeWindow -ProcessId $RunnerPid -ClassName 'AltWindowCycleThumbHost')
    $ovStyle = $null; $thStyle = $null; $ovRect = $null
    if ($overlays.Count -eq 1) {
        $h = [IntPtr][long]$overlays[0].Hwnd
        $s = [uint32]([PtWindowHopperNative]::GetWindowLongPtr($h, [PtWindowHopperNative]::GWL_STYLE).ToInt64() -band 0xFFFFFFFFL)
        $e = [uint32]([PtWindowHopperNative]::GetWindowLongPtr($h, [PtWindowHopperNative]::GWL_EXSTYLE).ToInt64() -band 0xFFFFFFFFL)
        $r = New-Object PtWindowHopperNative+RECT
        if ([PtWindowHopperNative]::TryGetPhysicalRect([long]$overlays[0].Hwnd, [ref]$r)) {
            $ovRect = [pscustomobject]@{ Left = $r.Left; Top = $r.Top; Right = $r.Right; Bottom = $r.Bottom; Width = ($r.Right - $r.Left); Height = ($r.Bottom - $r.Top) }
        }
        $ovStyle = [pscustomobject]@{
            StyleHex = ('0x{0:X8}' -f $s); ExStyleHex = ('0x{0:X8}' -f $e)
            HasWsExNoActivate = (($e -band [PtWindowHopperNative]::WS_EX_NOACTIVATE) -ne 0)
            HasWsExLayered    = (($e -band [PtWindowHopperNative]::WS_EX_LAYERED) -ne 0)
            HasWsExToolWindow = (($e -band [PtWindowHopperNative]::WS_EX_TOOLWINDOW) -ne 0)
            HasWsExTopmost    = (($e -band [PtWindowHopperNative]::WS_EX_TOPMOST) -ne 0)
        }
    }
    if ($hosts.Count -eq 1) {
        $h = [IntPtr][long]$hosts[0].Hwnd
        $s = [uint32]([PtWindowHopperNative]::GetWindowLongPtr($h, [PtWindowHopperNative]::GWL_STYLE).ToInt64() -band 0xFFFFFFFFL)
        $e = [uint32]([PtWindowHopperNative]::GetWindowLongPtr($h, [PtWindowHopperNative]::GWL_EXSTYLE).ToInt64() -band 0xFFFFFFFFL)
        $thStyle = [pscustomobject]@{
            StyleHex = ('0x{0:X8}' -f $s); ExStyleHex = ('0x{0:X8}' -f $e)
            HasWsDisabled     = (($s -band [PtWindowHopperNative]::WS_DISABLED) -ne 0)
            HasWsExNoActivate = (($e -band [PtWindowHopperNative]::WS_EX_NOACTIVATE) -ne 0)
            HasWsExToolWindow = (($e -band [PtWindowHopperNative]::WS_EX_TOOLWINDOW) -ne 0)
            HasWsExTopmost    = (($e -band [PtWindowHopperNative]::WS_EX_TOPMOST) -ne 0)
        }
    }
    [pscustomobject]@{
        OverlayCount   = $overlays.Count
        OverlayVisible = ($overlays.Count -eq 1 -and [bool]$overlays[0].Visible)
        OverlayHwnd    = if ($overlays.Count -eq 1) { [long]$overlays[0].Hwnd } else { 0L }
        OverlayBounds  = $ovRect
        OverlayStyle   = $ovStyle
        ThumbHostCount = $hosts.Count
        ThumbHostVisible = ($hosts.Count -eq 1 -and [bool]$hosts[0].Visible)
        ThumbHostHwnd  = if ($hosts.Count -eq 1) { [long]$hosts[0].Hwnd } else { 0L }
        ThumbHostStyle = $thStyle
    }
}

function Wait-PtWindowHopperOverlay {
    <#
    .SYNOPSIS
    Bounded poll for AltWindowCycleOverlay visibility (or non-visibility); returns Matched + last state
    without throwing on negative-check timeout.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][int]$RunnerPid,
        [Parameter(Mandatory)][bool]$Visible,
        [ValidateRange(0.2,30)][double]$TimeoutSeconds = 5,
        [ValidateRange(20,500)][int]$PollMilliseconds = 50
    )
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $last = $null
    do {
        $last = Get-PtWindowHopperOverlayState -RunnerPid $RunnerPid
        $hit = if ($Visible) { $last.OverlayVisible } else { -not $last.OverlayVisible }
        if ($hit) { return [pscustomobject]@{ Matched = $true; State = $last } }
        Start-Sleep -Milliseconds $PollMilliseconds
    } while ([DateTime]::UtcNow -lt $deadline)
    [pscustomobject]@{ Matched = $false; State = $last }
}

function Get-PtWindowHopperOverlayLayout {
    <#
    .SYNOPSIS
    Mirror AltWindowCycleLogic::ComputeOverlayLayout from an anchor HWND's monitor work area and effective DPI.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$AnchorHwnd,
        [Parameter(Mandatory)][ValidateRange(1,200)][int]$WindowCount,
        [int]$MaxColumns = 6
    )
    Initialize-PtWindowHopperNative
    $work = New-Object PtWindowHopperNative+RECT
    [uint32]$dpi = 96
    if (-not [PtWindowHopperNative]::TryGetMonitorMetrics($AnchorHwnd, [ref]$work, [ref]$dpi)) {
        throw "Could not query monitor metrics for anchor HWND $AnchorHwnd."
    }
    $scale = [double]$dpi / 96.0
    $sc = { param($v) [int][Math]::Floor($v * $scale + 0.5) }
    $pad = & $sc 32; $gap = & $sc 26; $tileW = & $sc 300
    $headerH = & $sc 44; $previewH = & $sc 158; $inner = & $sc 8
    $tileH = $headerH + $inner + $previewH + $inner
    $workW = $work.Right - $work.Left; $workH = $work.Bottom - $work.Top
    $colsFromWork = [Math]::Max(1, [int][Math]::Floor(($workW - 2 * $pad + $gap) / ($tileW + $gap)))
    $cols = [Math]::Max(1, [Math]::Min($WindowCount, [Math]::Min($MaxColumns, $colsFromWork)))
    $totalRows = [int][Math]::Floor(($WindowCount + $cols - 1) / $cols)
    $rowsFromWork = [Math]::Max(1, [int][Math]::Floor(($workH - 2 * $pad + $gap) / ($tileH + $gap)))
    $rows = [Math]::Min($totalRows, $rowsFromWork)
    $pageSize = [Math]::Min($WindowCount, $cols * $rows)
    $panelW = 2 * $pad + $cols * $tileW + ($cols - 1) * $gap
    $panelH = 2 * $pad + $rows * $tileH + [Math]::Max(0, $rows - 1) * $gap
    $panelX = [Math]::Max($work.Left, $work.Left + [int][Math]::Floor(($workW - $panelW) / 2))
    $panelY = [Math]::Max($work.Top, $work.Top + [int][Math]::Floor(($workH - $panelH) / 2))
    $pageCount = if ($pageSize -gt 0) { [int][Math]::Floor(($WindowCount + $pageSize - 1) / $pageSize) } else { 0 }
    [pscustomobject]@{
        Dpi = $dpi; Scale = $scale
        WorkArea = [pscustomobject]@{ Left = $work.Left; Top = $work.Top; Right = $work.Right; Bottom = $work.Bottom }
        Pad = $pad; Gap = $gap; TileW = $tileW; TileH = $tileH; HeaderH = $headerH
        Cols = $cols; Rows = $rows; PageSize = $pageSize; PageCount = $pageCount
        PanelX = $panelX; PanelY = $panelY; PanelW = $panelW; PanelH = $panelH
    }
}

function Get-PtWindowHopperOverlayPixels {
    <#
    .SYNOPSIS
    Capture the visible AltWindowCycleOverlay bounding rectangle, optionally save a PNG,
    sample inset interior pixels for target RGB colors, inspect per-tile focus-ring accent
    pixels, and inspect bottom-margin footer uniformity (opaque bar vs translucent text).
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$OverlayHwnd,
        [object[]]$RgbTargets = @(),
        [int]$Tolerance = 10,
        [int]$InsetPixels = 16,
        [string]$SavePath = '',
        $Layout = $null
    )
    Initialize-PtWindowHopperNative
    Add-Type -AssemblyName System.Drawing
    $r = New-Object PtWindowHopperNative+RECT
    if (-not [PtWindowHopperNative]::TryGetPhysicalRect($OverlayHwnd, [ref]$r)) {
        throw "GetWindowRect failed for overlay HWND $OverlayHwnd."
    }
    $w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
    if ($w -le 0 -or $h -le 0) { throw "Empty overlay bounds for HWND $OverlayHwnd." }

    # Read Windows accent color from HKCU\Software\Microsoft\Windows\DWM\AccentColor (ABGR)
    $accentRgb = @(0, 120, 215)
    try {
        $regVal = (Get-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\DWM' -Name 'AccentColor' -ErrorAction Stop).AccentColor
        $u = [uint32]($regVal -band 0xFFFFFFFFL)
        $accentRgb = @([int]($u -band 0xFF), [int](($u -shr 8) -band 0xFF), [int](($u -shr 16) -band 0xFF))
    } catch {}

    $bmp = [System.Drawing.Bitmap]::new($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try { $g.CopyFromScreen($r.Left, $r.Top, 0, 0, [System.Drawing.Size]::new($w, $h)) }
        finally { $g.Dispose() }
        if ($SavePath) { $bmp.Save($SavePath, [System.Drawing.Imaging.ImageFormat]::Png) }

        $counts = New-Object int[] $RgbTargets.Count
        $xStart = [Math]::Min($InsetPixels, [int]($w / 4))
        $yStart = [Math]::Min($InsetPixels, [int]($h / 4))
        $xEnd = [Math]::Max($xStart + 1, $w - $xStart)
        $yEnd = [Math]::Max($yStart + 1, $h - $yStart)
        for ($y = $yStart; $y -lt $yEnd; $y += 5) {
            for ($x = $xStart; $x -lt $xEnd; $x += 5) {
                $p = $bmp.GetPixel($x, $y)
                for ($i = 0; $i -lt $RgbTargets.Count; $i++) {
                    $t = $RgbTargets[$i]
                    if ([Math]::Abs([int]$p.R - [int]$t[0]) -le $Tolerance -and
                        [Math]::Abs([int]$p.G - [int]$t[1]) -le $Tolerance -and
                        [Math]::Abs([int]$p.B - [int]$t[2]) -le $Tolerance) {
                        $counts[$i]++
                    }
                }
            }
        }

        # Optional per-tile focus-ring accent count around each visible tile border
        $tileAccentCounts = @()
        $footerStats = $null
        if ($Layout) {
            $slots = [Math]::Min($Layout.PageSize, $Layout.Cols * $Layout.Rows)
            $gPad = [int][Math]::Floor(10 * $Layout.Scale + 0.5)
            for ($slot = 0; $slot -lt $slots; $slot++) {
                $col = $slot % $Layout.Cols; $row = [int][Math]::Floor($slot / $Layout.Cols)
                $tl = $Layout.Pad + $col * ($Layout.TileW + $Layout.Gap)
                $tt = $Layout.Pad + $row * ($Layout.TileH + $Layout.Gap)
                $tr = $tl + $Layout.TileW
                $ringY = [Math]::Max(0, $tt - $gPad)
                $hits = 0
                for ($rx = [Math]::Max(0, $tl); $rx -lt [Math]::Min($w, $tr); $rx += 4) {
                    for ($dy = -3; $dy -le 3; $dy++) {
                        $sy = $ringY + $dy
                        if ($sy -ge 0 -and $sy -lt $h) {
                            $p = $bmp.GetPixel($rx, $sy)
                            if ([Math]::Abs([int]$p.R - $accentRgb[0]) -le 35 -and
                                [Math]::Abs([int]$p.G - $accentRgb[1]) -le 35 -and
                                [Math]::Abs([int]$p.B - $accentRgb[2]) -le 35) {
                                $hits++
                                break
                            }
                        }
                    }
                }
                $tileAccentCounts += $hits
            }
            # Inspect bottom margin (footer region) for translucent background vs solid CardRef(false) RGB(43,43,46) bar
            $fTop = [Math]::Max(0, $h - $Layout.Pad + 4)
            $fBot = [Math]::Max($fTop + 1, $h - 4)
            $brightTextPx = 0; $solidCardBarPx = 0; $totalFooterPx = 0
            $centerLeft = [int]($w * 0.40); $centerRight = [int]($w * 0.60)
            for ($fy = $fTop; $fy -lt $fBot; $fy += 2) {
                for ($fx = $Layout.Pad; $fx -lt ($w - $Layout.Pad); $fx += 4) {
                    $p = $bmp.GetPixel($fx, $fy)
                    $totalFooterPx++
                    if ($fx -ge $centerLeft -and $fx -le $centerRight -and $p.R -ge 150 -and $p.G -ge 150 -and $p.B -ge 150) {
                        $brightTextPx++
                    }
                    # Side margins outside centered text should NOT be exact solid CardRef(false) RGB(43,43,46)
                    if (($fx -lt $centerLeft -or $fx -gt $centerRight) -and
                        [Math]::Abs([int]$p.R - 43) -le 2 -and [Math]::Abs([int]$p.G - 43) -le 2 -and [Math]::Abs([int]$p.B - 46) -le 2) {
                        $solidCardBarPx++
                    }
                }
            }
            $footerStats = [pscustomobject]@{
                TotalSampled     = $totalFooterPx
                BrightTextPixels = $brightTextPx
                SolidCardBarPixels = $solidCardBarPx
                SolidCardBarRatio = if ($totalFooterPx -gt 0) { [Math]::Round($solidCardBarPx / $totalFooterPx, 4) } else { 0.0 }
            }
        }

        [pscustomobject]@{
            Width = $w; Height = $h
            Bounds = [pscustomobject]@{ Left = $r.Left; Top = $r.Top; Right = $r.Right; Bottom = $r.Bottom }
            AccentRgb = $accentRgb
            TargetCounts = @($counts)
            TileAccentCounts = @($tileAccentCounts)
            FooterStats = $footerStats
            SavedPath = $SavePath
        }
    } finally {
        $bmp.Dispose()
    }
}

function Set-PtWindowHopperWindowMinimized {
    <#
    .SYNOPSIS
    Minimize or restore an explicitly owned window HWND and return its resulting IsIconic state.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [Parameter(Mandatory)][bool]$Minimized
    )
    Initialize-PtWindowHopperNative
    $cmd = if ($Minimized) { 6 } else { 9 } # SW_MINIMIZE / SW_RESTORE
    [void][PtWindowHopperNative]::ShowWindow([IntPtr]$Hwnd, $cmd)
    $deadline = [DateTime]::UtcNow.AddSeconds(5)
    do {
        $iconic = [PtWindowHopperNative]::IsIconic([IntPtr]$Hwnd)
        if ($iconic -eq $Minimized) { return $iconic }
        Start-Sleep -Milliseconds 60
    } while ([DateTime]::UtcNow -lt $deadline)
    [PtWindowHopperNative]::IsIconic([IntPtr]$Hwnd)
}

function Test-PtWindowHopperMinimized {
    <#
    .SYNOPSIS
    Read-only Win32 IsIconic query for a window HWND.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][long]$Hwnd)
    Initialize-PtWindowHopperNative
    [PtWindowHopperNative]::IsIconic([IntPtr]$Hwnd)
}
