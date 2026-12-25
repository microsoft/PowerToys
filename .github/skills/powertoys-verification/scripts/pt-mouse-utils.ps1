#requires -Version 7.2
<#
.SYNOPSIS
Mouse Utilities verification helpers: DPI-aware SendInput pointer/button/key gestures, pixel blending,
overlay/preview window probes, single-monitor edge crossing, Mouse Button Lock state checks,
Auto Hide Cursor monochrome bitmap fingerprints, and paired animation/settings baselines.
.NOTES
Dot-sourced helper library only. Defers dependency loading and Add-Type until invoked.
Returns structured observations and restoration receipts; never emits PASS/FAIL verdicts or
terminates unowned processes.
#>

if (-not (Get-Command Read-PtSharedFileBytes -ErrorAction Ignore)) { . "$PSScriptRoot\pt-file-io.ps1" }
if (-not (Get-Command Get-PtFileSnapshot -ErrorAction Ignore))     { . "$PSScriptRoot\pt-state-snapshot.ps1" }

function Initialize-PtMouseUtilsNative {
    [CmdletBinding()]
    param()
    if ('PtMouseUtilsNative' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

public static class PtMouseUtilsNative {
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct ICONINFO {
        public bool fIcon; public int xHotspot; public int yHotspot; public IntPtr hbmMask; public IntPtr hbmColor;
    }
    [StructLayout(LayoutKind.Sequential)] public struct BITMAP {
        public int bmType; public int bmWidth; public int bmHeight; public int bmWidthBytes;
        public ushort bmPlanes; public ushort bmBitsPixel; public IntPtr bmBits;
    }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT {
        public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT {
        public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)] public struct HARDWAREINPUT { public uint uMsg; public ushort wParamL; public ushort wParamH; }
    [StructLayout(LayoutKind.Explicit)] public struct INPUTUNION {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public INPUTUNION u; }

    public const uint INPUT_MOUSE = 0;
    public const uint INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    public const uint KEYEVENTF_KEYUP = 0x0002;
    public const uint MOUSEEVENTF_MOVE = 0x0001;
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    public const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    public const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    public const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    public const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    public const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    private const uint CLR_INVALID = 0xFFFFFFFFu;
    private const uint GA_ROOT = 2;

    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32.dll")] public static extern uint GetPixel(IntPtr hdc, int nXPos, int nYPos);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int nIndex);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    public static extern bool GetSpiInt(uint uiAction, uint uiParam, ref int pvParam, uint fWinIni);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    public static extern bool SetSpiPtr(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);
    [DllImport("user32.dll")] public static extern IntPtr LoadCursorW(IntPtr hInst, IntPtr id);
    [DllImport("user32.dll")] public static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
    [DllImport("gdi32.dll")] public static extern int GetObjectW(IntPtr h, int c, out BITMAP bm);
    [DllImport("gdi32.dll")] public static extern int GetBitmapBits(IntPtr hbmp, int cbBuffer, byte[] lpvBits);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);

    private static T WithPerMonitorV2<T>(Func<T> action) {
        IntPtr prev = SetThreadDpiAwarenessContext(new IntPtr(-4));
        if (prev == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try {
            return action();
        } finally {
            if (SetThreadDpiAwarenessContext(prev) == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public static int[] GetScreenMetrics() {
        return WithPerMonitorV2(() => new int[] {
            GetSystemMetrics(0),  // CXSCREEN
            GetSystemMetrics(1),  // CYSCREEN
            GetSystemMetrics(76), // XVIRTUALSCREEN
            GetSystemMetrics(77), // YVIRTUALSCREEN
            GetSystemMetrics(78), // CXVIRTUALSCREEN
            GetSystemMetrics(79), // CYVIRTUALSCREEN
            GetSystemMetrics(80)  // CMONITORS
        });
    }

    public static int[] GetCursor() {
        return WithPerMonitorV2(() => {
            POINT p;
            if (!GetCursorPos(out p)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return new int[] { p.X, p.Y };
        });
    }

    private static int NormalizePixel(int coordinate, int origin, int extent) {
        long offset = (long)coordinate - origin;
        if (extent < 1 || extent > 65536 || offset < 0 || offset >= extent) {
            throw new ArgumentOutOfRangeException("coordinate", string.Format("Target coordinate {0} is outside addressable virtual desktop [{1}..{2}].", coordinate, origin, origin + extent - 1));
        }
        return (int)((offset * 65536L + 32768L) / extent);
    }

    public static uint MoveAbsolute(int x, int y) {
        return WithPerMonitorV2(() => {
            int vx = GetSystemMetrics(76);
            int vy = GetSystemMetrics(77);
            int vw = GetSystemMetrics(78);
            int vh = GetSystemMetrics(79);
            int nx = NormalizePixel(x, vx, vw);
            int ny = NormalizePixel(y, vy, vh);
            var inp = new INPUT[1];
            inp[0].type = INPUT_MOUSE;
            inp[0].u.mi.dx = nx;
            inp[0].u.mi.dy = ny;
            inp[0].u.mi.dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;
            return SendInput(1, inp, Marshal.SizeOf<INPUT>());
        });
    }

    public static uint MoveRelative(int dx, int dy, int steps, int delayMs) {
        return WithPerMonitorV2(() => {
            if (steps < 1) steps = 1;
            uint sent = 0;
            int accX = 0, accY = 0;
            for (int i = 1; i <= steps; i++) {
                int tx = (int)Math.Round((double)dx * i / steps);
                int ty = (int)Math.Round((double)dy * i / steps);
                int sx = tx - accX;
                int sy = ty - accY;
                accX = tx; accY = ty;
                var inp = new INPUT[1];
                inp[0].type = INPUT_MOUSE;
                inp[0].u.mi.dx = sx;
                inp[0].u.mi.dy = sy;
                inp[0].u.mi.dwFlags = MOUSEEVENTF_MOVE;
                uint n = SendInput(1, inp, Marshal.SizeOf<INPUT>());
                sent += n;
                if (n != 1) break;
                if (delayMs > 0 && i < steps) Thread.Sleep(delayMs);
            }
            return sent;
        });
    }

    public static uint SendMouseFlag(uint flag) {
        return WithPerMonitorV2(() => {
            var inp = new INPUT[1];
            inp[0].type = INPUT_MOUSE;
            inp[0].u.mi.dwFlags = flag;
            return SendInput(1, inp, Marshal.SizeOf<INPUT>());
        });
    }

    public static uint SendKey(ushort vk, bool keyUp, bool extended) {
        var inp = new INPUT[1];
        inp[0].type = INPUT_KEYBOARD;
        inp[0].u.ki.wVk = vk;
        inp[0].u.ki.dwFlags = (keyUp ? KEYEVENTF_KEYUP : 0) | (extended ? KEYEVENTF_EXTENDEDKEY : 0);
        return SendInput(1, inp, Marshal.SizeOf<INPUT>());
    }

    public static int[] GetPixelRgb(int x, int y) {
        return WithPerMonitorV2(() => {
            IntPtr hdc = GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero) throw new InvalidOperationException("GetDC(NULL) returned zero; desktop DC is unavailable.");
            try {
                uint c = GetPixel(hdc, x, y);
                if (c == CLR_INVALID) throw new InvalidOperationException(string.Format("GetPixel({0}, {1}) returned CLR_INVALID (0xFFFFFFFF).", x, y));
                return new int[] { (int)(c & 0xFF), (int)((c >> 8) & 0xFF), (int)((c >> 16) & 0xFF) };
            } finally {
                ReleaseDC(IntPtr.Zero, hdc);
            }
        });
    }

    public static bool IsCloaked(long hwnd) {
        int cloaked = 0;
        int hr = DwmGetWindowAttribute(new IntPtr(hwnd), 14, out cloaked, sizeof(int));
        if (hr != 0) Marshal.ThrowExceptionForHR(hr);
        return cloaked != 0;
    }

    public static int[] GetRect(long hwnd) {
        return WithPerMonitorV2(() => {
            RECT r;
            if (!GetWindowRect(new IntPtr(hwnd), out r)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return new int[] { r.Left, r.Top, r.Right, r.Bottom };
        });
    }

    public static long GetRootWindowAtPoint(int x, int y) {
        return WithPerMonitorV2(() => {
            IntPtr hwnd = WindowFromPoint(new POINT { X = x, Y = y });
            if (hwnd == IntPtr.Zero) return 0L;
            IntPtr root = GetAncestor(hwnd, GA_ROOT);
            return (root != IntPtr.Zero ? root : hwnd).ToInt64();
        });
    }

    public static bool IsKeyDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
    public static bool AreMouseButtonsSwapped() { return GetSystemMetrics(23) != 0; }

    public static int GetClientAreaAnimation() {
        int val = 0;
        if (!GetSpiInt(0x1042, 0, ref val, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        return val;
    }

    public static bool SetClientAreaAnimation(bool enabled) {
        return SetSpiPtr(0x1043, 0, enabled ? new IntPtr(1) : IntPtr.Zero, 0);
    }

    public static bool RestoreSystemCursors() {
        return SetSpiPtr(0x0057, 0, IntPtr.Zero, 0);
    }

    public static int[] GetArrowCursorStats() {
        IntPtr hCur = LoadCursorW(IntPtr.Zero, new IntPtr(32512)); // IDC_ARROW
        if (hCur == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        ICONINFO ii;
        if (!GetIconInfo(hCur, out ii)) throw new Win32Exception(Marshal.GetLastWin32Error());
        try {
            int nonFFAnd = 0, nonZeroXor = 0, totalMask = 0, nonZeroColor = 0, totalColor = 0;
            bool isMonochrome = (ii.hbmColor == IntPtr.Zero);
            if (ii.hbmMask != IntPtr.Zero) {
                BITMAP bm;
                if (GetObjectW(ii.hbmMask, Marshal.SizeOf<BITMAP>(), out bm) <= 0 || bm.bmWidthBytes <= 0 || bm.bmHeight <= 0) {
                    throw new InvalidOperationException("GetObjectW failed to read cursor mask bitmap metadata.");
                }
                totalMask = bm.bmWidthBytes * bm.bmHeight;
                byte[] buf = new byte[totalMask];
                int readMask = GetBitmapBits(ii.hbmMask, totalMask, buf);
                if (readMask != totalMask) {
                    throw new InvalidOperationException(string.Format("GetBitmapBits returned {0}/{1} mask bytes.", readMask, totalMask));
                }
                if (isMonochrome) {
                    int half = totalMask / 2;
                    for (int i = 0; i < half; i++) if (buf[i] != 0xFF) nonFFAnd++;
                    for (int i = half; i < totalMask; i++) if (buf[i] != 0x00) nonZeroXor++;
                } else {
                    for (int i = 0; i < buf.Length; i++) if (buf[i] != 0xFF) nonFFAnd++;
                }
            }
            if (!isMonochrome) {
                BITMAP bm;
                if (GetObjectW(ii.hbmColor, Marshal.SizeOf<BITMAP>(), out bm) <= 0 || bm.bmWidthBytes <= 0 || bm.bmHeight <= 0) {
                    throw new InvalidOperationException("GetObjectW failed to read cursor color bitmap metadata.");
                }
                totalColor = bm.bmWidthBytes * bm.bmHeight;
                byte[] buf = new byte[totalColor];
                int readColor = GetBitmapBits(ii.hbmColor, totalColor, buf);
                if (readColor != totalColor) {
                    throw new InvalidOperationException(string.Format("GetBitmapBits returned {0}/{1} color bytes.", readColor, totalColor));
                }
                for (int i = 0; i < buf.Length; i++) if (buf[i] != 0) nonZeroColor++;
            }
            int hidden = (isMonochrome && totalMask > 0 && nonFFAnd == 0 && nonZeroXor == 0) ? 1 : 0;
            return new int[] { nonFFAnd, totalMask, nonZeroColor, totalColor, hidden };
        } finally {
            if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
            if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
        }
    }
}
'@
}

function Get-PtMouseUtilsScreenMetrics {
    [CmdletBinding()]
    param()
    Initialize-PtMouseUtilsNative
    $m = [PtMouseUtilsNative]::GetScreenMetrics()
    [pscustomobject]@{
        PrimaryWidth  = $m[0]
        PrimaryHeight = $m[1]
        VirtualLeft   = $m[2]
        VirtualTop    = $m[3]
        VirtualWidth  = $m[4]
        VirtualHeight = $m[5]
        MonitorCount  = $m[6]
    }
}

function Get-PtMouseUtilsCursor {
    [CmdletBinding()]
    param()
    Initialize-PtMouseUtilsNative
    $p = [PtMouseUtilsNative]::GetCursor()
    [pscustomobject]@{ X = $p[0]; Y = $p[1] }
}

function Move-PtMouseUtilsPointer {
    [CmdletBinding(DefaultParameterSetName = 'Absolute')]
    param(
        [Parameter(Mandatory, ParameterSetName = 'Absolute')][int]$X,
        [Parameter(Mandatory, ParameterSetName = 'Absolute')][int]$Y,
        [Parameter(Mandatory, ParameterSetName = 'Relative')][int]$DeltaX,
        [Parameter(Mandatory, ParameterSetName = 'Relative')][int]$DeltaY,
        [Parameter(ParameterSetName = 'Relative')][ValidateRange(1, 200)][int]$Steps = 1,
        [Parameter(ParameterSetName = 'Relative')][ValidateRange(0, 500)][int]$DelayMs = 15
    )
    Initialize-PtMouseUtilsNative
    $expected = if ($PSCmdlet.ParameterSetName -eq 'Absolute') { 1 } else { $Steps }
    $sent = if ($PSCmdlet.ParameterSetName -eq 'Absolute') {
        [PtMouseUtilsNative]::MoveAbsolute($X, $Y)
    } else {
        [PtMouseUtilsNative]::MoveRelative($DeltaX, $DeltaY, $Steps, $DelayMs)
    }
    if ([int]$sent -ne $expected) {
        throw "Pointer SendInput ($($PSCmdlet.ParameterSetName)) delivered $sent/$expected events."
    }
    $pos = [PtMouseUtilsNative]::GetCursor()
    [pscustomobject]@{ Sent = [int]$sent; X = $pos[0]; Y = $pos[1] }
}

function Invoke-PtMouseUtilsButton {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateSet('Left', 'Right', 'Middle')][string]$Button,
        [Parameter(Mandatory)][ValidateSet('Down', 'Up', 'Click')][string]$Action,
        [ValidateRange(0, 5000)][int]$HoldMs = 40,
        [switch]$AllowHeld
    )
    Initialize-PtMouseUtilsNative
    $downFlag = switch ($Button) {
        'Left'   { [PtMouseUtilsNative]::MOUSEEVENTF_LEFTDOWN }
        'Right'  { [PtMouseUtilsNative]::MOUSEEVENTF_RIGHTDOWN }
        'Middle' { [PtMouseUtilsNative]::MOUSEEVENTF_MIDDLEDOWN }
    }
    $upFlag = switch ($Button) {
        'Left'   { [PtMouseUtilsNative]::MOUSEEVENTF_LEFTUP }
        'Right'  { [PtMouseUtilsNative]::MOUSEEVENTF_RIGHTUP }
        'Middle' { [PtMouseUtilsNative]::MOUSEEVENTF_MIDDLEUP }
    }
    if (($Action -eq 'Down' -or $Action -eq 'Click') -and -not $AllowHeld) {
        $curState = Get-PtMouseUtilsButtonLockState
        $alreadyDown = switch ($Button) {
            'Left'   { $curState.LeftDown }
            'Right'  { $curState.RightDown }
            'Middle' { $curState.MiddleDown }
        }
        if ($alreadyDown) {
            throw "Mouse $Button button is already held; ordinary $Action aborted (pass -AllowHeld only for intentional Mouse Button Lock recovery)."
        }
    }
    $sent = 0
    if ($Action -eq 'Down') {
        $n = [PtMouseUtilsNative]::SendMouseFlag($downFlag)
        if ($n -ne 1) { throw "Mouse $Button Down SendInput failed (sent=$n)." }
        $sent = 1
    } elseif ($Action -eq 'Up') {
        $n = [PtMouseUtilsNative]::SendMouseFlag($upFlag)
        if ($n -ne 1) { throw "Mouse $Button Up SendInput failed (sent=$n)." }
        $sent = 1
    } else {
        $pressed = $false
        $originalError = $null
        try {
            $nDown = [PtMouseUtilsNative]::SendMouseFlag($downFlag)
            if ($nDown -ne 1) { throw "Mouse $Button Click Down SendInput failed (sent=$nDown)." }
            $pressed = $true
            $sent += 1
            if ($HoldMs -gt 0) { Start-Sleep -Milliseconds $HoldMs }
        } catch {
            $originalError = $_
            throw
        } finally {
            if ($pressed) {
                $nUp = [PtMouseUtilsNative]::SendMouseFlag($upFlag)
                if ($nUp -ne 1) {
                    $msg = "Mouse $Button Click Up SendInput failed during cleanup (sent=$nUp)."
                    if ($originalError) { $originalError.Exception.Data['MouseUpCleanupFailure'] = $msg }
                    else { throw $msg }
                } else {
                    $sent += 1
                }
            }
        }
    }
    [pscustomobject]@{ Button = $Button; Action = $Action; Sent = [int]$sent }
}

function Send-PtMouseUtilsKeyAction {
    [CmdletBinding(DefaultParameterSetName = 'Tap')]
    param(
        [Parameter(Mandatory, ParameterSetName = 'Tap')]
        [Parameter(Mandatory, ParameterSetName = 'DoubleTap')]
        [Parameter(Mandatory, ParameterSetName = 'Chord')]
        [ValidateRange(1, 254)][uint16]$Key,
        [Parameter(Mandatory, ParameterSetName = 'DoubleTap')][switch]$DoubleTap,
        [Parameter(ParameterSetName = 'DoubleTap')][ValidateRange(20, 1000)][int]$GapMs = 120,
        [Parameter(Mandatory, ParameterSetName = 'Chord')][uint16[]]$Modifiers,
        [ValidateRange(0, 500)][int]$HoldMs = 35,
        [long]$Hwnd
    )
    if (-not (Get-Command Send-PtChord -ErrorAction Ignore)) { . "$PSScriptRoot\pt-sendinput-chord.ps1" }
    if ($PSBoundParameters.ContainsKey('Hwnd') -and -not (Get-Command Assert-PtForegroundOrAbort -ErrorAction Ignore)) {
        . "$PSScriptRoot\pt-foreground-guard.ps1"
    }
    $hwndArgs = if ($PSBoundParameters.ContainsKey('Hwnd')) { @{ Hwnd = $Hwnd } } else { @{} }
    $sent = 0
    if ($PSCmdlet.ParameterSetName -eq 'Tap') {
        $sent = [int](Send-PtChord -Key $Key -KeyDownMilliseconds $HoldMs @hwndArgs)
    } elseif ($PSCmdlet.ParameterSetName -eq 'DoubleTap') {
        $sent = [int](Send-PtChord -Key $Key -KeyDownMilliseconds $HoldMs @hwndArgs)
        Start-Sleep -Milliseconds $GapMs
        $sent += [int](Send-PtChord -Key $Key -KeyDownMilliseconds $HoldMs @hwndArgs)
    } else {
        $sent = [int](Send-PtChord -Mods $Modifiers -Key $Key -KeyDownMilliseconds $HoldMs -ModifierDelayMilliseconds 25 @hwndArgs)
    }
    [pscustomobject]@{ Mode = $PSCmdlet.ParameterSetName; Key = $Key; Sent = [int]$sent }
}

function Get-PtMouseUtilsPixel {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][int]$X,
        [Parameter(Mandatory)][int]$Y
    )
    Initialize-PtMouseUtilsNative
    $rgb = [PtMouseUtilsNative]::GetPixelRgb($X, $Y)
    [pscustomobject]@{
        X   = $X
        Y   = $Y
        R   = $rgb[0]
        G   = $rgb[1]
        B   = $rgb[2]
        Hex = ('#{0:X2}{1:X2}{2:X2}' -f $rgb[0], $rgb[1], $rgb[2])
    }
}

function Get-PtMouseUtilsBlendedColor {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][int]$FgR,
        [Parameter(Mandatory)][int]$FgG,
        [Parameter(Mandatory)][int]$FgB,
        [Parameter(Mandatory)][int]$BgR,
        [Parameter(Mandatory)][int]$BgG,
        [Parameter(Mandatory)][int]$BgB,
        [Parameter(Mandatory)][ValidateRange(0, 255)][int]$Alpha
    )
    $inv = 255 - $Alpha
    [pscustomobject]@{
        R = [int][Math]::Floor((($FgR * $Alpha) + ($BgR * $inv) + 127) / 255)
        G = [int][Math]::Floor((($FgG * $Alpha) + ($BgG * $inv) + 127) / 255)
        B = [int][Math]::Floor((($FgB * $Alpha) + ($BgB * $inv) + 127) / 255)
    }
}

function Test-PtMouseUtilsColorNear {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Actual,
        [Parameter(Mandatory)]$Expected,
        [ValidateRange(0, 255)][int]$Tolerance = 8
    )
    return ([Math]::Abs([int]$Actual.R - [int]$Expected.R) -le $Tolerance) -and
           ([Math]::Abs([int]$Actual.G - [int]$Expected.G) -le $Tolerance) -and
           ([Math]::Abs([int]$Actual.B - [int]$Expected.B) -le $Tolerance)
}

function Get-PtMouseUtilsOverlayState {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateSet('FindMyMouse', 'MouseHighlighter', 'MousePointerCrosshairs', 'MouseJump')][string]$SubModule,
        [string]$InstallDirectory
    )
    if (-not (Get-Command Get-PtNativeWindow -ErrorAction Ignore)) { . "$PSScriptRoot\pt-desktop.ps1" }
    Initialize-PtMouseUtilsNative
    $currentSession = [Diagnostics.Process]::GetCurrentProcess().SessionId
    if ($SubModule -eq 'MouseJump') {
        $resolvedRoot = $InstallDirectory
        if ([string]::IsNullOrWhiteSpace($resolvedRoot)) {
            $runner = @(Get-Process 'PowerToys' -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $currentSession })
            if ($runner.Count -ne 1) {
                throw "Cannot resolve PowerToys installation directory for MouseJump (found $($runner.Count) PowerToys.exe processes in session $currentSession); pass -InstallDirectory explicitly."
            }
            $runnerPath = try { $runner[0].Path } catch { $null }
            if ([string]::IsNullOrWhiteSpace($runnerPath)) {
                throw "Cannot read PowerToys.exe path for PID $($runner[0].Id); pass -InstallDirectory explicitly."
            }
            $resolvedRoot = Split-Path -Path $runnerPath -Parent
        }
        $expectedExe = [IO.Path]::GetFullPath((Join-Path $resolvedRoot 'WinUI3Apps\PowerToys.MouseJump.WinUI3.exe'))
        $procs = @(Get-Process 'PowerToys.MouseJump.WinUI3' -ErrorAction SilentlyContinue | Where-Object {
            if ($_.SessionId -ne $currentSession) { return $false }
            $pPath = try { $_.Path } catch { $null }
            return ($pPath -and ([IO.Path]::GetFullPath($pPath) -ieq $expectedExe))
        })
        $wins = @()
        foreach ($p in $procs) {
            $wins += @(Get-PtNativeWindow -ProcessId $p.Id | Where-Object { $_.title -eq 'MouseJump.WinUI3' })
        }
        $vis = @($wins | Where-Object {
            [PtMouseUtilsNative]::IsWindowVisible([IntPtr]$_.hwnd) -and -not [PtMouseUtilsNative]::IsCloaked($_.hwnd)
        })
        $bounds = if ($vis.Count -gt 0) {
            $r = [PtMouseUtilsNative]::GetRect($vis[0].hwnd)
            [pscustomobject]@{ Left = $r[0]; Top = $r[1]; Right = $r[2]; Bottom = $r[3]; Width = ($r[2] - $r[0]); Height = ($r[3] - $r[1]) }
        } else { $null }
        return [pscustomobject]@{
            SubModule     = $SubModule
            SessionId     = $currentSession
            ExpectedPath  = $expectedExe
            ProcessCount  = $procs.Count
            ProcessIds    = @($procs | ForEach-Object Id)
            WindowCount   = $wins.Count
            Visible       = ($vis.Count -gt 0)
            VisibleHwnd   = if ($vis.Count -gt 0) { [long]$vis[0].hwnd } else { 0L }
            VisibleBounds = $bounds
        }
    }
    $wins = @(Get-PtNativeWindow -ClassName $SubModule)
    $vis = @($wins | Where-Object {
        [PtMouseUtilsNative]::IsWindowVisible([IntPtr]$_.hwnd) -and -not [PtMouseUtilsNative]::IsCloaked($_.hwnd)
    })
    [pscustomobject]@{
        SubModule   = $SubModule
        WindowCount = $wins.Count
        Visible     = ($vis.Count -gt 0)
        VisibleHwnd = if ($vis.Count -gt 0) { [long]$vis[0].hwnd } else { 0L }
    }
}

