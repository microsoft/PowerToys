# scripts/pt-sendinput-chord.ps1
# Inject a global hotkey chord (e.g. Win+Shift+/) into the system input stream.
# Critical: INPUT struct MUST be cb=40 on x64 (with padding for the MOUSEINPUT union member).
# The common bug "Win+ hotkeys can't be injected" is a marshaling error producing 32-byte struct
# and SendInput returns 0 with GetLastError()==87 (ERROR_INVALID_PARAMETER).
#
# This SHOULD be a last resort. Prefer Named Events (Invoke-PtSharedEvent) when the module exposes one.
# Use this only for: (a) explicit hotkey-trigger verification tests, (b) modules without Named Events,
# (c) UI keystrokes inside an already-foreground window (use Send-KeyToHwnd via PostMessage instead
# for elevated -> non-elevated AppX, see references/guides/winapp-ui-testing.md).

if (-not ('PtChord' -as [type])) {
    Add-Type -TypeDefinition @'
        using System;
        using System.Runtime.InteropServices;
        using System.Collections.Generic;
        public static class PtChord {
            [StructLayout(LayoutKind.Sequential)]
            struct INPUT { public uint type; public KEYBDINPUT ki; public int pad1; public int pad2; } // pad to 40 bytes
            [StructLayout(LayoutKind.Sequential)]
            struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
            [DllImport("user32.dll", SetLastError=true)]
            static extern uint SendInput(uint n, INPUT[] p, int cb);
            [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
            const uint KEYUP = 0x0002;
            static INPUT K(ushort vk, bool up) {
                INPUT i=new INPUT(); i.type=1; i.ki.wVk=vk;
                bool extended = vk == 0x5B || vk == 0x5C || vk == 0xA3 || vk == 0xA5 ||
                    (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E;
                i.ki.dwFlags=(up?KEYUP:0) | (extended?1u:0u); return i;
            }
            public static uint Key(ushort key, bool up) {
                return SendInput(1, new INPUT[] { K(key, up) }, Marshal.SizeOf(typeof(INPUT)));
            }
            public static uint Chord(ushort[] mods, ushort key) {
                var l=new List<INPUT>();
                foreach(var m in mods) l.Add(K(m,false));
                l.Add(K(key,false)); l.Add(K(key,true));
                for(int i=mods.Length-1;i>=0;i--) l.Add(K(mods[i],true));
                var a=l.ToArray();
                return SendInput((uint)a.Length, a, Marshal.SizeOf(typeof(INPUT)));
            }
            public static uint Tap(ushort key) { return Chord(new ushort[0], key); }
        }
'@
}

# Common VK codes for chord mods:
#   LWIN=0x5B  RWIN=0x5C  CTRL=0x11  SHIFT=0x10  ALT=0x12
# Main key VKs:
#   0x08 Backspace 0x09 Tab 0x0D Enter 0x1B Escape 0x20 Space
#   0x25 Left 0x26 Up 0x27 Right 0x28 Down
#   0x30..0x39 0..9    0x41..0x5A A..Z

function Send-PtChord {
    <#
    .SYNOPSIS
    Inject a chord with configurable dwell. Throws on incomplete input; releases keys in finally.
    .EXAMPLE
    Send-PtChord -Mods 0x5B,0x10 -Key 0x43      # Win+Shift+C (Color Picker)
    Send-PtChord -Mods 0x5B,0x11 -Key 0x52      # Win+Ctrl+R (PowerOcr)
    Send-PtChord -Mods 0x5B,0xA4 -Key 0x20      # Win+Alt+Space (CmdPal default)
    Send-PtChord -Key 0x0D                       # plain Enter (no mods)
    #>
    [CmdletBinding()]
    param(
        [uint16[]]$Mods = @(),
        [Parameter(Mandatory)][ValidateRange(1,254)][uint16]$Key,
        [ValidateRange(0,5000)][int]$KeyDownMilliseconds = 0,
        [ValidateRange(0,1000)][int]$ModifierDelayMilliseconds = 0,
        [long]$Hwnd
    )
    if ($PSBoundParameters.ContainsKey('Hwnd')) {
        Assert-PtForegroundOrAbort -Hwnd $Hwnd
    }
    Invoke-PtHeldKeys -Keys @($Mods + $Key) -KeyDownDelayMilliseconds $ModifierDelayMilliseconds -Action {
        if ($KeyDownMilliseconds) { Start-Sleep -Milliseconds $KeyDownMilliseconds }
    }
    return 2 * ($Mods.Count + 1)
}

function Invoke-PtHeldKeys {
    <#
    .SYNOPSIS
    Hold keys during an observation, then release every injected key even if the action throws.
    .NOTES
    The action may change foreground (for example Win+1). Guard the initial HWND, not the result.
    Already-held keys are rejected so cleanup never releases a key owned by the user/outer scope.
    ReleaseOrder optionally supplies a permutation of Keys; default is reverse press order.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateCount(1,16)][uint16[]]$Keys,
        [Parameter(Mandatory)][scriptblock]$Action,
        [ValidateRange(0,1000)][int]$KeyDownDelayMilliseconds = 40,
        [long]$Hwnd,
        [ValidateCount(1,16)][uint16[]]$ReleaseOrder
    )
    if (@($Keys | Select-Object -Unique).Count -ne $Keys.Count -or @($Keys | Where-Object { $_ -lt 1 -or $_ -gt 254 }).Count) {
        throw 'Keys must be unique virtual-key codes in 1..254.'
    }
    if ($PSBoundParameters.ContainsKey('ReleaseOrder')) {
        if ($ReleaseOrder.Count -ne $Keys.Count -or @($ReleaseOrder | Select-Object -Unique).Count -ne $Keys.Count -or
            @($ReleaseOrder | Where-Object { $_ -notin $Keys }).Count) {
            throw 'ReleaseOrder must contain every pressed key exactly once.'
        }
        $releaseKeys = @($ReleaseOrder)
    } else {
        $releaseKeys = @($Keys)
        [array]::Reverse($releaseKeys)
    }
    foreach ($key in $Keys) {
        if (([PtChord]::GetAsyncKeyState($key) -band 0x8000) -ne 0) { throw "Key $key is already held; input aborted." }
    }
    if ($PSBoundParameters.ContainsKey('Hwnd')) { Assert-PtForegroundOrAbort -Hwnd $Hwnd }
    $down = [Collections.Generic.List[uint16]]::new()
    $releaseErrors = [Collections.Generic.List[string]]::new()
    $originalError = $null
    try {
        foreach ($key in $Keys) {
            if ([PtChord]::Key($key, $false) -ne 1) {
                throw "SendInput key-down $key failed (Win32=$([Runtime.InteropServices.Marshal]::GetLastWin32Error()))."
            }
            $down.Add($key)
            if ($KeyDownDelayMilliseconds) { Start-Sleep -Milliseconds $KeyDownDelayMilliseconds }
        }
        & $Action
    } catch {
        $originalError = $_
        throw
    } finally {
        foreach ($key in $releaseKeys) {
            if ($down.Contains($key) -and [PtChord]::Key($key, $true) -ne 1) { $releaseErrors.Add("Key-up $key failed") }
        }
        if ($releaseErrors.Count) {
            $message = "Input cleanup failed: $($releaseErrors -join '; ')"
            if ($originalError) {
                $originalError.Exception.Data['InputCleanupFailure'] = $message
                [Console]::Error.WriteLine($message)
            } else { throw $message }
        }
    }
}

