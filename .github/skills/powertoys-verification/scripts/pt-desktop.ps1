# Native desktop observations are independent of PowerToys window names and MainWindowHandle.
if (-not ('PtDesktop' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
public static class PtDesktop {
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct PLACEMENT {
        public int length, flags, showCmd;
        public POINT ptMinPosition, ptMaxPosition;
        public RECT rcNormalPosition;
    }
    public class Window {
        public long Hwnd;
        public uint ProcessId;
        public string ClassName, Title;
        public bool Visible, Minimized;
        public RECT Rect;
    }
    delegate bool EnumProc(IntPtr hwnd, IntPtr param);
    [DllImport("user32.dll", SetLastError=true)] static extern bool EnumWindows(EnumProc proc, IntPtr param);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, uint attribute, out int value, int size);
    public static bool IsCloaked(IntPtr h) {
        int value;
        int result=DwmGetWindowAttribute(h,14,out value,4);
        if(result!=0) Marshal.ThrowExceptionForHR(result);
        return value!=0;
    }
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll", SetLastError=true)] static extern bool BitBlt(IntPtr dest, int dx, int dy, int width, int height, IntPtr source, int x, int y, uint operation);
    public static void CopyLayeredScreen(IntPtr dest, int x, int y, int width, int height) {
        const uint SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;
        IntPtr screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) throw new InvalidOperationException("Screen DC unavailable.");
        try {
            if (!BitBlt(dest, 0, 0, width, height, screen, x, y, SRCCOPY | CAPTUREBLT))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        } finally { ReleaseDC(IntPtr.Zero, screen); }
    }
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", SetLastError=true)] static extern bool GetWindowRect(IntPtr h, out RECT rect);
    [DllImport("user32.dll", SetLastError=true)] static extern bool GetClientRect(IntPtr h, out RECT rect);
    [DllImport("user32.dll", SetLastError=true)] static extern bool ClientToScreen(IntPtr h, ref POINT point);
    [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW", SetLastError=true)] static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW", SetLastError=true)] static extern int GetWindowLong(IntPtr h, int index);
    public static long ExtendedStyle(IntPtr h) {
        return IntPtr.Size == 8 ? GetWindowLongPtr(h,-20).ToInt64() : GetWindowLong(h,-20);
    }
    public static RECT ClientBounds(IntPtr h) {
        IntPtr previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            RECT rect; POINT origin=new POINT();
            if(!GetClientRect(h,out rect) || !ClientToScreen(h,ref origin)) throw new Win32Exception();
            return new RECT { Left=origin.X, Top=origin.Y, Right=origin.X+rect.Right, Bottom=origin.Y+rect.Bottom };
        } finally { if(previous!=IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }
    [DllImport("user32.dll", SetLastError=true)] static extern bool GetWindowPlacement(IntPtr h, ref PLACEMENT p);
    [DllImport("user32.dll", SetLastError=true)] static extern bool SetWindowPlacement(IntPtr h, ref PLACEMENT p);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll", SetLastError=true)] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", EntryPoint="GetCursorPos", SetLastError=true)] static extern bool ReadCursor(out POINT point);
    [DllImport("user32.dll", EntryPoint="SetCursorPos", SetLastError=true)] static extern bool MoveCursor(int x, int y);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    public static bool GetCursorPos(out POINT point) {
        IntPtr previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try { return ReadCursor(out point); }
        finally { if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }
    public static bool SetCursorPos(int x, int y) {
        IntPtr previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try { return MoveCursor(x,y); }
        finally { if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }
    public static Window Read(IntPtr h) {
        if (!IsWindow(h)) throw new Win32Exception(1400, "Window no longer exists: " + h);
        var cls=new StringBuilder(512); var title=new StringBuilder(2048); uint pid, currentPid; RECT rect;
        uint thread=GetWindowThreadProcessId(h, out pid);
        if (thread == 0) throw new Win32Exception(1400, "Window disappeared: " + h);
        if (GetClassName(h, cls, cls.Capacity) == 0) throw new Win32Exception();
        GetWindowText(h, title, title.Capacity);
        if (!GetWindowRect(h, out rect)) throw new Win32Exception();
        if (GetWindowThreadProcessId(h, out currentPid) != thread || pid != currentPid)
            throw new Win32Exception(1400, "Window identity changed while reading: " + h);
        return new Window { Hwnd=h.ToInt64(), ProcessId=pid, ClassName=cls.ToString(), Title=title.ToString(),
            Visible=IsWindowVisible(h), Minimized=IsIconic(h), Rect=rect };
    }
    public static Window[] Windows() { return Windows(0, null); }
    public static Window[] Windows(uint processId, string className) {
        var windows=new List<Window>();
        Exception failure=null;
        bool completed=EnumWindows((h,p) => {
            try {
                uint owner;
                if (GetWindowThreadProcessId(h, out owner) == 0) return true;
                if (processId != 0 && owner != processId) return true;
                if (!String.IsNullOrEmpty(className)) {
                    var name=new StringBuilder(512);
                    if (GetClassName(h,name,name.Capacity) == 0) {
                        int error=Marshal.GetLastWin32Error();
                        if (!IsWindow(h)) return true;
                        throw new Win32Exception(error);
                    }
                    if (!String.Equals(name.ToString(),className,StringComparison.OrdinalIgnoreCase)) return true;
                }
                var window=Read(h);
                if ((processId == 0 || window.ProcessId == processId) &&
                    (String.IsNullOrEmpty(className) || String.Equals(window.ClassName,className,StringComparison.OrdinalIgnoreCase))) windows.Add(window);
            } catch (Win32Exception ex) when (ex.NativeErrorCode == 1400) {
                // A top-level window may close between enumeration and reading its properties.
            } catch (Exception ex) {
                failure=ex;
                return false; // Never let managed exceptions escape through the native callback.
            }
            return true;
        }, IntPtr.Zero);
        if (failure != null) throw failure;
        if (!completed) throw new Win32Exception();
        return windows.ToArray();
    }
    public static PLACEMENT Placement(IntPtr h) {
        IntPtr previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            var p=new PLACEMENT(); p.length=Marshal.SizeOf(typeof(PLACEMENT));
            if (!GetWindowPlacement(h, ref p)) throw new Win32Exception();
            return p;
        } finally { if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }
    public static void Place(IntPtr h, PLACEMENT p) {
        IntPtr previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            p.length=Marshal.SizeOf(typeof(PLACEMENT));
            if (!SetWindowPlacement(h, ref p)) throw new Win32Exception();
        } finally { if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }
}
'@
}

