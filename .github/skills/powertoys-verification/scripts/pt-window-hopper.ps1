#requires -Version 7.2
<#
.SYNOPSIS
Window Hopper (AltWindowCycle) verification helpers: DPI-aware dual-image WinForms fixtures,
overlay HWND/style/layout/pixel observers, and Settings page navigation.
.NOTES
Observations and mechanical setup only; never assigns PASS/FAIL verdicts, edits product settings
JSON, or terminates unowned processes. Defers Add-Type and assembly loads until invoked.
#>

function Initialize-PtWindowHopperDependencies {
    $helperRoot = $PSScriptRoot
    $dependencies = @(
        @{ File = 'pt-file-io.ps1';          Probe = 'Read-PtSharedFileText' }
        @{ File = 'pt-desktop.ps1';          Probe = 'Get-PtNativeWindow' }
        @{ File = 'pt-state-snapshot.ps1';   Probe = 'Get-PtWindowIdentity' }
        @{ File = 'pt-foreground-guard.ps1'; Probe = 'Force-PtForeground' }
        @{ File = 'pt-sendinput-chord.ps1';  Probe = 'Invoke-PtHeldKeys' }
        @{ File = 'pt-uia.ps1';              Probe = 'Resolve-PtUiElement' }
        @{ File = 'pt-settings-session.ps1'; Probe = 'Read-PtSettingsUiState' }
        @{ File = 'pt-session-safety.ps1';   Probe = 'Get-PtActiveResourceSession' }
    )
    foreach ($dep in $dependencies) {
        if (-not (Get-Command $dep.Probe -ErrorAction Ignore)) {
            $depPath = Join-Path $helperRoot $dep.File
            if (-not (Test-Path -LiteralPath $depPath)) { throw "Required shared helper not found: $depPath" }
            . $depPath
        }
    }
}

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
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfoW(IntPtr hMon, ref MONITORINFO mi);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr hMon, int dpiType, out uint dpiX, out uint dpiY);
    [DllImport("dwmapi.dll")] public static extern int DwmGetColorizationColor(out uint pcrColorization, out bool pfOpaqueBlend);

    public static bool TryGetMonitorMetrics(long hwnd, out RECT workArea, out uint dpi) {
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
    }
}
'@
    }
}

function Invoke-PtWindowHopperPerMonitorV2 {
    param([Parameter(Mandatory)][scriptblock]$Action)
    $prev = [PtDesktop]::SetThreadDpiAwarenessContext([IntPtr](-4))
    try { & $Action }
    finally {
        if ($prev -ne [IntPtr]::Zero) { [void][PtDesktop]::SetThreadDpiAwarenessContext($prev) }
    }
}

function Get-PtWindowHopperAccentRgb {
    try {
        $regVal = (Get-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\DWM' -Name 'AccentColor' -ErrorAction Stop).AccentColor
        $u = [uint32]($regVal -band 0xFFFFFFFFL)
        return @([int]($u -band 0xFF), [int](($u -shr 8) -band 0xFF), [int](($u -shr 16) -band 0xFF))
    } catch {}
    [uint32]$argb = 0
    [bool]$opaque = $false
    if ([PtWindowHopperNative]::DwmGetColorizationColor([ref]$argb, [ref]$opaque) -eq 0) {
        return @([int](($argb -shr 16) -band 0xFF), [int](($argb -shr 8) -band 0xFF), [int]($argb -band 0xFF))
    }
    return @(0, 120, 215)
}

function New-PtWindowHopperFixtureBinaries {
    <#
    .SYNOPSIS
    Compile DPI-aware WinForms fixture executables (WhAppA.exe, WhAppB.exe, and WhBackdrop.exe)
    into a caller-owned directory for same-image vs different-image cycling and opaque-backdrop
    capture verification.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$OutputDirectory)
    if (Test-Path -LiteralPath $OutputDirectory) {
        throw "OutputDirectory must be a new, non-existent disposable directory to avoid overwriting existing files: $OutputDirectory"
    }
    $dir = (New-Item -ItemType Directory -Path $OutputDirectory -ErrorAction Stop).FullName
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
        bool borderless = false;
        for (int i = 0; i < args.Length; i++) {
            if (args[i] == "--borderless") { borderless = true; continue; }
            if (i + 1 >= args.Length) break;
            if (args[i] == "--title") title = args[++i];
            else if (args[i] == "--color") hex = args[++i];
            else if (args[i] == "--x") x = int.Parse(args[++i]);
            else if (args[i] == "--y") y = int.Parse(args[++i]);
            else if (args[i] == "--w") w = int.Parse(args[++i]);
            else if (args[i] == "--h") h = int.Parse(args[++i]);
            else if (args[i] == "--extra") extra = int.Parse(args[++i]);
        }
        Application.EnableVisualStyles();
        var main = MakeForm(title, hex, x, y, w, h, borderless);
        var extras = new List<Form>();
        main.Shown += (s, e) => {
            for (int k = 1; k <= extra; k++) {
                var f = MakeForm(title + "-P" + (k + 1), hex, x + ((k % 8) * 24), y + ((k / 8) * 24), w, h, borderless);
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
    static Form MakeForm(string title, string hex, int x, int y, int w, int h, bool borderless) {
        return new Form {
            Text = title,
            BackColor = ColorTranslator.FromHtml(hex),
            FormBorderStyle = borderless ? FormBorderStyle.None : FormBorderStyle.Sizable,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(x, y),
            ClientSize = new Size(w, h),
            AutoScaleMode = AutoScaleMode.None,
            ShowInTaskbar = !borderless
        };
    }
}
'@
    $csPath = Join-Path $dir 'WhFixture.cs'
    [IO.File]::WriteAllText($csPath, $source, [Text.UTF8Encoding]::new($false))
    $appA = Join-Path $dir 'WhAppA.exe'
    $appB = Join-Path $dir 'WhAppB.exe'
    $backdrop = Join-Path $dir 'WhBackdrop.exe'
    $out = & $csc /nologo /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$appA" $csPath 2>&1
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $appA)) {
        throw "Failed to compile Window Hopper fixture executable: $($out -join ' ')"
    }
    Copy-Item -LiteralPath $appA -Destination $appB -ErrorAction Stop
    Copy-Item -LiteralPath $appA -Destination $backdrop -ErrorAction Stop
    [pscustomobject]@{
        Directory = $dir
        AppA      = $appA
        AppB      = $appB
        Backdrop  = $backdrop
        Source    = $csPath
    }
}