function Get-PtMouseUtilsButtonLockState {
    [CmdletBinding()]
    param()
    Initialize-PtMouseUtilsNative
    $swapped = [PtMouseUtilsNative]::AreMouseButtonsSwapped()
    $leftVk  = if ($swapped) { 0x02 } else { 0x01 }
    $rightVk = if ($swapped) { 0x01 } else { 0x02 }
    [pscustomobject]@{
        ButtonsSwapped = $swapped
        LeftDown       = [PtMouseUtilsNative]::IsKeyDown($leftVk)
        RightDown      = [PtMouseUtilsNative]::IsKeyDown($rightVk)
        MiddleDown     = [PtMouseUtilsNative]::IsKeyDown(0x04)
    }
}

function Get-PtMouseUtilsCursorFingerprint {
    [CmdletBinding()]
    param()
    Initialize-PtMouseUtilsNative
    $s = [PtMouseUtilsNative]::GetArrowCursorStats()
    [pscustomobject]@{
        MaskNonFF    = $s[0]
        MaskTotal    = $s[1]
        ColorNonZero = $s[2]
        ColorTotal   = $s[3]
        IsHidden     = ($s[4] -eq 1)
    }
}

function Get-PtMouseUtilsForegroundHwnd {
    [CmdletBinding()]
    param()
    Initialize-PtMouseUtilsNative
    [long][PtMouseUtilsNative]::GetForegroundWindow()
}