function Wait-PtCondition {
    <#
    .SYNOPSIS
    Poll a read-only probe until it returns a truthy result. Probe errors propagate immediately.
    .NOTES
    Keep probes bounded. Use Invoke-PtWinApp for external UI commands; do not hide driver errors
    as "not ready". A timeout does not authorize a product restart.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][scriptblock]$Probe,
        [Parameter(Mandatory)][string]$Description,
        [ValidateRange(0.1,300)][double]$TimeoutSeconds = 9,
        [ValidateRange(10,5000)][int]$PollMilliseconds = 100
    )
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        $ptConditionValue = & $Probe
        if ($ptConditionValue) { return $ptConditionValue }
        $remaining = $TimeoutSeconds * 1000 - $clock.Elapsed.TotalMilliseconds
        if ($remaining -le 0) { break }
        Start-Sleep -Milliseconds ([int][Math]::Min($PollMilliseconds, $remaining))
    } while ($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw [TimeoutException]::new("Timed out waiting for $Description after $($clock.Elapsed.TotalSeconds.ToString('F2')) seconds.")
}

function Get-PtNativeWindow {
    <# .SYNOPSIS
    Enumerate native top-level windows in physical screen coordinates; never infer a main window.
    #>
    [CmdletBinding()]
    param([long]$Hwnd, [ValidateRange(1,2147483647)][int]$ProcessId, [string]$ClassName, [switch]$Visible)
    $dpi = [PtDesktop]::SetThreadDpiAwarenessContext([IntPtr](-4))
    try {
        $windows = if ($PSBoundParameters.ContainsKey('Hwnd')) {
            if ($Hwnd -eq 0) { throw 'HWND=0 is not a target window.' }
            [PtDesktop]::Read([IntPtr]$Hwnd)
        } else { [PtDesktop]::Windows([uint32]$ProcessId, $ClassName) }
        $windows | Where-Object {
            (-not $ProcessId -or $_.ProcessId -eq $ProcessId) -and
            (-not $ClassName -or $_.ClassName -eq $ClassName) -and
            (-not $Visible -or $_.Visible)
        }
    } finally { if ($dpi -ne [IntPtr]::Zero) { [void][PtDesktop]::SetThreadDpiAwarenessContext($dpi) } }
}