function Select-PtWindowHopperSettingsPage {
    <#
    .SYNOPSIS
    Validate the recorded Settings window identity, restore it if minimized, and select
    AltWindowCycleNavItem under WindowingAndLayoutsNavItem using unique ListItem resolution.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$SettingsTarget,
        [ValidateRange(1,60)][int]$TimeoutSeconds = 10
    )
    . Initialize-PtWindowHopperDependencies
    Initialize-PtWindowHopperNative
    Initialize-PtUiAutomation
    Assert-PtWindowIdentity -Identity $SettingsTarget
    $hwnd = [long]$SettingsTarget.hwnd
    if ([PtDesktop]::IsIconic([IntPtr]$hwnd)) {
        Assert-PtWindowIdentity -Identity $SettingsTarget
        [void][PtDesktop]::ShowWindow([IntPtr]$hwnd, 9)
    }
    [void](Wait-PtCondition -Description "Settings HWND $hwnd visible and not minimized" -TimeoutSeconds $TimeoutSeconds -PollMilliseconds 100 -Probe {
        Assert-PtWindowIdentity -Identity $SettingsTarget
        $w = Get-PtNativeWindow -Hwnd $hwnd
        $w -and $w.Visible -and -not $w.Minimized
    })
    $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$hwnd)
    $navCond = [Windows.Automation.AndCondition]::new(
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'AltWindowCycleNavItem'),
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)
    )
    if ($null -eq $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $navCond)) {
        $grp = Resolve-PtUiElement -Hwnd $hwnd -AutomationId 'WindowingAndLayoutsNavItem' -ControlType ListItem
        $grp.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        [void](Wait-PtCondition -Description 'AltWindowCycleNavItem appeared after expanding WindowingAndLayoutsNavItem' -TimeoutSeconds $TimeoutSeconds -PollMilliseconds 100 -Probe {
            $null -ne $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $navCond)
        })
    }
    $nav = Resolve-PtUiElement -Hwnd $hwnd -AutomationId 'AltWindowCycleNavItem' -ControlType ListItem
    $nav.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    [void](Wait-PtCondition -Description 'Settings selected AltWindowCycleNavItem' -TimeoutSeconds $TimeoutSeconds -PollMilliseconds 120 -Probe {
        (Read-PtSettingsUiState -Hwnd $hwnd).PageAutomationId -ceq 'AltWindowCycleNavItem'
    })
    Read-PtSettingsUiState -Hwnd $hwnd
}

function Test-PtWindowHopperOobeSurface {
    param([Parameter(Mandatory)][long]$Hwnd)
    Initialize-PtUiAutomation
    $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$Hwnd)
    if (-not $root) { return $false }
    $cond = [Windows.Automation.AndCondition]::new(
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'AltWindowCycleOobeNavItem'),
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)
    )
    $matches = $root.FindAll([Windows.Automation.TreeScope]::Descendants, $cond)
    ($null -ne $matches -and $matches.Count -eq 1)
}