function Get-PtMouseUtilsWindowBounds {
    [CmdletBinding()]
    param([Parameter(Mandatory)][long]$Hwnd)
    Initialize-PtMouseUtilsNative
    $r = [PtMouseUtilsNative]::GetRect($Hwnd)
    [pscustomobject]@{ Left = $r[0]; Top = $r[1]; Right = $r[2]; Bottom = $r[3]; Width = ($r[2] - $r[0]); Height = ($r[3] - $r[1]) }
}

function Invoke-PtMouseUtilsEdgeCross {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateSet('Left', 'Right', 'Top', 'Bottom')][string]$Edge,
        [ValidateRange(0, 254)][uint16]$HeldVk = 0,
        [switch]$HoldLeftButton,
        [long]$OwnedSurfaceHwnd = 0
    )
    if (-not (Get-Command Invoke-PtHeldKeys -ErrorAction Ignore)) { . "$PSScriptRoot\pt-sendinput-chord.ps1" }
    Initialize-PtMouseUtilsNative
    $scr = Get-PtMouseUtilsScreenMetrics
    if ($scr.MonitorCount -gt 1) {
        throw "Invoke-PtMouseUtilsEdgeCross supports single-monitor topologies only (detected MonitorCount=$($scr.MonitorCount)); use topology-aware outer-edge coordinates for multi-monitor runs."
    }
    $cx = [int]($scr.PrimaryWidth / 2)
    $cy = [int]($scr.PrimaryHeight / 2)
    $start = switch ($Edge) {
        'Left'   { @(120, $cy) }
        'Right'  { @(($scr.PrimaryWidth - 121), $cy) }
        'Top'    { @($cx, 120) }
        'Bottom' { @($cx, ($scr.PrimaryHeight - 121)) }
    }
    $inward = switch ($Edge) {
        'Left'   { @(2, 0) }
        'Right'  { @(-2, 0) }
        'Top'    { @(0, 2) }
        'Bottom' { @(0, -2) }
    }
    $outward = switch ($Edge) {
        'Left'   { @(-500, 0) }
        'Right'  { @(500, 0) }
        'Top'    { @(0, -500) }
        'Bottom' { @(0, 500) }
    }
    if ($HoldLeftButton) {
        if ($OwnedSurfaceHwnd -le 0) {
            throw 'HoldLeftButton requires -OwnedSurfaceHwnd targeting a verified owned window covering the drag path.'
        }
        $edgePoint = switch ($Edge) {
            'Left'   { @(0, $cy) }
            'Right'  { @(($scr.PrimaryWidth - 1), $cy) }
            'Top'    { @($cx, 0) }
            'Bottom' { @($cx, ($scr.PrimaryHeight - 1)) }
        }
        $oppositePoint = switch ($Edge) {
            'Left'   { @(($scr.PrimaryWidth - 1), $cy) }
            'Right'  { @(0, $cy) }
            'Top'    { @($cx, ($scr.PrimaryHeight - 1)) }
            'Bottom' { @($cx, 0) }
        }
        foreach ($pt in @($start, $edgePoint, $oppositePoint)) {
            $hit = [PtMouseUtilsNative]::GetRootWindowAtPoint($pt[0], $pt[1])
            if ($hit -ne $OwnedSurfaceHwnd) {
                throw "Drag path/landing point ($($pt[0]),$($pt[1])) hit root HWND $hit instead of owned surface $OwnedSurfaceHwnd."
            }
        }
    }
    $null = Move-PtMouseUtilsPointer -X $cx -Y $cy
    Start-Sleep -Milliseconds 35
    $null = Move-PtMouseUtilsPointer -X $start[0] -Y $start[1]
    Start-Sleep -Milliseconds 35

    $performCross = {
        $leftDown = $false
        $originalError = $null
        try {
            if ($HoldLeftButton) {
                $curPos = Get-PtMouseUtilsCursor
                if ([Math]::Abs($curPos.X - $start[0]) -gt 2 -or [Math]::Abs($curPos.Y - $start[1]) -gt 2) {
                    throw "Actual cursor position ($($curPos.X),$($curPos.Y)) does not match intended drag start ($($start[0]),$($start[1])); aborting button-down."
                }
                $hitNow = [PtMouseUtilsNative]::GetRootWindowAtPoint($curPos.X, $curPos.Y)
                if ($hitNow -ne $OwnedSurfaceHwnd) {
                    throw "Actual cursor point ($($curPos.X),$($curPos.Y)) hit root HWND $hitNow instead of owned surface $OwnedSurfaceHwnd before button-down."
                }
                $null = Invoke-PtMouseUtilsButton -Button Left -Action Down
                $leftDown = $true
                Start-Sleep -Milliseconds 40
            }
            $null = Move-PtMouseUtilsPointer -DeltaX $inward[0] -DeltaY $inward[1] -Steps 1 -DelayMs 0
            Start-Sleep -Milliseconds 30
            # Capture the immediate post-SendInput cursor position before RDP cursor-sync can echo/snap back.
            $res = Move-PtMouseUtilsPointer -DeltaX $outward[0] -DeltaY $outward[1] -Steps 1 -DelayMs 0
            $wrapped = switch ($Edge) {
                'Left'   { $res.X -ge ($scr.PrimaryWidth - 30) }
                'Right'  { $res.X -le 30 }
                'Top'    { $res.Y -ge ($scr.PrimaryHeight - 30) }
                'Bottom' { $res.Y -le 30 }
            }
            $clamped = switch ($Edge) {
                'Left'   { $res.X -le 30 }
                'Right'  { $res.X -ge ($scr.PrimaryWidth - 30) }
                'Top'    { $res.Y -le 30 }
                'Bottom' { $res.Y -ge ($scr.PrimaryHeight - 30) }
            }
            return [pscustomobject]@{
                Edge    = $Edge
                X       = $res.X
                Y       = $res.Y
                Wrapped = $wrapped
                Clamped = $clamped
            }
        } catch {
            $originalError = $_
            throw
        } finally {
            if ($leftDown) {
                try { $null = Invoke-PtMouseUtilsButton -Button Left -Action Up; Start-Sleep -Milliseconds 30 }
                catch {
                    if ($originalError) { $originalError.Exception.Data['DragUpCleanupFailure'] = $_.Exception.Message }
                    else { throw }
                }
            }
        }
    }

    if ($HeldVk -ne 0) {
        return (Invoke-PtHeldKeys -Keys @($HeldVk) -KeyDownDelayMilliseconds 40 -Action $performCross)
    }
    return (& $performCross)
}