function Wait-PtHotkeyAccepted {
    <#
    .SYNOPSIS
    After Send-PtChord, verify the PT runner saw it by tailing its log for the centralized-hook line.
    Returns the matching log line (if any) within $TimeoutSec.
    .EXAMPLE
    Send-PtChord -Mods 0x5B,0x10 -Key 0x43
    $line = Wait-PtHotkeyAccepted -ModuleHint 'Color' -TimeoutSec 3
    if (-not $line) { throw "Runner did not log hotkey invocation" }
    #>
    [CmdletBinding()]
    param([string]$ModuleHint = '', [int]$TimeoutSec = 3)
    $log = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\PowerToys\RunnerLogs" -Filter 'runner-log_*.log' -EA SilentlyContinue |
           Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $log) { return $null }
    $start = (Get-Date).AddSeconds(-2)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    do {
        $line = Get-Content $log.FullName -Tail 50 -EA SilentlyContinue |
                Where-Object { $_ -match 'hotkey is invoked from Centralized keyboard hook' -and ($ModuleHint -eq '' -or $_ -match $ModuleHint) } |
                Select-Object -Last 1
        if ($line) { return $line }
        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)
    return $null
}

function Initialize-PtTaskbarNative {
    if ('PtTaskbarNative' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
public static class PtTaskbarNative {
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO {
        public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags;
    }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT {
        public int dx, dy; public uint mouseData, dwFlags, time; public UIntPtr dwExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT {
        public ushort wVk, wScan; public uint dwFlags, time; public UIntPtr dwExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)] public struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }
    [StructLayout(LayoutKind.Explicit)] public struct UNION {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public UNION data; }
    [DllImport("user32.dll", SetLastError=true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError=true)] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    public static long PointWindow(int x, int y) {
        var previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
        if (previous==IntPtr.Zero) throw new Win32Exception();
        try {
            var hwnd=WindowFromPoint(new POINT { X=x, Y=y });
            if (hwnd==IntPtr.Zero) throw new InvalidOperationException("No window at the owned pointer target.");
            var root=GetAncestor(hwnd, 2);
            if (root==IntPtr.Zero) throw new InvalidOperationException("No root window at the owned pointer target.");
            return root.ToInt64();
        } finally {
            if (SetThreadDpiAwarenessContext(previous)==IntPtr.Zero) throw new Win32Exception();
        }
    }
    public static RECT PrimaryMonitor(long hwnd) {
        var info=new MONITORINFO(); info.cbSize=(uint)Marshal.SizeOf<MONITORINFO>();
        var monitor=MonitorFromWindow(new IntPtr(hwnd), 0);
        if (monitor==IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) throw new Win32Exception();
        if ((info.dwFlags & 1)==0) throw new InvalidOperationException("Taskbar is not on the primary monitor.");
        return info.rcMonitor;
    }
    public static int NormalizePixel(int coordinate, int origin, int extent) {
        long offset=(long)coordinate-origin;
        if (extent<1 || extent>65536 || offset<0 || offset>=extent)
            throw new ArgumentOutOfRangeException(nameof(coordinate), "Physical pixel is not exactly addressable on this virtual desktop.");
        // Aim inside the pixel's normalized cell, not at a boundary between pixels.
        return (int)((offset*65536L+32768L)/extent);
    }
    public static bool RightButtonDown() { return (GetAsyncKeyState(2) & 0x8000) != 0; }
    public static bool LeftButtonDown() { return (GetAsyncKeyState(1) & 0x8000) != 0; }
    public static uint Mouse(string kind, int x, int y) {
        if (IntPtr.Size!=8 || Marshal.SizeOf<INPUT>()!=40)
            throw new PlatformNotSupportedException("Native mouse input requires the 40-byte x64/ARM64 INPUT ABI.");
        var input=new INPUT();
        if (kind=="WheelUp" || kind=="WheelDown") {
            input.data.mi.dwFlags=0x0800;
            input.data.mi.mouseData=kind=="WheelUp" ? 120u : unchecked((uint)-120);
            return SendInput(1, new[] {input}, Marshal.SizeOf<INPUT>());
        }
        if (kind=="Down" || kind=="Up" || kind=="RightDown" || kind=="RightUp" || kind=="MiddleDown" || kind=="MiddleUp") {
            input.data.mi.dwFlags=kind=="Down" ? 0x0002u : kind=="Up" ? 0x0004u : kind=="RightDown" ? 0x0008u : kind=="RightUp" ? 0x0010u : kind=="MiddleDown" ? 0x0020u : 0x0040u;
            return SendInput(1, new[] {input}, Marshal.SizeOf<INPUT>());
        }
        if (kind=="MoveRelative") {
            var prevRel=SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (prevRel==IntPtr.Zero) throw new Win32Exception();
            try {
                input.data.mi.dx=x;
                input.data.mi.dy=y;
                input.data.mi.dwFlags=0x0001u;
                return SendInput(1, new[] {input}, Marshal.SizeOf<INPUT>());
            } finally {
                if (SetThreadDpiAwarenessContext(prevRel)==IntPtr.Zero) throw new Win32Exception();
            }
        }
        if (kind!="Move") throw new ArgumentException("Unknown mouse operation.");
        var previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
        if (previous==IntPtr.Zero) throw new Win32Exception();
        try {
            int left=GetSystemMetrics(76), top=GetSystemMetrics(77);
            int width=GetSystemMetrics(78), height=GetSystemMetrics(79);
            if (width<=1 || height<=1 || x<left || y<top || x>=left+width || y>=top+height)
                throw new InvalidOperationException("Pointer endpoint is outside the physical virtual desktop.");
            input.data.mi.dx=NormalizePixel(x, left, width);
            input.data.mi.dy=NormalizePixel(y, top, height);
            input.data.mi.dwFlags=0xC001;
            return SendInput(1, new[] {input}, Marshal.SizeOf<INPUT>());
        } finally {
            if (SetThreadDpiAwarenessContext(previous)==IntPtr.Zero) throw new Win32Exception();
        }
    }
}
'@
}

function Get-PtTaskbarPointer {
    $point = [PtDesktop+POINT]::new()
    if (-not [PtDesktop]::GetCursorPos([ref]$point)) { throw 'Cannot observe physical pointer.' }
    $point
}

function Send-PtTaskbarMouse {
    param([ValidateSet('Move','MoveRelative','Down','Up','RightDown','RightUp','MiddleDown','MiddleUp','WheelUp','WheelDown')][string]$Kind,[int]$X,[int]$Y)
    Initialize-PtTaskbarNative
    [PtTaskbarNative]::Mouse($Kind, $X, $Y)
}