function Open-PtWindowHopperOobeWindow {
    <#
    .SYNOPSIS
    Open or detect the secondary Welcome to PowerToys (OOBE) window from Settings using its
    locale-independent AutomationId (AltWindowCycleOobeNavItem). Persists pending activation
    and candidate window identities on failure, preserves pre-existing OOBE windows as Borrowed,
    and registers a newly created OOBE window with CloseScope='Window'.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][Alias('SettingsIdentity')]$SettingsTarget,
        [ValidateRange(1,60)][int]$TimeoutSeconds = 10
    )
    . Initialize-PtWindowHopperDependencies
    Initialize-PtWindowHopperNative
    Assert-PtWindowIdentity -Identity $SettingsTarget
    $session = Get-PtActiveResourceSession
    if (-not $session) { throw 'Opening OOBE requires an active resource session.' }
    Assert-PtResourceSession $session

    $settingsHwnd = [long]$SettingsTarget.hwnd
    $preWindows = @(Get-PtNativeWindow -ProcessId $SettingsTarget.processId | Where-Object { $_.ClassName -eq 'WinUIDesktopWin32WindowClass' })
    $existingOobe = @($preWindows | Where-Object {
        [long]$_.Hwnd -ne $settingsHwnd -and (Test-PtWindowHopperOobeSurface -Hwnd ([long]$_.Hwnd))
    })
    if ($existingOobe.Count -gt 1) {
        throw "Ambiguous pre-existing OOBE windows ($($existingOobe.Count)) under PowerToys.Settings PID $($SettingsTarget.processId)."
    }
    if ($existingOobe.Count -eq 1) {
        $borrowedId = Get-PtWindowIdentity -Hwnd $existingOobe[0].Hwnd
        Register-PtBorrowedWindow -Identity $borrowedId | Out-Null
        return [pscustomobject]@{
            Ownership   = 'Borrowed'
            Identity    = $borrowedId
            ReceiptPath = ''
            Note        = 'A Welcome (OOBE) window was already open; registered as borrowed so Runner restarts guard it and cleanup never closes it.'
        }
    }

    $preHwnds = @($preWindows | ForEach-Object { [long]$_.Hwnd })
    $receiptDir = Split-Path -Path $session.Path -Parent
    $receiptPath = Join-Path $receiptDir ("oobe-activation-{0}.json" -f ([Guid]::NewGuid().ToString('N')))
    $receipt = [ordered]@{
        Schema             = 'PtWhOobeActivation.v1'
        SettingsTarget     = $SettingsTarget
        PreWindowHwnds     = @($preHwnds)
        State              = 'Pending'
        ObservedCandidates = @()
        ResolvedIdentity   = $null
        Error              = ''
    }

    Assert-PtWindowIdentity -Identity $SettingsTarget
    if (-not (Force-PtForeground -Hwnd $settingsHwnd)) {
        throw "Could not bring Settings HWND $settingsHwnd to foreground before clicking OOBENavItem."
    }
    Start-Sleep -Milliseconds 120
    Assert-PtWindowIdentity -Identity $SettingsTarget
    Assert-PtForegroundOrAbort -Hwnd $settingsHwnd

    Write-PtAtomicText -Path $receiptPath -Content (ConvertTo-Json -InputObject $receipt -Depth 12) -Create
    try {
        [void](Invoke-PtWinApp -Arguments @('click', 'OOBENavItem', '-w', "$settingsHwnd"))
        $script:newOobeHwnd = 0L
        [void](Wait-PtCondition -Description 'Unique newly created Welcome (OOBE) HWND with AltWindowCycleOobeNavItem' -TimeoutSeconds $TimeoutSeconds -PollMilliseconds 150 -Probe {
            $candidates = @(Get-PtNativeWindow -ProcessId $SettingsTarget.processId -Visible | Where-Object {
                $_.ClassName -eq 'WinUIDesktopWin32WindowClass' -and ([long]$_.Hwnd -notin $preHwnds)
            })
            $matched = @($candidates | Where-Object { Test-PtWindowHopperOobeSurface -Hwnd ([long]$_.Hwnd) })
            if ($matched.Count -gt 1) { throw "Ambiguous newly created OOBE windows ($($matched.Count))." }
            if ($matched.Count -eq 1) { $script:newOobeHwnd = [long]$matched[0].Hwnd; return $true }
            $false
        })
        $oobeId = Get-PtWindowIdentity -Hwnd $script:newOobeHwnd
        Register-PtOwnedWindowRecord $session $oobeId 'Case' "oobe-click:$settingsHwnd" 'Window' | Out-Null
        $receipt.State = 'Resolved'
        $receipt.ResolvedIdentity = $oobeId
        Write-PtAtomicText -Path $receiptPath -Content (ConvertTo-Json -InputObject $receipt -Depth 12)
        [pscustomobject]@{
            Ownership   = 'Owned'
            Identity    = $oobeId
            ReceiptPath = $receiptPath
            Note        = 'Newly created Welcome window registered with window-scoped ownership; close via Close-PtTrackedWindow.'
        }
    } catch {
        $err = $_
        $candidates = @()
        try {
            $candidates = @(Get-PtNativeWindow -ProcessId $SettingsTarget.processId | Where-Object {
                $_.ClassName -eq 'WinUIDesktopWin32WindowClass' -and ([long]$_.Hwnd -notin $preHwnds)
            } | ForEach-Object { Get-PtWindowIdentity -Hwnd $_.Hwnd })
        } catch {}
        $receipt.State = 'Failed'
        $receipt.ObservedCandidates = @($candidates)
        $receipt.Error = $err.Exception.Message
        Write-PtAtomicText -Path $receiptPath -Content (ConvertTo-Json -InputObject $receipt -Depth 12)
        $err.Exception.Data['OobeActivationReceipt'] = $receiptPath
        throw
    }
}