function Get-PtClientAreaAnimationSnapshot {
    [CmdletBinding()]
    param()
    Initialize-PtMouseUtilsNative
    $val = [PtMouseUtilsNative]::GetClientAreaAnimation()
    [pscustomobject]@{
        RawValue      = $val
        OriginalValue = $val
        Enabled       = ($val -ne 0)
    }
}

function Set-PtClientAreaAnimation {
    [CmdletBinding()]
    param([Parameter(Mandatory)][bool]$Enabled)
    Initialize-PtMouseUtilsNative
    $ok = [PtMouseUtilsNative]::SetClientAreaAnimation($Enabled)
    $readback = [PtMouseUtilsNative]::GetClientAreaAnimation()
    [pscustomobject]@{
        Requested = $Enabled
        ApiOk     = $ok
        Current   = ($readback -ne 0)
        RawValue  = $readback
    }
}

function Restore-PtClientAreaAnimationSnapshot {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Snapshot)
    Set-PtClientAreaAnimation -Enabled ([bool]$Snapshot.Enabled)
}

function Restore-PtMouseUtilsSystemCursors {
    [CmdletBinding()]
    param()
    Initialize-PtMouseUtilsNative
    $ok = [PtMouseUtilsNative]::RestoreSystemCursors()
    $fp = Get-PtMouseUtilsCursorFingerprint
    [pscustomobject]@{ ApiOk = $ok; Fingerprint = $fp }
}