function Wait-PtWindow {
    <# .SYNOPSIS
    Wait for exactly one window matching an explicit process and optional native class.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateRange(1,2147483647)][int]$ProcessId,
        [string]$ClassName,
        [switch]$Visible,
        [ValidateRange(0.1,300)][double]$TimeoutSeconds = 9
    )
    $originalProcess = Get-Process -Id $ProcessId -ErrorAction Stop
    $started = $originalProcess.StartTime.ToUniversalTime().Ticks
    Wait-PtCondition -Description "window for PID $ProcessId ($ClassName)" -TimeoutSeconds $TimeoutSeconds -Probe {
        $process = Get-Process -Id $ProcessId -ErrorAction Stop
        if ($process.StartTime.ToUniversalTime().Ticks -ne $started) { throw "Process identity changed while waiting for PID $ProcessId." }
        $windows = @(Get-PtNativeWindow -ProcessId $process.Id -ClassName $ClassName -Visible:$Visible)
        if ($windows.Count -gt 1) { throw "Ambiguous window selection for PID $ProcessId; supply a more specific class or track the exact HWND." }
        if ($windows.Count -eq 1) { $windows[0] }
    }
}

function Get-PtForegroundWindow {
    <# .SYNOPSIS
    Read the actual foreground HWND directly; Shell surfaces may be absent from EnumWindows.
    #>
    [CmdletBinding()]
    param()
    $foreground = [PtDesktop]::GetForegroundWindow().ToInt64()
    if (-not $foreground) {
        $error=[InvalidOperationException]::new('No foreground window on the current input desktop.')
        $error.Data['PtDesktopStatus']='NoForeground'
        throw $error
    }
    Get-PtNativeWindow -Hwnd $foreground
}

function Test-PtWinAppEmptySearch {
    param([int]$ExitCode,[string]$Output,[string]$ErrorOutput)
    if($ExitCode -ne 1 -or -not [string]::IsNullOrWhiteSpace($ErrorOutput)){return $false}
    $empty=ConvertFrom-Json -InputObject $Output -ErrorAction Stop
    if(@($empty.PSObject.Properties.Name|Where-Object {$_ -cnotin 'matchCount','hasMore','matches'}).Count){return $false}
    ($empty.matchCount -is [int] -or $empty.matchCount -is [long]) -and $empty.matchCount -eq 0 -and
        $empty.hasMore -is [bool] -and -not $empty.hasMore -and $empty.matches -is [array] -and $empty.matches.Count -eq 0
}

function New-PtCommandProcessStartInfo {
    <# .SYNOPSIS
    Build a ProcessStartInfo for a native executable or npm/PowerShell shim (.exe/.ps1/.cmd/.bat)
    with UseShellExecute=$false, redirected stdout/stderr, and exact argument boundaries.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Executable,
        [AllowEmptyCollection()][string[]]$Arguments = @(),
        [switch]$CreateNoWindow
    )
    $resolved = $null
    if ([IO.File]::Exists($Executable)) {
        $resolved = [IO.Path]::GetFullPath($Executable)
    } else {
        $candidates = @(Get-Command $Executable -ErrorAction Stop)
        $exe = @($candidates | Where-Object { $_.Source -and [IO.Path]::GetExtension($_.Source) -ieq '.exe' } | Select-Object -First 1)
        $resolved = if ($exe.Count) { $exe[0].Source } else { $candidates[0].Source }
    }
    if ([string]::IsNullOrWhiteSpace($resolved)) { throw "Could not resolve executable '$Executable'." }
    $ext = [IO.Path]::GetExtension($resolved).ToLowerInvariant()
    if ($ext -in '.cmd','.bat') {
        $siblingPs1 = [IO.Path]::ChangeExtension($resolved, '.ps1')
        if ([IO.File]::Exists($siblingPs1)) {
            $resolved = $siblingPs1
            $ext = '.ps1'
        }
    }
    $pwsh = Join-Path $PSHOME 'pwsh.exe'
    if ($ext -eq '.ps1') {
        $info = [Diagnostics.ProcessStartInfo]::new($pwsh)
        $info.ArgumentList.Add('-NoProfile')
        $info.ArgumentList.Add('-File')
        $info.ArgumentList.Add($resolved)
        foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
    } elseif ($ext -in '.cmd','.bat') {
        $comspec = if ($env:ComSpec) { $env:ComSpec } else { Join-Path $env:SystemRoot 'System32\cmd.exe' }
        $info = [Diagnostics.ProcessStartInfo]::new($comspec)
        $quoted = @('"' + $resolved.Replace('"', '""') + '"') + @(foreach ($argument in $Arguments) {
            '"' + $argument.Replace('"', '""') + '"'
        })
        $info.Arguments = '/d /c "' + ($quoted -join ' ') + '"'
    } else {
        $info = [Diagnostics.ProcessStartInfo]::new($resolved)
        foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
    }
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    if ($CreateNoWindow) { $info.CreateNoWindow = $true }
    $info
}