function Get-PtWindowHopperOverlayState {
    <#
    .SYNOPSIS
    Read-only snapshot of Runner-hosted AltWindowCycleOverlay and AltWindowCycleThumbHost HWNDs,
    visibility (true when any matching window is visible), physical bounds, and Win32 styles.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][int]$RunnerPid)
    . Initialize-PtWindowHopperDependencies
    Initialize-PtWindowHopperNative
    $overlays = @(Invoke-PtWindowHopperPerMonitorV2 { Get-PtNativeWindow -ProcessId $RunnerPid -ClassName 'AltWindowCycleOverlay' })
    $hosts = @(Invoke-PtWindowHopperPerMonitorV2 { Get-PtNativeWindow -ProcessId $RunnerPid -ClassName 'AltWindowCycleThumbHost' })
    $ovStyle = $null; $thStyle = $null; $ovRect = $null
    if ($overlays.Count -eq 1) {
        $h = [IntPtr][long]$overlays[0].Hwnd
        $s = [uint32]([PtWindowHopperNative]::GetWindowLongPtr($h, [PtWindowHopperNative]::GWL_STYLE).ToInt64() -band 0xFFFFFFFFL)
        $e = [uint32]([PtWindowHopperNative]::GetWindowLongPtr($h, [PtWindowHopperNative]::GWL_EXSTYLE).ToInt64() -band 0xFFFFFFFFL)
        $r = $overlays[0].Rect
        $ovRect = [pscustomobject]@{ Left = $r.Left; Top = $r.Top; Right = $r.Right; Bottom = $r.Bottom; Width = ($r.Right - $r.Left); Height = ($r.Bottom - $r.Top) }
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
        OverlayCount     = $overlays.Count
        OverlayVisible   = (@($overlays | Where-Object Visible).Count -gt 0)
        OverlayHwnd      = if ($overlays.Count -eq 1) { [long]$overlays[0].Hwnd } else { 0L }
        OverlayBounds    = $ovRect
        OverlayStyle     = $ovStyle
        ThumbHostCount   = $hosts.Count
        ThumbHostVisible = (@($hosts | Where-Object Visible).Count -gt 0)
        ThumbHostHwnd    = if ($hosts.Count -eq 1) { [long]$hosts[0].Hwnd } else { 0L }
        ThumbHostStyle   = $thStyle
    }
}