function Get-PtMouseUtilsPolicyOverride {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$SubModule)
    $policyPaths = @('HKLM:\SOFTWARE\Policies\PowerToys', 'HKCU:\SOFTWARE\Policies\PowerToys')
    foreach ($valueName in @("ConfigureEnabledUtility$SubModule", 'ConfigureGlobalUtilityEnabledState')) {
        $foundInScope = $false
        foreach ($regPath in $policyPaths) {
            if (-not (Test-Path -LiteralPath $regPath)) { continue }
            $item = Get-ItemProperty -LiteralPath $regPath -Name $valueName -ErrorAction SilentlyContinue
            if ($null -ne $item -and $null -ne $item.PSObject.Properties[$valueName]) {
                $foundInScope = $true
                $v = $item.$valueName
                if ($v -eq 0) { return [pscustomobject]@{ Configured = $true; Enabled = $false; Source = "$regPath\$valueName" } }
                if ($v -eq 1) { return [pscustomobject]@{ Configured = $true; Enabled = $true;  Source = "$regPath\$valueName" } }
                # Match src/common/utils/gpo.h: once HKLM has a readable value, do not consult HKCU for the same policy;
                # an unsupported value falls through to the next fallback (global policy or settings).
                break
            }
        }
        if ($foundInScope) { continue }
    }
    return [pscustomobject]@{ Configured = $false; Enabled = $null; Source = $null }
}

