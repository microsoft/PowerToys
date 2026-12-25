#requires -Version 7.2
<#
.SYNOPSIS
Mouse Utilities verification helpers: DPI-aware SendInput pointer/button/key gestures, pixel blending,
overlay/preview window probes, Mouse Button Lock state checks, Auto Hide Cursor bitmap fingerprints,
and paired client-area animation / settings baselines.
.NOTES
Dot-sourced helper library only. Defers Add-Type until invoked. Returns structured observations and
restoration receipts; never emits PASS/FAIL verdicts or terminates unowned processes.
#>

function Initialize-PtMouseUtilsNative {
    [CmdletBinding()]
    param()
    if ('PtMouseUtilsNative' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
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

    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32.dll")] public static extern uint GetPixel(IntPtr hdc, int nXPos, int nYPos);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int nIndex);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
    [DllImport("user32.dll", EntryPoint="SystemParametersInfoW", SetLastError=true)]
    public static extern bool GetSpiInt(uint uiAction, uint uiParam, ref int pvParam, uint fWinIni);
    [DllImport("user32.dll", EntryPoint="SystemParametersInfoW", SetLastError=true)]
    public static extern bool SetSpiPtr(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);
    [DllImport("user32.dll")] public static extern IntPtr LoadCursorW(IntPtr hInst, IntPtr id);
    [DllImport("user32.dll")] public static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
    [DllImport("gdi32.dll")] public static extern int GetObjectW(IntPtr h, int c, out BITMAP bm);
    [DllImport("gdi32.dll")] public static extern int GetBitmapBits(IntPtr hbmp, int cbBuffer, byte[] lpvBits);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);

    public static void EnsurePerMonitorV2() { SetThreadDpiAwarenessContext(new IntPtr(-4)); }

    public static int[] GetScreenMetrics() {
        EnsurePerMonitorV2();
        return new int[] {
            GetSystemMetrics(0),  // CXSCREEN
            GetSystemMetrics(1),  // CYSCREEN
            GetSystemMetrics(76), // XVIRTUALSCREEN
            GetSystemMetrics(77), // YVIRTUALSCREEN
            GetSystemMetrics(78), // CXVIRTUALSCREEN
            GetSystemMetrics(79), // CYVIRTUALSCREEN
            GetSystemMetrics(80)  // CMONITORS
        };
    }

    public static int[] GetCursor() {
        EnsurePerMonitorV2();
        POINT p;
        GetCursorPos(out p);
        return new int[] { p.X, p.Y };
    }

    public static uint MoveAbsolute(int x, int y) {
        EnsurePerMonitorV2();
        int vx = GetSystemMetrics(76);
        int vy = GetSystemMetrics(77);
        int vw = Math.Max(1, GetSystemMetrics(78) - 1);
        int vh = Math.Max(1, GetSystemMetrics(79) - 1);
        int nx = (int)Math.Round(((x - vx) * 65535.0) / vw);
        int ny = (int)Math.Round(((y - vy) * 65535.0) / vh);
        var inp = new INPUT[1];
        inp[0].type = INPUT_MOUSE;
        inp[0].u.mi.dx = nx;
        inp[0].u.mi.dy = ny;
        inp[0].u.mi.dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;
        return SendInput(1, inp, Marshal.SizeOf<INPUT>());
    }

    public static uint MoveRelative(int dx, int dy, int steps, int delayMs) {
        EnsurePerMonitorV2();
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
            sent += SendInput(1, inp, Marshal.SizeOf<INPUT>());
            if (delayMs > 0 && i < steps) Thread.Sleep(delayMs);
        }
        return sent;
    }

    public static uint SendMouseFlag(uint flag) {
        EnsurePerMonitorV2();
        var inp = new INPUT[1];
        inp[0].type = INPUT_MOUSE;
        inp[0].u.mi.dwFlags = flag;
        return SendInput(1, inp, Marshal.SizeOf<INPUT>());
    }

    public static uint SendKey(ushort vk, bool keyUp, bool extended) {
        var inp = new INPUT[1];
        inp[0].type = INPUT_KEYBOARD;
        inp[0].u.ki.wVk = vk;
        inp[0].u.ki.dwFlags = (keyUp ? KEYEVENTF_KEYUP : 0) | (extended ? KEYEVENTF_EXTENDEDKEY : 0);
        return SendInput(1, inp, Marshal.SizeOf<INPUT>());
    }

    public static uint TapKey(ushort vk, bool extended, int holdMs) {
        uint s = SendKey(vk, false, extended);
        if (holdMs > 0) Thread.Sleep(holdMs);
        s += SendKey(vk, true, extended);
        return s;
    }

    public static int[] GetPixelRgb(int x, int y) {
        EnsurePerMonitorV2();
        IntPtr hdc = GetDC(IntPtr.Zero);
        try {
            uint c = GetPixel(hdc, x, y);
            return new int[] { (int)(c & 0xFF), (int)((c >> 8) & 0xFF), (int)((c >> 16) & 0xFF) };
        } finally {
            ReleaseDC(IntPtr.Zero, hdc);
        }
    }

    public static bool IsCloaked(long hwnd) {
        int cloaked = 0;
        int hr = DwmGetWindowAttribute(new IntPtr(hwnd), 14, out cloaked, sizeof(int));
        return hr == 0 && cloaked != 0;
    }

    public static int[] GetRect(long hwnd) {
        EnsurePerMonitorV2();
        RECT r;
        GetWindowRect(new IntPtr(hwnd), out r);
        return new int[] { r.Left, r.Top, r.Right, r.Bottom };
    }

    public static bool IsKeyDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

    public static int GetClientAreaAnimation() {
        int val = 0;
        if (!GetSpiInt(0x1042, 0, ref val, 0)) throw new InvalidOperationException("SPI_GETCLIENTAREAANIMATION failed.");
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
        ICONINFO ii;
        if (!GetIconInfo(hCur, out ii)) return new int[] { -1, -1, -1, -1, 0 };
        try {
            int nonFFAnd = 0, nonZeroXor = 0, totalMask = 0, nonZeroColor = 0, totalColor = 0;
            bool isMonochrome = (ii.hbmColor == IntPtr.Zero);
            if (ii.hbmMask != IntPtr.Zero) {
                BITMAP bm;
                GetObjectW(ii.hbmMask, Marshal.SizeOf<BITMAP>(), out bm);
                totalMask = bm.bmWidthBytes * bm.bmHeight;
                byte[] buf = new byte[totalMask];
                GetBitmapBits(ii.hbmMask, totalMask, buf);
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
                GetObjectW(ii.hbmColor, Marshal.SizeOf<BITMAP>(), out bm);
                totalColor = bm.bmWidthBytes * bm.bmHeight;
                byte[] buf = new byte[totalColor];
                GetBitmapBits(ii.hbmColor, totalColor, buf);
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
    $sent = if ($PSCmdlet.ParameterSetName -eq 'Absolute') {
        [PtMouseUtilsNative]::MoveAbsolute($X, $Y)
    } else {
        [PtMouseUtilsNative]::MoveRelative($DeltaX, $DeltaY, $Steps, $DelayMs)
    }
    $pos = [PtMouseUtilsNative]::GetCursor()
    [pscustomobject]@{ Sent = [int]$sent; X = $pos[0]; Y = $pos[1] }
}

function Invoke-PtMouseUtilsButton {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateSet('Left', 'Right', 'Middle')][string]$Button,
        [Parameter(Mandatory)][ValidateSet('Down', 'Up', 'Click')][string]$Action,
        [ValidateRange(0, 5000)][int]$HoldMs = 40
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
    $sent = 0
    if ($Action -eq 'Down') {
        $sent = [PtMouseUtilsNative]::SendMouseFlag($downFlag)
    } elseif ($Action -eq 'Up') {
        $sent = [PtMouseUtilsNative]::SendMouseFlag($upFlag)
    } else {
        $sent = [PtMouseUtilsNative]::SendMouseFlag($downFlag)
        if ($HoldMs -gt 0) { Start-Sleep -Milliseconds $HoldMs }
        $sent += [PtMouseUtilsNative]::SendMouseFlag($upFlag)
    }
    [pscustomobject]@{ Button = $Button; Action = $Action; Sent = [int]$sent }
}

function Send-PtMouseUtilsKeyAction {
    [CmdletBinding(DefaultParameterSetName = 'Tap')]
    param(
        [Parameter(Mandatory, ParameterSetName = 'Tap')]
        [Parameter(Mandatory, ParameterSetName = 'DoubleTap')]
        [Parameter(Mandatory, ParameterSetName = 'Chord')]
        [uint16]$Key,
        [Parameter(ParameterSetName = 'Tap')]
        [Parameter(ParameterSetName = 'DoubleTap')]
        [switch]$Extended,
        [Parameter(Mandatory, ParameterSetName = 'DoubleTap')][switch]$DoubleTap,
        [Parameter(ParameterSetName = 'DoubleTap')][ValidateRange(20, 1000)][int]$GapMs = 120,
        [Parameter(Mandatory, ParameterSetName = 'Chord')][uint16[]]$Modifiers,
        [ValidateRange(10, 500)][int]$HoldMs = 35
    )
    Initialize-PtMouseUtilsNative
    $sent = 0
    if ($PSCmdlet.ParameterSetName -eq 'Tap') {
        $sent = [PtMouseUtilsNative]::TapKey($Key, $Extended.IsPresent, $HoldMs)
    } elseif ($PSCmdlet.ParameterSetName -eq 'DoubleTap') {
        $sent = [PtMouseUtilsNative]::TapKey($Key, $Extended.IsPresent, $HoldMs)
        Start-Sleep -Milliseconds $GapMs
        $sent += [PtMouseUtilsNative]::TapKey($Key, $Extended.IsPresent, $HoldMs)
    } else {
        foreach ($m in $Modifiers) {
            $ext = ($m -eq 0x5B -or $m -eq 0x5C -or $m -eq 0xA3 -or $m -eq 0xA5)
            $sent += [PtMouseUtilsNative]::SendKey($m, $false, $ext)
            Start-Sleep -Milliseconds 25
        }
        try {
            $sent += [PtMouseUtilsNative]::TapKey($Key, $false, $HoldMs)
            Start-Sleep -Milliseconds 25
        } finally {
            for ($i = $Modifiers.Count - 1; $i -ge 0; $i--) {
                $m = $Modifiers[$i]
                $ext = ($m -eq 0x5B -or $m -eq 0x5C -or $m -eq 0xA3 -or $m -eq 0xA5)
                $sent += [PtMouseUtilsNative]::SendKey($m, $true, $ext)
                Start-Sleep -Milliseconds 20
            }
        }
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
        [Parameter(Mandatory)][ValidateSet('FindMyMouse', 'MouseHighlighter', 'MousePointerCrosshairs', 'MouseJump')][string]$SubModule
    )
    Initialize-PtMouseUtilsNative
    if ($SubModule -eq 'MouseJump') {
        $procs = @(Get-Process 'PowerToys.MouseJump.WinUI3' -ErrorAction SilentlyContinue)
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
            SubModule      = $SubModule
            ProcessCount   = $procs.Count
            ProcessIds     = @($procs | ForEach-Object Id)
            WindowCount    = $wins.Count
            Visible        = ($vis.Count -gt 0)
            VisibleHwnd    = if ($vis.Count -gt 0) { [long]$vis[0].hwnd } else { 0L }
            VisibleBounds  = $bounds
        }
    }
    $wins = @(Get-PtNativeWindow -ClassName $SubModule)
    $vis = @($wins | Where-Object {
        [PtMouseUtilsNative]::IsWindowVisible([IntPtr]$_.hwnd) -and -not [PtMouseUtilsNative]::IsCloaked($_.hwnd)
    })
    [pscustomobject]@{
        SubModule    = $SubModule
        WindowCount  = $wins.Count
        Visible      = ($vis.Count -gt 0)
        VisibleHwnd  = if ($vis.Count -gt 0) { [long]$vis[0].hwnd } else { 0L }
    }
}