function Wait-PtWindowHopperOverlay {
    <#
    .SYNOPSIS
    Bounded poll for AltWindowCycleOverlay visibility. Positive waits require a single visible
    overlay; negative waits require zero visible overlays across all matching HWNDs.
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
        $hit = if ($Visible) { ($last.OverlayCount -eq 1 -and $last.OverlayVisible) } else { (-not $last.OverlayVisible) }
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
    . Initialize-PtWindowHopperDependencies
    Initialize-PtWindowHopperNative
    $metrics = Invoke-PtWindowHopperPerMonitorV2 {
        $wRect = New-Object PtWindowHopperNative+RECT
        [uint32]$dVal = 96
        if (-not [PtWindowHopperNative]::TryGetMonitorMetrics($AnchorHwnd, [ref]$wRect, [ref]$dVal)) {
            throw "Could not query monitor metrics for anchor HWND $AnchorHwnd."
        }
        [pscustomobject]@{ Work = $wRect; Dpi = $dVal }
    }
    $work = $metrics.Work; $dpi = $metrics.Dpi
    $scale = [double]$dpi / 96.0
    $sc = { param($v) [int][Math]::Floor($v * $scale + 0.5) }
    $pad = & $sc 32; $gap = & $sc 26; $tileW = & $sc 300
    $headerH = & $sc 44; $previewH = & $sc 158; $inner = & $sc 8
    $tileH = $headerH + $inner + $previewH + $inner
    $workW = $work.Right - $work.Left; $workH = $work.Bottom - $work.Top
    $colsFromWork = [Math]::Max(1, [int][Math]::Floor(($workW - 2 * $pad + $gap) / ($tileW + $gap)))
    $maxColsOnMonitor = [Math]::Max(1, [Math]::Min($MaxColumns, $colsFromWork))
    $cols = [Math]::Max(1, [Math]::Min($WindowCount, $maxColsOnMonitor))
    $totalRows = [int][Math]::Floor(($WindowCount + $cols - 1) / $cols)
    $rowsFromWork = [Math]::Max(1, [int][Math]::Floor(($workH - 2 * $pad + $gap) / ($tileH + $gap)))
    $rows = [Math]::Min($totalRows, $rowsFromWork)
    $maxSinglePageCapacity = $maxColsOnMonitor * $rowsFromWork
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
        MaxSinglePageCapacity = $maxSinglePageCapacity
        PanelX = $panelX; PanelY = $panelY; PanelW = $panelW; PanelH = $panelH
    }
}

function Get-PtWindowHopperOwnedPreviewSources {
    param(
        [Parameter(Mandatory)]$Session,
        [Parameter(Mandatory)]$AnchorIdentity
    )
    Assert-PtWindowIdentity -Identity $AnchorIdentity
    $anchorRec = @($Session.Windows | Where-Object { $_.Ownership -eq 'Owned' -and -not $_.Closed -and $_.Identity.hwnd -eq $AnchorIdentity.hwnd })
    if ($anchorRec.Count -ne 1 -or (ConvertTo-Json $anchorRec[0].Identity -Compress) -cne (ConvertTo-Json $AnchorIdentity -Compress)) {
        throw "AnchorIdentity HWND $($AnchorIdentity.hwnd) must match an active owned window record in the current resource session."
    }
    $anchorProc = Get-PtResourceProcessIdentity -ProcessId ([int]$AnchorIdentity.processId)
    if (-not $anchorProc -or [string]::IsNullOrWhiteSpace($anchorProc.path)) {
        throw "Could not resolve executable image path for AnchorIdentity PID $($AnchorIdentity.processId)."
    }
    $sameImagePids = @(Get-PtResourceProcessCandidates -FilePath $anchorProc.path | ForEach-Object { [int]$_.processId })
    $previewSources = [Collections.Generic.List[object]]::new()
    foreach ($win in @(Get-PtNativeWindow -Visible)) {
        if ($sameImagePids -contains [int]$win.ProcessId -and -not (Test-PtWindowCloaked $win.Hwnd)) {
            $ownedSrc = @($Session.Windows | Where-Object { $_.Ownership -eq 'Owned' -and -not $_.Closed -and $_.Identity.hwnd -eq $win.Hwnd })
            if ($ownedSrc.Count -ne 1) {
                throw "Rejected unowned same-image preview source HWND $($win.Hwnd) (PID $($win.ProcessId), image '$($anchorProc.path)')."
            }
            Assert-PtWindowIdentity -Identity $ownedSrc[0].Identity
            $previewSources.Add([pscustomobject]@{ Hwnd = [long]$win.Hwnd; ProcessId = [int]$win.ProcessId })
        }
    }
    [pscustomobject]@{
        ImagePath      = $anchorProc.path
        PreviewSources = @($previewSources)
    }
}