function Get-PtMouseUtilsSettingsBaseline {
    [CmdletBinding()]
    param(
        [string]$PowerToysDataRoot = "$env:LOCALAPPDATA\Microsoft\PowerToys"
    )
    $subModules = @('AutoHideCursor','CursorWrap','FindMyMouse','MouseButtonLock','MouseHighlighter','MouseJump','MousePointerCrosshairs')
    $shippedDefaults = @{
        AutoHideCursor         = $false
        CursorWrap             = $false
        FindMyMouse            = $true
        MouseButtonLock        = $false
        MouseHighlighter       = $true
        MouseJump              = $false
        MousePointerCrosshairs = $false
    }
    $generalPath = Join-Path $PowerToysDataRoot 'settings.json'
    $generalExists = [IO.File]::Exists($generalPath)
    $gen = if ($generalExists) { (Read-PtSharedFileText -Path $generalPath) | ConvertFrom-Json } else { $null }
    $enabled = @{}
    $enabledMeta = @{}
    $fileSnaps = @{}
    foreach ($m in $subModules) {
        $gpo = Get-PtMouseUtilsPolicyOverride -SubModule $m
        $hasKey = ($null -ne $gen) -and ($null -ne $gen.enabled) -and ($null -ne $gen.enabled.PSObject.Properties[$m])
        $explicitVal = if ($hasKey) { [bool]$gen.enabled.$m } else { $null }
        $effectiveVal = if ($gpo.Configured) { [bool]$gpo.Enabled } elseif ($hasKey) { $explicitVal } else { [bool]$shippedDefaults[$m] }
        $enabled[$m] = $effectiveVal
        $enabledMeta[$m] = [pscustomobject]@{
            Present     = $hasKey
            Explicit    = $explicitVal
            Effective   = $effectiveVal
            Default     = [bool]$shippedDefaults[$m]
            GpoOverride = $gpo
        }
        $p = Join-Path $PowerToysDataRoot "$m\settings.json"
        $fileSnaps[$m] = Get-PtFileSnapshot -Path $p
    }
    [pscustomobject]@{
        DataRoot        = $PowerToysDataRoot
        GeneralPath     = $generalPath
        GeneralExists   = $generalExists
        SubModules      = $subModules
        OriginalEnabled = $enabled
        EnabledMeta     = $enabledMeta
        FileSnapshots   = $fileSnaps
    }
}