function Get-PtMouseUtilsButtonLockState {
    [CmdletBinding()]
    param()
    Initialize-PtMouseUtilsNative
    [pscustomobject]@{
        LeftDown   = [PtMouseUtilsNative]::IsKeyDown(0x01)
        RightDown  = [PtMouseUtilsNative]::IsKeyDown(0x02)
        MiddleDown = [PtMouseUtilsNative]::IsKeyDown(0x04)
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
        [uint16]$HeldVk = 0,
        [switch]$HoldLeftButton
    )
    Initialize-PtMouseUtilsNative
    $scr = Get-PtMouseUtilsScreenMetrics
    $cx = [int]($scr.PrimaryWidth / 2)
    $cy = [int]($scr.PrimaryHeight / 2)
    $null = Move-PtMouseUtilsPointer -X $cx -Y $cy
    Start-Sleep -Milliseconds 35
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
    $null = Move-PtMouseUtilsPointer -X $start[0] -Y $start[1]
    Start-Sleep -Milliseconds 35
    if ($HeldVk -ne 0) {
        [void][PtMouseUtilsNative]::SendKey($HeldVk, $false, $false)
        Start-Sleep -Milliseconds 40
    }
    if ($HoldLeftButton) {
        $null = Invoke-PtMouseUtilsButton -Button Left -Action Down
        Start-Sleep -Milliseconds 40
    }
    try {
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
        [pscustomobject]@{
            Edge    = $Edge
            X       = $res.X
            Y       = $res.Y
            Wrapped = $wrapped
            Clamped = $clamped
        }
    } finally {
        if ($HoldLeftButton) { $null = Invoke-PtMouseUtilsButton -Button Left -Action Up; Start-Sleep -Milliseconds 30 }
        if ($HeldVk -ne 0) { [void][PtMouseUtilsNative]::SendKey($HeldVk, $true, $false); Start-Sleep -Milliseconds 30 }
    }
}