function Invoke-PtWindowHopperOwnedCycle {
    <#
    .SYNOPSIS
    Start a Window Hopper cycle strictly from a verified owned anchor fixture while no overlay
    is already visible, record its owned preview sources in a cycle receipt, invoke the caller's
    Action with that receipt while hold modifiers remain down, and release keys in finally.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][int]$RunnerPid,
        [Parameter(Mandatory)]$AnchorIdentity,
        [Parameter(Mandatory)][uint16[]]$HoldModifiers,
        [Parameter(Mandatory)][uint16]$MainKey,
        [Parameter(Mandatory)][scriptblock]$Action,
        [ValidateRange(0.5,30)][double]$TimeoutSeconds = 5
    )
    . Initialize-PtWindowHopperDependencies
    Initialize-PtWindowHopperNative
    $session = Get-PtActiveResourceSession
    if (-not $session) { throw 'Starting an owned Window Hopper cycle requires an active resource session.' }
    Assert-PtResourceSession $session

    $preOverlay = Get-PtWindowHopperOverlayState -RunnerPid $RunnerPid
    if ($preOverlay.OverlayVisible) {
        throw 'Cannot start an owned cycle while AltWindowCycleOverlay is already visible from another source.'
    }
    $sources = Get-PtWindowHopperOwnedPreviewSources -Session $session -AnchorIdentity $AnchorIdentity
    if ($sources.PreviewSources.Count -lt 2) {
        throw "Owned cycle requires at least 2 owned same-image preview sources for '$($sources.ImagePath)' (found $($sources.PreviewSources.Count))."
    }
    $anchorHwnd = [long]$AnchorIdentity.hwnd
    Assert-PtForegroundOrAbort -Hwnd $anchorHwnd

    # Preserve caller callback under a non-shadowed name and share receipt across child scope.
    $callerObserver = $Action
    $holder = [pscustomobject]@{ Receipt = $null }
    Invoke-PtHeldKeys -Keys $HoldModifiers -Hwnd $anchorHwnd -Action {
        Invoke-PtHeldKeys -Keys @($MainKey) -KeyDownDelayMilliseconds 0 -Action {}
        $shown = Wait-PtWindowHopperOverlay -RunnerPid $RunnerPid -Visible $true -TimeoutSeconds $TimeoutSeconds
        if (-not $shown.Matched) {
            throw "AltWindowCycleOverlay did not appear within $TimeoutSeconds seconds for owned anchor HWND $anchorHwnd."
        }
        $holder.Receipt = [pscustomobject]@{
            Schema         = 'PtWhOwnedCycle.v1'
            RunnerPid      = $RunnerPid
            AnchorIdentity = $AnchorIdentity
            OverlayHwnd    = [long]$shown.State.OverlayHwnd
            ImagePath      = $sources.ImagePath
            PreviewSources = @($sources.PreviewSources)
        }
        & $callerObserver $holder.Receipt
    }
    $holder.Receipt
}