function Get-PtMouseUtilsMapEntry {
    [CmdletBinding()]
    param($Map, [Parameter(Mandatory)][string]$Key)
    if ($null -eq $Map) { return [pscustomobject]@{ Found = $false; Value = $null } }
    if ($Map -is [System.Collections.IDictionary]) {
        if ($Map.Contains($Key)) { return [pscustomobject]@{ Found = $true; Value = $Map[$Key] } }
        return [pscustomobject]@{ Found = $false; Value = $null }
    }
    $prop = $Map.PSObject.Properties[$Key]
    if ($null -ne $prop) { return [pscustomobject]@{ Found = $true; Value = $prop.Value } }
    return [pscustomobject]@{ Found = $false; Value = $null }
}

function Test-PtMouseUtilsSettingsBaseline {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Baseline)
    $shippedDefaults = @{
        AutoHideCursor         = $false
        CursorWrap             = $false
        FindMyMouse            = $true
        MouseButtonLock        = $false
        MouseHighlighter       = $true
        MouseJump              = $false
        MousePointerCrosshairs = $false
    }
    $generalPath = if ($Baseline.PSObject.Properties['GeneralPath'] -and $Baseline.GeneralPath) {
        $Baseline.GeneralPath
    } else {
        Join-Path $Baseline.DataRoot 'settings.json'
    }
    $generalExists = [IO.File]::Exists($generalPath)
    $gen = if ($generalExists) { (Read-PtSharedFileText -Path $generalPath) | ConvertFrom-Json } else { $null }
    $mismatches = [System.Collections.Generic.List[string]]::new()
    foreach ($m in $Baseline.SubModules) {
        $gpo = Get-PtMouseUtilsPolicyOverride -SubModule $m
        $hasKey = ($null -ne $gen) -and ($null -ne $gen.enabled) -and ($null -ne $gen.enabled.PSObject.Properties[$m])
        $curEff = if ($gpo.Configured) { [bool]$gpo.Enabled } elseif ($hasKey) { [bool]$gen.enabled.$m } else { [bool]$shippedDefaults[$m] }
        $origEntry = Get-PtMouseUtilsMapEntry -Map $Baseline.OriginalEnabled -Key $m
        if (-not $origEntry.Found) {
            $mismatches.Add("Baseline is missing OriginalEnabled entry for $m")
        } else {
            $wantEff = [bool]$origEntry.Value
            if ($curEff -ne $wantEff) {
                $mismatches.Add("enabled.$m effective expected=$wantEff actual=$curEff (present=$hasKey gpo=$($gpo.Configured))")
            }
        }
        $metaEntry = Get-PtMouseUtilsMapEntry -Map $Baseline.EnabledMeta -Key $m
        if ($metaEntry.Found -and $null -ne $metaEntry.Value) {
            $meta = $metaEntry.Value
            if ([bool]$meta.Present -ne $hasKey) {
                $mismatches.Add("enabled.$m key presence expected=$($meta.Present) actual=$hasKey")
            } elseif ($hasKey -and ([bool]$gen.enabled.$m -ne [bool]$meta.Explicit)) {
                $mismatches.Add("enabled.$m explicit preference expected=$($meta.Explicit) actual=$([bool]$gen.enabled.$m)")
            }
        }
        $snapEntry = Get-PtMouseUtilsMapEntry -Map $Baseline.FileSnapshots -Key $m
        if (-not $snapEntry.Found -or $null -eq $snapEntry.Value) {
            $mismatches.Add("Baseline is missing FileSnapshots entry for $m")
            continue
        }
        $snap = $snapEntry.Value
        $p = $snap.path
        $existsNow = [IO.File]::Exists($p)
        if ($existsNow -ne [bool]$snap.exists) {
            $mismatches.Add("$m/settings.json exists expected=$($snap.exists) actual=$existsNow")
        } elseif ($existsNow) {
            $curB64 = [Convert]::ToBase64String((Read-PtSharedFileBytes -Path $p))
            if ($curB64 -cne $snap.base64) {
                $mismatches.Add("$m/settings.json bytes differ from baseline")
            }
        }
    }
    [pscustomobject]@{
        Matches    = ($mismatches.Count -eq 0)
        Mismatches = @($mismatches)
    }
}