function Get-PtClientAreaAnimationSnapshot {
    [CmdletBinding()]
    param()
    Initialize-PtMouseUtilsNative
    $val = [PtMouseUtilsNative]::GetClientAreaAnimation()
    [pscustomobject]@{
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

function Get-PtMouseUtilsSettingsBaseline {
    [CmdletBinding()]
    param(
        [string]$PowerToysDataRoot = "$env:LOCALAPPDATA\Microsoft\PowerToys"
    )
    $subModules = @('AutoHideCursor','CursorWrap','FindMyMouse','MouseButtonLock','MouseHighlighter','MouseJump','MousePointerCrosshairs')
    $gen = Get-PtSettings
    $enabled = @{}
    $fileSnaps = @{}
    foreach ($m in $subModules) {
        $enabled[$m] = [bool]$gen.enabled.$m
        $p = Join-Path $PowerToysDataRoot "$m\settings.json"
        $fileSnaps[$m] = Get-PtFileSnapshot -Path $p
    }
    [pscustomobject]@{
        DataRoot        = $PowerToysDataRoot
        SubModules      = $subModules
        OriginalEnabled = $enabled
        FileSnapshots   = $fileSnaps
    }
}

function Test-PtMouseUtilsSettingsBaseline {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Baseline)
    $gen = Get-PtSettings
    $mismatches = [System.Collections.Generic.List[string]]::new()
    foreach ($m in $Baseline.SubModules) {
        $curEn = [bool]$gen.enabled.$m
        $wantEn = [bool]$Baseline.OriginalEnabled[$m]
        if ($curEn -ne $wantEn) {
            $mismatches.Add("enabled.$m expected=$wantEn actual=$curEn")
        }
        $snap = $Baseline.FileSnapshots[$m]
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