function Assert-PtWindowHopperCaptureScene {
    param(
        [Parameter(Mandatory)]$CycleReceipt,
        [Parameter(Mandatory)]$OpaqueBackgroundIdentity
    )
    . Initialize-PtWindowHopperDependencies
    Initialize-PtWindowHopperNative
    $session = Get-PtActiveResourceSession
    if (-not $session) { throw 'Validated overlay capture requires an active resource session.' }
    Assert-PtResourceSession $session

    if (-not $CycleReceipt -or $CycleReceipt.Schema -cne 'PtWhOwnedCycle.v1' -or [long]$CycleReceipt.OverlayHwnd -le 0) {
        throw 'Validated overlay capture requires a PtWhOwnedCycle.v1 receipt started from an owned anchor via Invoke-PtWindowHopperOwnedCycle.'
    }
    $overlayHwnd = [long]$CycleReceipt.OverlayHwnd
    $anchorIdentity = $CycleReceipt.AnchorIdentity

    foreach ($ownedId in @($anchorIdentity, $OpaqueBackgroundIdentity)) {
        Assert-PtWindowIdentity -Identity $ownedId
        $rec = @($session.Windows | Where-Object { $_.Ownership -eq 'Owned' -and -not $_.Closed -and $_.Identity.hwnd -eq $ownedId.hwnd })
        if ($rec.Count -ne 1 -or (ConvertTo-Json $rec[0].Identity -Compress) -cne (ConvertTo-Json $ownedId -Compress)) {
            throw "Capture identity HWND $($ownedId.hwnd) must match an active owned window record in the current resource session."
        }
    }

    $fg = [PtDesktop]::GetForegroundWindow().ToInt64()
    if ($fg -ne [long]$anchorIdentity.hwnd) {
        throw "Overlay capture requires owned AnchorIdentity HWND $($anchorIdentity.hwnd) to hold foreground (actual=$fg)."
    }
    $currentSources = Get-PtWindowHopperOwnedPreviewSources -Session $session -AnchorIdentity $anchorIdentity
    if ($currentSources.ImagePath -ine $CycleReceipt.ImagePath -or $currentSources.PreviewSources.Count -lt 2) {
        throw 'Owned preview sources no longer match the recorded cycle receipt.'
    }
    $recordedHwnds = @($CycleReceipt.PreviewSources | ForEach-Object { [long]$_.Hwnd } | Sort-Object)
    $currentHwnds = @($currentSources.PreviewSources | ForEach-Object { [long]$_.Hwnd } | Sort-Object)
    if (($recordedHwnds -join ',') -cne ($currentHwnds -join ',')) {
        throw "Preview source set changed since cycle start (recorded=[$($recordedHwnds -join ',')], current=[$($currentHwnds -join ',')])."
    }

    $ov = Invoke-PtWindowHopperPerMonitorV2 { Get-PtNativeWindow -Hwnd $overlayHwnd }
    if (-not $ov -or -not $ov.Visible -or $ov.ClassName -cne 'AltWindowCycleOverlay' -or [int]$ov.ProcessId -ne [int]$CycleReceipt.RunnerPid) {
        throw "Overlay HWND $overlayHwnd is not the recorded visible AltWindowCycleOverlay window."
    }
    $r = $ov.Rect
    $w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
    if ($w -le 0 -or $h -le 0) { throw "Empty overlay bounds for HWND $overlayHwnd." }

    $bgInfo = Get-PtCaptureBackgroundInfo -Identity $OpaqueBackgroundIdentity
    if (-not $bgInfo.Window.Visible -or $bgInfo.Window.Minimized -or
        (Test-PtWindowCloaked $OpaqueBackgroundIdentity.hwnd) -or ($bgInfo.ExtendedStyle -band 0x80020) -ne 0) {
        throw 'Opaque backdrop must be visible, non-minimized, non-layered, and non-transparent.'
    }
    $client = $bgInfo.Client
    if ($client.Left -gt $r.Left -or $client.Top -gt $r.Top -or $client.Right -lt $r.Right -or $client.Bottom -lt $r.Bottom) {
        throw "Owned opaque backdrop client area ($($client.Left),$($client.Top),$($client.Right),$($client.Bottom)) does not cover overlay bounds ($($r.Left),$($r.Top),$($r.Right),$($r.Bottom))."
    }

    $runnerPid = [int]$ov.ProcessId
    $seenOverlay = $false; $seenBg = $false
    $aboveBackdrop = [Collections.Generic.List[object]]::new()
    $visibleWindows = @(Invoke-PtWindowHopperPerMonitorV2 { Get-PtNativeWindow -Visible })
    foreach ($win in $visibleWindows) {
        if (Test-PtWindowCloaked $win.Hwnd) { continue }
        if ([long]$win.Hwnd -eq [long]$OpaqueBackgroundIdentity.hwnd) { $seenBg = $true; break }
        if ($win.Minimized -or $win.Rect.Right -le $r.Left -or $win.Rect.Left -ge $r.Right -or
            $win.Rect.Bottom -le $r.Top -or $win.Rect.Top -ge $r.Bottom) { continue }
        if ([int]$win.ProcessId -eq $runnerPid -and $win.ClassName -cin @('AltWindowCycleOverlay', 'AltWindowCycleThumbHost')) {
            if ([long]$win.Hwnd -eq $overlayHwnd) { $seenOverlay = $true }
            $aboveBackdrop.Add([pscustomobject]@{
                Hwnd = [long]$win.Hwnd; ClassName = $win.ClassName
                Left = $win.Rect.Left; Top = $win.Rect.Top; Right = $win.Rect.Right; Bottom = $win.Rect.Bottom
            })
            continue
        }
        $ownedMatch = @($session.Windows | Where-Object { $_.Ownership -eq 'Owned' -and -not $_.Closed -and $_.Identity.hwnd -eq $win.Hwnd })
        if ($ownedMatch.Count -ne 1) {
            throw "Capture rejected unowned above-backdrop HWND $($win.Hwnd) (class '$($win.ClassName)')."
        }
        Assert-PtWindowIdentity -Identity $ownedMatch[0].Identity
        $aboveBackdrop.Add([pscustomobject]@{
            Hwnd = [long]$win.Hwnd; ClassName = $win.ClassName
            Left = $win.Rect.Left; Top = $win.Rect.Top; Right = $win.Rect.Right; Bottom = $win.Rect.Bottom
        })
    }
    if (-not $seenBg) { throw 'Owned opaque backdrop was not encountered in visible Z-order.' }
    if (-not $seenOverlay) { throw "Overlay HWND $overlayHwnd was not positioned above the owned opaque backdrop in Z-order." }

    [pscustomobject]@{
        OverlayHwnd    = $overlayHwnd
        RunnerPid      = $runnerPid
        Foreground     = $fg
        Bounds         = [pscustomobject]@{ Left = $r.Left; Top = $r.Top; Right = $r.Right; Bottom = $r.Bottom; Width = $w; Height = $h }
        BackdropBounds = [pscustomobject]@{ Left = $client.Left; Top = $client.Top; Right = $client.Right; Bottom = $client.Bottom }
        AboveBackdrop  = @($aboveBackdrop)
        PreviewSources = @($currentSources.PreviewSources)
    }
}