function Invoke-PtWinApp {
    <# .SYNOPSIS
    Run a bounded winapp ui command. Return raw output; throw on timeout or unexpected nonzero exit.
    .PARAMETER AllowNoMatches
    Only for search: accept exit 1 with a complete zero-match JSON response and no stderr.
    Malformed output, partial results, other errors and timeouts still throw.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowEmptyString()][ValidateNotNull()][string[]]$Arguments,
        [ValidateRange(1,120)][int]$TimeoutSeconds = 15,
        [switch]$SkipRecording,
        [switch]$AllowNoMatches
    )
    if($AllowNoMatches -and $Arguments[0] -cne 'search'){throw 'AllowNoMatches is only supported for an explicit search query.'}
    if (-not $SkipRecording -and (Get-Command Get-PtActiveVerificationAttempt -ErrorAction Ignore)) {
        $activeAttempt = Get-PtActiveVerificationAttempt
        if ($activeAttempt) {
            $quoted = $Arguments | ForEach-Object { "'" + $_.Replace("'", "''") + "'" }
            return Invoke-PtVerificationStep -Attempt $activeAttempt -Name 'winapp' `
                -Command ('winapp ui ' + ($quoted -join ' ')) `
                -Implementation ${function:Invoke-PtWinApp} `
                -ArgumentList @($Arguments, $TimeoutSeconds, $AllowNoMatches.IsPresent) -Action {
                    param([string[]]$RecordedArguments, [int]$RecordedTimeout, [bool]$RecordedNoMatches)
                    Invoke-PtWinApp -Arguments $RecordedArguments -TimeoutSeconds $RecordedTimeout -SkipRecording -AllowNoMatches:$RecordedNoMatches
                }
        }
    }
    for ($i = 0; $i -lt $Arguments.Count; $i++) {
        if ($Arguments[$i] -in '-w','--window' -and
            ($i + 1 -eq $Arguments.Count -or $Arguments[$i + 1] -notmatch '^[1-9][0-9]*$')) {
            throw 'winapp requires a nonzero numeric HWND after -w/--window.'
        }
    }
    $info = New-PtCommandProcessStartInfo -Executable 'winapp' -Arguments (@('ui') + $Arguments)
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $info
    try {
        if (-not $process.Start()) { throw 'Could not start winapp.' }
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill($true)
            $process.WaitForExit()
            throw [TimeoutException]::new("winapp ui $($Arguments -join ' ') exceeded $TimeoutSeconds seconds (owned PID $($process.Id) stopped).")
        }
        $output = $stdout.GetAwaiter().GetResult()
        $errorOutput = $stderr.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) {
            if($AllowNoMatches -and (Test-PtWinAppEmptySearch -ExitCode $process.ExitCode -Output $output -ErrorOutput $errorOutput)){return $output}
            throw "winapp ui $($Arguments -join ' ') failed ($($process.ExitCode)): $errorOutput$output"
        }
        if ($errorOutput) { Write-Verbose $errorOutput }
        return $output
    } finally { $process.Dispose() }
}

function Get-PtUiElements {
    <# .SYNOPSIS
    Flatten an already-captured winapp JSON tree without issuing another inspect command.
    #>
    param([Parameter(Mandatory)]$Tree)
    $queue = [Collections.Generic.Queue[object]]::new()
    foreach ($window in $Tree.windows) { foreach ($element in $window.elements) { $queue.Enqueue($element) } }
    while ($queue.Count) {
        $element = $queue.Dequeue()
        $element
        foreach ($child in $element.children) { $queue.Enqueue($child) }
    }
}

function Get-PtCaptureWindowBounds {
    <#.SYNOPSIS
    Resolve the physical union of explicitly supplied current identities, including owned popups.
    #>
    param([Parameter(Mandatory)][ValidateNotNullOrEmpty()][object[]]$WindowIdentity)
    $windows = @(foreach ($identity in $WindowIdentity) {
        Assert-PtWindowIdentity -Identity $identity
        $window = Get-PtNativeWindow -Hwnd $identity.hwnd
        if (-not $window.Visible -or $window.Minimized -or (Test-PtWindowCloaked -Hwnd $identity.hwnd) -or
            $window.Rect.Right -le $window.Rect.Left -or $window.Rect.Bottom -le $window.Rect.Top) {
            throw "Capture target is hidden, minimized, cloaked or has invalid bounds: $($identity.hwnd)"
        }
        [pscustomobject]@{ identity = $identity; rect = $window.Rect }
    })
    $left = ($windows.rect.Left | Measure-Object -Minimum).Minimum
    $top = ($windows.rect.Top | Measure-Object -Minimum).Minimum
    $right = ($windows.rect.Right | Measure-Object -Maximum).Maximum
    $bottom = ($windows.rect.Bottom | Measure-Object -Maximum).Maximum
    [pscustomobject]@{ Left = [int]$left; Top = [int]$top; Width = [int]($right - $left)
        Height = [int]($bottom - $top); Windows = $windows }
}

function Test-PtWindowCloaked {
    param([Parameter(Mandatory)][long]$Hwnd)
    [PtDesktop]::IsCloaked([IntPtr]$Hwnd)
}

function Save-PtPassiveScreenshot {
    <#
    .SYNOPSIS
    Capture the virtual desktop without activating a window; reject overwritten or disturbed evidence.
    .PARAMETER Observe
    Optional read-only probe returning stable invariants (visibility, menu presence, held keys).
    Do not include timestamps or other intentionally changing values.
    .PARAMETER WindowIdentity
    Optional explicit owner/popup identities. Capture their physical bounding union and recheck it
    afterward. Empty/invalid scope fails; omitted scope retains virtual-desktop capture.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [scriptblock]$Observe, [object[]]$WindowIdentity, $Region)
    $scoped = $PSBoundParameters.ContainsKey('WindowIdentity')
    if ($scoped -and -not $WindowIdentity.Count) { throw 'An explicit capture scope cannot be empty.' }
    if($Region -and -not $scoped){throw 'A capture Region requires explicit window identities.'}
    Add-Type -AssemblyName System.Drawing, System.Windows.Forms
    $before = [ordered]@{ foreground = [PtDesktop]::GetForegroundWindow().ToInt64(); observation = $(if ($Observe) { & $Observe }) }
    if ($scoped) { $before.scope = Get-PtCaptureWindowBounds -WindowIdentity $WindowIdentity }
    if($Region){
        foreach($key in 'Left','Top','Width','Height'){
            if($Region.$key -isnot [int]){throw 'Capture Region requires integer physical coordinates.'}
        }
        $scope=$before.scope
        if($Region.Width -le 0 -or $Region.Height -le 0 -or $Region.Left -lt $scope.Left -or $Region.Top -lt $scope.Top -or
            ([long]$Region.Left+$Region.Width) -gt ([long]$scope.Left+$scope.Width) -or
            ([long]$Region.Top+$Region.Height) -gt ([long]$scope.Top+$scope.Height)){
            throw 'Capture Region must be contained in the explicit window scope.'
        }
        $before.region=$Region
    }
    if (-not $before.foreground) { throw 'No interactive foreground desktop; capture aborted.' }
    $dpi = [PtDesktop]::SetThreadDpiAwarenessContext([IntPtr](-4))
    try {
        $bounds = if($Region){
            [Drawing.Rectangle]::new($Region.Left,$Region.Top,$Region.Width,$Region.Height)
        } elseif ($scoped) {
            [Drawing.Rectangle]::new($before.scope.Left, $before.scope.Top, $before.scope.Width, $before.scope.Height)
        } else { [Windows.Forms.SystemInformation]::VirtualScreen }
        $bitmap = [Drawing.Bitmap]::new($bounds.Width, $bounds.Height, [Drawing.Imaging.PixelFormat]::Format32bppRgb)
        try {
            $graphics = [Drawing.Graphics]::FromImage($bitmap)
            try {
                $dc = $graphics.GetHdc()
                try { [PtDesktop]::CopyLayeredScreen($dc, $bounds.Left, $bounds.Top, $bounds.Width, $bounds.Height) }
                finally { $graphics.ReleaseHdc($dc) }
            }
            finally { $graphics.Dispose() }
            $stream = [IO.File]::Open($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try { $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png) }
            finally { $stream.Dispose() }
        } finally { $bitmap.Dispose() }
    } finally { if ($dpi -ne [IntPtr]::Zero) { [void][PtDesktop]::SetThreadDpiAwarenessContext($dpi) } }
    $after = [ordered]@{ foreground = [PtDesktop]::GetForegroundWindow().ToInt64(); observation = $(if ($Observe) { & $Observe }) }
    $scopeError = $null
    if ($scoped) {
        try { $after.scope = Get-PtCaptureWindowBounds -WindowIdentity $WindowIdentity }
        catch { $scopeError = $_; $after.scopeError = $_.Exception.Message }
    }
    if($Region){$after.region=$Region}
    $state = [ordered]@{ before = $before; after = $after; path = [IO.Path]::GetFullPath($Path) }
    $sidecar = [IO.File]::Open("$Path.state.json", [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes(($state | ConvertTo-Json -Depth 20))
        $sidecar.Write($bytes, 0, $bytes.Length)
    } finally { $sidecar.Dispose() }
    if ($scopeError -or ($before | ConvertTo-Json -Depth 15 -Compress) -cne ($after | ConvertTo-Json -Depth 15 -Compress)) {
        $error=[InvalidOperationException]::new("Observation changed during capture; evidence is invalid, retained at $Path (see state sidecar).")
        if ($scopeError) { $error.Data['PtCaptureScopeFailure'] = $scopeError.Exception }
        $error.Data['PtCaptureStatus']='ObservationChanged'
        $error.Data['PtCapturePath']=[IO.Path]::GetFullPath($Path)
        throw $error
    }
    [pscustomobject]$state
}

#region Owned opaque-backdrop and control screenshot capture
# Composed capture over an explicitly owned, known-opaque fixture, never a class-name exemption.
function Get-PtCaptureBackgroundInfo {
    param([Parameter(Mandatory)]$Identity)
    Assert-PtWindowIdentity $Identity
    $window=Get-PtNativeWindow -Hwnd $Identity.hwnd
    [pscustomobject]@{Window=$window;Client=[PtDesktop]::ClientBounds([IntPtr][long]$Identity.hwnd)
        ExtendedStyle=[PtDesktop]::ExtendedStyle([IntPtr][long]$Identity.hwnd)}
}

function Get-PtOwnedCaptureScene {
    param([Parameter(Mandatory)][object[]]$WindowIdentity,[Parameter(Mandatory)]$OpaqueBackgroundIdentity,$Region)
    $session=Get-PtActiveResourceSession
    if(-not $session){throw 'Owned capture requires an active resource session.'}
    Assert-PtResourceSession $session
    foreach($identity in @($WindowIdentity)+@($OpaqueBackgroundIdentity)){
        $record=@($session.Windows|Where-Object {$_.Ownership -eq 'Owned' -and -not $_.Closed -and $_.Identity.hwnd -eq $identity.hwnd})
        if($record.Count -ne 1 -or (ConvertTo-Json $record[0].Identity -Compress) -cne (ConvertTo-Json $identity -Compress)){
            throw 'Capture identities require exact recorded owned windows.'
        }
        Assert-PtWindowIdentity $identity
    }
    $scope=Get-PtCaptureWindowBounds -WindowIdentity $WindowIdentity
    $bounds=if($Region){$Region}else{[pscustomobject]@{Left=$scope.Left;Top=$scope.Top;Width=$scope.Width;Height=$scope.Height}}
    foreach($key in 'Left','Top','Width','Height'){
        if($bounds.$key -isnot [int]){throw 'Capture Region requires integer physical coordinates.'}
    }
    $right=[long]$bounds.Left+$bounds.Width;$bottom=[long]$bounds.Top+$bounds.Height
    if($bounds.Width -le 0 -or $bounds.Height -le 0 -or $bounds.Left -lt $scope.Left -or $bounds.Top -lt $scope.Top -or
        $right -gt ([long]$scope.Left+$scope.Width) -or $bottom -gt ([long]$scope.Top+$scope.Height)){
        throw 'Capture Region must be contained in the explicit window scope.'
    }
    $background=Get-PtCaptureBackgroundInfo $OpaqueBackgroundIdentity
    if(-not $background.Window.Visible -or $background.Window.Minimized -or
        (Test-PtWindowCloaked $OpaqueBackgroundIdentity.hwnd) -or ($background.ExtendedStyle -band 0x80020) -ne 0){
        throw 'Capture background must be visible, non-layered and non-transparent.'
    }
    $client=$background.Client
    if($client.Left -gt $bounds.Left -or $client.Top -gt $bounds.Top -or $client.Right -lt $right -or $client.Bottom -lt $bottom){
        throw 'Owned opaque client area must cover the whole capture region.'
    }
    $seen=$false;$above=@()
    foreach($window in @(Get-PtNativeWindow -Visible)){
        if(Test-PtWindowCloaked $window.Hwnd){continue}
        if($window.Hwnd -eq $OpaqueBackgroundIdentity.hwnd){$seen=$true;break}
        if($window.Minimized -or $window.Rect.Right -le $bounds.Left -or $window.Rect.Left -ge $right -or
            $window.Rect.Bottom -le $bounds.Top -or $window.Rect.Top -ge $bottom){continue}
        $record=@($session.Windows|Where-Object {$_.Ownership -eq 'Owned' -and -not $_.Closed -and $_.Identity.hwnd -eq $window.Hwnd})
        if($record.Count -ne 1){
            throw "Capture rejected unowned above-background HWND $($window.Hwnd), class $($window.ClassName)."
        }
        Assert-PtWindowIdentity $record[0].Identity
        $above+=@([pscustomobject]@{Identity=$record[0].Identity;Rect=$window.Rect})
    }
    if(-not $seen){throw 'Owned capture background is absent from visible z-order.'}
    foreach($identity in $WindowIdentity){
        if($identity.hwnd -ne $OpaqueBackgroundIdentity.hwnd -and $identity.hwnd -notin @($above.Identity.hwnd)){
            throw 'Capture target is behind the opaque background.'
        }
    }
    [pscustomobject]@{Bounds=$bounds;Background=$OpaqueBackgroundIdentity;Client=$client;Above=$above}
}

function Save-PtOwnedScreenshot {
    <#
    .SYNOPSIS
    Capture a composed region only over a known-opaque owned fixture; publish after both scene checks.
    .NOTES
    The caller must supply a fixture that actually paints its client area opaquely and whose content
    is safe to disclose. Native style/geometry checks are not a generic proof of application opacity.
    This function never foregrounds, hides or adopts a window. Rejected pixels are deleted privately.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path,[Parameter(Mandatory)][object[]]$WindowIdentity,
        [Parameter(Mandatory)]$OpaqueBackgroundIdentity,$Region,[scriptblock]$Observe)
    if((Test-Path -LiteralPath $Path) -or (Test-Path -LiteralPath "$Path.state.json")){throw 'Capture output already exists.'}
    $scene=Get-PtOwnedCaptureScene -WindowIdentity $WindowIdentity -OpaqueBackgroundIdentity $OpaqueBackgroundIdentity -Region $Region
    $private=Join-Path ([IO.Path]::GetTempPath()) "pt-owned-capture-$([guid]::NewGuid().ToString('N'))"
    [IO.Directory]::CreateDirectory($private)|Out-Null
    $image=Join-Path $private 'capture.png'
    $published=$false
    $callerObservation=$Observe
    try{
        $state=Save-PtPassiveScreenshot -Path $image -WindowIdentity $WindowIdentity -Region $scene.Bounds -Observe {
            [ordered]@{
                Scene=Get-PtOwnedCaptureScene -WindowIdentity $WindowIdentity -OpaqueBackgroundIdentity $OpaqueBackgroundIdentity -Region $Region
                Observation=$(if($callerObservation){& $callerObservation})
            }

        }
        $state.path=[IO.Path]::GetFullPath($Path)
        $bytes=[Text.Encoding]::UTF8.GetBytes((ConvertTo-Json $state -Depth 30))
        [IO.File]::WriteAllBytes("$image.state.json",$bytes)
        [IO.File]::Move($image,$Path)
        $published=$true
        [IO.File]::Move("$image.state.json","$Path.state.json")
        $state
    }catch{
        if($published -and [IO.File]::Exists($Path)){[IO.File]::Delete($Path)}
        throw
    }finally{
        foreach($file in @($image,"$image.state.json")){
            if([IO.File]::Exists($file)){[IO.File]::Delete($file)}
        }
        [IO.Directory]::Delete($private,$false)
    }
}

function Assert-PtControlWindowScope {
    param([Parameter(Mandatory)]$Element,[Parameter(Mandatory)]$WindowIdentity)
    if(-not(Get-Command Initialize-PtUiAutomation -ErrorAction Ignore)){. "$PSScriptRoot\pt-uia.ps1"}
    Initialize-PtUiAutomation
    $root=[Windows.Automation.AutomationElement]::FromHandle([IntPtr][long]$WindowIdentity.hwnd)
    $node=$Element
    for($depth=0;$node -and $depth -lt 64;$depth++){
        if([Windows.Automation.Automation]::Compare($node,$root)){return}
        $node=[Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($node)
    }
    throw 'Control is not in the declared window subtree.'
}

function Get-PtControlViewportBounds {
    param([Parameter(Mandatory)]$Element,[Parameter(Mandatory)]$WindowIdentity)
    $root=[Windows.Automation.AutomationElement]::FromHandle([IntPtr][long]$WindowIdentity.hwnd)
    $ancestor=[Windows.Automation.TreeWalker]::RawViewWalker.GetParent($Element)
    for($depth=0;$ancestor -and $depth -lt 64;$depth++){
        $scroll=$null
        $isRoot=[Windows.Automation.Automation]::Compare($ancestor,$root)
        if($isRoot -or $ancestor.TryGetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern,[ref]$scroll)){
            $ancestor.Current.BoundingRectangle
        }
        if($isRoot){return}
        $ancestor=[Windows.Automation.TreeWalker]::RawViewWalker.GetParent($ancestor)
    }
    throw 'Control viewport ancestry did not reach the declared window.'
}

function Get-PtControlCaptureState {
    param([Parameter(Mandatory)]$Element,[Parameter(Mandatory)]$WindowIdentity)
    Assert-PtWindowIdentity $WindowIdentity
    $current=$Element.Current
    $runtime=@($Element.GetRuntimeId())
    $bounds=$current.BoundingRectangle
    if(-not $runtime.Count -or $current.ProcessId -ne $WindowIdentity.processId -or $current.IsOffscreen -or
        $bounds.Width -le 0 -or $bounds.Height -le 0){throw 'Control is unavailable, offscreen or belongs to another process.'}
    Assert-PtControlWindowScope -Element $Element -WindowIdentity $WindowIdentity
    foreach($viewport in @(Get-PtControlViewportBounds -Element $Element -WindowIdentity $WindowIdentity)){
        if($bounds.Left -lt $viewport.Left -or $bounds.Top -lt $viewport.Top -or
            $bounds.Right -gt $viewport.Right -or $bounds.Bottom -gt $viewport.Bottom){
            throw 'Control is clipped by an ancestor viewport; realize the complete control before capture.'
        }
    }
    $left=[Math]::Floor($bounds.Left);$top=[Math]::Floor($bounds.Top)
    $right=[Math]::Ceiling($bounds.Right);$bottom=[Math]::Ceiling($bounds.Bottom)
    [pscustomobject]@{RuntimeId=$runtime;AutomationId=$current.AutomationId;ControlType=$current.ControlType.ProgrammaticName
        Bounds=[pscustomobject]@{Left=$bounds.Left;Top=$bounds.Top;Right=$bounds.Right;Bottom=$bounds.Bottom}
        Region=[pscustomobject]@{Left=[int]$left;Top=[int]$top;Width=[int]($right-$left);Height=[int]($bottom-$top)}}
}

function Save-PtOwnedControlScreenshot {
    <#.SYNOPSIS
    Capture a complete actual control and reject identity/geometry changes during capture.
    .NOTES
    This proves crop association and ownership, not that the rendered content is correct.
    The caller must realize the control and establish the opaque background beforehand.
    #>
    param([Parameter(Mandatory)][string]$Path,[Parameter(Mandatory)]$WindowIdentity,
        [Parameter(Mandatory)]$Element,[Parameter(Mandatory)]$OpaqueBackgroundIdentity)
    $controlElement=$Element
    $controlWindow=$WindowIdentity
    $initialControl=Get-PtControlCaptureState -Element $controlElement -WindowIdentity $controlWindow
    $controlSignature=ConvertTo-Json $initialControl -Depth 8 -Compress
    Save-PtOwnedScreenshot -Path $Path -WindowIdentity @($controlWindow) `
        -OpaqueBackgroundIdentity $OpaqueBackgroundIdentity -Region $initialControl.Region -Observe {
            $currentControl=Get-PtControlCaptureState -Element $controlElement -WindowIdentity $controlWindow
            if((ConvertTo-Json $currentControl -Depth 8 -Compress) -cne $controlSignature){
                throw 'Control identity or geometry changed; do not publish the stale crop.'
            }
            $currentControl
        }
}
#endregion