function Get-PtWindowHopperOverlayPixels {
    <#
    .SYNOPSIS
    Capture the visible AltWindowCycleOverlay using PtDesktop.CopyLayeredScreen under a
    Per-Monitor-V2 DPI context. Requires a PtWhOwnedCycle.v1 receipt from
    Invoke-PtWindowHopperOwnedCycle plus an owned OpaqueBackgroundIdentity, and validates owned
    preview sources plus before/after Z-order and geometry before writing any PNG to disk.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$CycleReceipt,
        [Parameter(Mandatory)]$OpaqueBackgroundIdentity,
        [object[]]$RgbTargets = @(),
        [int]$Tolerance = 10,
        [int]$InsetPixels = 16,
        [string]$SavePath = '',
        $Layout = $null
    )
    . Initialize-PtWindowHopperDependencies
    Initialize-PtWindowHopperNative
    Add-Type -AssemblyName System.Drawing
    $before = Assert-PtWindowHopperCaptureScene -CycleReceipt $CycleReceipt -OpaqueBackgroundIdentity $OpaqueBackgroundIdentity
    $b = $before.Bounds
    $w = $b.Width; $h = $b.Height
    $accentRgb = Get-PtWindowHopperAccentRgb

    $bmp = [System.Drawing.Bitmap]::new($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppRgb)
    try {
        Invoke-PtWindowHopperPerMonitorV2 {
            $g = [System.Drawing.Graphics]::FromImage($bmp)
            try {
                $dc = $g.GetHdc()
                try { [PtDesktop]::CopyLayeredScreen($dc, $b.Left, $b.Top, $w, $h) }
                finally { $g.ReleaseHdc($dc) }
            } finally { $g.Dispose() }
        }

        $after = Assert-PtWindowHopperCaptureScene -CycleReceipt $CycleReceipt -OpaqueBackgroundIdentity $OpaqueBackgroundIdentity
        if ((ConvertTo-Json $before -Depth 10 -Compress) -cne (ConvertTo-Json $after -Depth 10 -Compress)) {
            throw 'Overlay capture scene changed during capture; unvalidated pixels were discarded.'
        }

        if ($SavePath) {
            $stream = [IO.File]::Open($SavePath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try { $bmp.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png) }
            finally { $stream.Dispose() }
        }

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
                    if (($fx -lt $centerLeft -or $fx -gt $centerRight) -and
                        [Math]::Abs([int]$p.R - 43) -le 2 -and [Math]::Abs([int]$p.G - 43) -le 2 -and [Math]::Abs([int]$p.B - 46) -le 2) {
                        $solidCardBarPx++
                    }
                }
            }
            $footerStats = [pscustomobject]@{
                TotalSampled       = $totalFooterPx
                BrightTextPixels   = $brightTextPx
                SolidCardBarPixels = $solidCardBarPx
                SolidCardBarRatio  = if ($totalFooterPx -gt 0) { [Math]::Round($solidCardBarPx / $totalFooterPx, 4) } else { 0.0 }
            }
        }

        [pscustomobject]@{
            Width = $w; Height = $h
            Bounds = [pscustomobject]@{ Left = $b.Left; Top = $b.Top; Right = $b.Right; Bottom = $b.Bottom }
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
    Minimize or restore an explicitly owned window after verifying its active resource-session
    ownership record and current native identity immediately before ShowWindow.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Identity,
        [Parameter(Mandatory)][bool]$Minimized
    )
    . Initialize-PtWindowHopperDependencies
    Initialize-PtWindowHopperNative
    $session = Get-PtActiveResourceSession
    if (-not $session) { throw 'Minimizing or restoring an owned fixture requires an active resource session.' }
    Assert-PtResourceSession $session
    $records = @($session.Windows | Where-Object { $_.Ownership -eq 'Owned' -and -not $_.Closed -and $_.Identity.hwnd -eq $Identity.hwnd })
    if ($records.Count -ne 1 -or (ConvertTo-Json $records[0].Identity -Compress) -cne (ConvertTo-Json $Identity -Compress)) {
        throw "Window HWND $($Identity.hwnd) is not an active owned fixture record in the current resource session."
    }
    Assert-PtWindowIdentity -Identity $Identity
    $hwnd = [long]$Identity.hwnd
    $cmd = if ($Minimized) { 6 } else { 9 }
    [void][PtDesktop]::ShowWindow([IntPtr]$hwnd, $cmd)
    $deadline = [DateTime]::UtcNow.AddSeconds(5)
    do {
        Assert-PtWindowIdentity -Identity $Identity
        $iconic = [PtDesktop]::IsIconic([IntPtr]$hwnd)
        if ($iconic -eq $Minimized) { return $iconic }
        Start-Sleep -Milliseconds 60
    } while ([DateTime]::UtcNow -lt $deadline)
    [PtDesktop]::IsIconic([IntPtr]$hwnd)
}
