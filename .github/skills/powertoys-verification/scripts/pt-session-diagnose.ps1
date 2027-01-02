# pt-session-diagnose.ps1
# Diagnose whether the current shell can drive interactive PowerToys tests.
# Tells you in one go: am I on the active console session, can I see foreground windows,
# and can I use Shell COM. If not, prints the exact psexec mitigation command.

# Guard Add-Type so this script can be dot-sourced / re-run in the same session without
# throwing "type already exists" on the second invocation.
if (-not ('WTS' -as [type])) {
    Add-Type 'using System; using System.Runtime.InteropServices;
public class WTS { [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId(); }
public class FG  { [DllImport("user32.dll")]   public static extern IntPtr GetForegroundWindow(); }'
}

Write-Host "--- Logged-on users + sessions ---" -ForegroundColor Cyan
quser 2>&1

Write-Host "`n--- This shell's session ---" -ForegroundColor Cyan
$me = [Diagnostics.Process]::GetCurrentProcess()
"  PID:     $($me.Id)"
"  Session: $($me.SessionId)"

Write-Host "`n--- Console Explorer session(s) ---" -ForegroundColor Cyan
$exps = Get-Process explorer -ErrorAction SilentlyContinue
if ($exps) {
    $exps | Select-Object Id, SessionId, @{N='StartTime';E={$_.StartTime}} | Format-Table -AutoSize
} else {
    Write-Host "  (no explorer.exe running)" -ForegroundColor Yellow
}

Write-Host "`n--- Windows active console + foreground + Shell COM ---" -ForegroundColor Cyan
$activeConsole = [WTS]::WTSGetActiveConsoleSessionId()
$fg = [FG]::GetForegroundWindow()
$shellOk = $false
try { @((New-Object -ComObject Shell.Application).Windows()).Count | Out-Null; $shellOk = $true } catch {}
"  WTSGetActiveConsoleSessionId() = $activeConsole"
"  GetForegroundWindow()          = $fg"
"  Shell.Application available    = $shellOk"

Write-Host "`n--- Input method / TSF profile ---" -ForegroundColor Cyan
try {
    if (-not (Get-Command Get-PtInputMethodState -ErrorAction Ignore)) {
        . "$PSScriptRoot\pt-input-layout.ps1"
    }
    $fgTarget = if ($fg -ne [IntPtr]::Zero) { Get-PtWindowIdentity -Hwnd $fg.ToInt64() } else { $null }
    $ime = Get-PtInputMethodState -Target $fgTarget
    $tsfLabel = if ($ime.TsfProfile) {
        "$($ime.TsfProfile.Kind) lang=0x$($ime.TsfProfile.LangId.ToString('X4')) clsid=$($ime.TsfProfile.Clsid)"
    } else { 'unavailable' }
    "  Foreground HKL                 = $($ime.TargetLayoutHex)"
    "  Active TSF profile             = $tsfLabel"
    "  en-US (0409:00000409) enabled  = $($ime.EnglishUsAvailable)"
    if ($ime.IsTipActive) {
        Write-Host "  NOTE - A TSF IME (TIP) is active; Latin-letter UI tests (e.g. Quick Accent in Notepad) can use Set-PtInputProfile / Restore-PtKeyboardLayoutSnapshot when en-US is enabled." -ForegroundColor Yellow
    }
} catch {
    Write-Host "  Input method probe unavailable: $($_.Exception.Message)" -ForegroundColor Yellow
}

Write-Host "`n--- Displays & DPI scaling ---" -ForegroundColor Cyan
try {
    Add-Type -AssemblyName System.Windows.Forms
    if (-not ('PtDiagDpi' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PtDiagDpi {
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr hmon, int dpiType, out uint dpiX, out uint dpiY);
    public static uint GetMonitorDpi(int cx, int cy) {
        var pt = new POINT { X = cx, Y = cy };
        IntPtr hm = MonitorFromPoint(pt, 2);
        uint dx = 96, dy = 96;
        if (hm != IntPtr.Zero && GetDpiForMonitor(hm, 0, out dx, out dy) == 0 && dx > 0) return dx;
        return 96;
    }
}
'@
    }
    $prevDpiCtx = [PtDiagDpi]::SetThreadDpiAwarenessContext([IntPtr](-4))
    try {
        $screens = @([System.Windows.Forms.Screen]::AllScreens)
        "  Monitor count                  = $($screens.Count)"
        $non100 = $false
        foreach ($s in $screens) {
            $cx = [int]($s.Bounds.Left + $s.Bounds.Width / 2)
            $cy = [int]($s.Bounds.Top + $s.Bounds.Height / 2)
            $dpi = [PtDiagDpi]::GetMonitorDpi($cx, $cy)
            $pct = [int][Math]::Round($dpi * 100.0 / 96.0)
            if ($pct -ne 100) { $non100 = $true }
            $pri = if ($s.Primary) { ' [Primary]' } else { '' }
            "  Display $($s.DeviceName)$pri = $($s.Bounds.Width)x$($s.Bounds.Height) @ ${pct}% ($dpi DPI)"
        }
        if ($non100) {
            Write-Host "  NOTE - Non-100% scaling detected: UIA/winapp returns physical pixels; use [PtDesktop]::SetCursorPos or SetThreadDpiAwarenessContext(-4) for custom P/Invoke mouse/rect calls." -ForegroundColor Yellow
        }
    } finally {
        if ($prevDpiCtx -ne [IntPtr]::Zero) { [void][PtDiagDpi]::SetThreadDpiAwarenessContext($prevDpiCtx) }
    }
} catch {
    Write-Host "  Display/DPI probe unavailable: $($_.Exception.Message)" -ForegroundColor Yellow
}

Write-Host "`n--- PowerToys process isolation ---" -ForegroundColor Cyan
try {
    $ptProcs = @(Get-Process -ErrorAction SilentlyContinue | Where-Object {
        ($_.ProcessName -eq 'PowerToys' -or $_.ProcessName -like 'PowerToys.*') -and $_.SessionId -eq $me.SessionId
    })
    $runners = @($ptProcs | Where-Object { $_.ProcessName -eq 'PowerToys' })
    if ($runners.Count -eq 0) {
        "  PowerToys Runner               = not running in session $($me.SessionId)"
        if ($ptProcs.Count -gt 0) {
            Write-Host "  WARN - $($ptProcs.Count) orphaned/unverified PowerToys module process(es) remain without Runner (can compete on settings.json):" -ForegroundColor Yellow
            foreach ($p in $ptProcs) {
                $pp = try { $p.MainModule.FileName } catch { '<unreadable path>' }
                Write-Host "    PID $($p.Id) ($($p.ProcessName): $pp)" -ForegroundColor Yellow
            }
        }
    } else {
        $runnerPath = try { $runners[0].MainModule.FileName } catch { $null }
        $runnerDir = if ($runnerPath) { [IO.Path]::GetDirectoryName($runnerPath).TrimEnd('\') + '\' } else { $null }
        "  PowerToys Runner               = PID $($runners[0].Id) ($runnerPath)"
        if ($runners.Count -gt 1) {
            Write-Host "  WARN - Multiple PowerToys Runner processes detected in session $($me.SessionId): $(($runners.Id) -join ', ')" -ForegroundColor Yellow
        }
        $foreign = @()
        $unreadable = @()
        foreach ($p in $ptProcs) {
            $pp = try { $p.MainModule.FileName } catch { $null }
            if (-not $pp) { $unreadable += $p.Id; continue }
            if ($runnerDir -and -not $pp.StartsWith($runnerDir, [StringComparison]::OrdinalIgnoreCase)) {
                $foreign += "PID $($p.Id) ($($p.ProcessName): $pp)"
            }
        }
        if (-not $runnerDir -or $unreadable.Count) {
            Write-Host "  WARN - Install isolation unverified: Runner directory '$runnerDir'; unreadable process paths (PIDs): $($unreadable -join ', ')" -ForegroundColor Yellow
        }
        if ($foreign.Count -gt 0) {
            Write-Host "  WARN - Out-of-install PowerToys process(es) detected (can compete on settings.json in a rewrite loop!):" -ForegroundColor Yellow
            foreach ($line in $foreign) { Write-Host "    $line" -ForegroundColor Yellow }
        } elseif ($runnerDir -and -not $unreadable.Count) {
            "  Out-of-install PT processes    = 0 (all $($ptProcs.Count) processes match Runner dir)"
        }
    }
} catch {
    Write-Host "  PowerToys process probe unavailable: $($_.Exception.Message)" -ForegroundColor Yellow
}

Write-Host "`n--- Verdict ---" -ForegroundColor Cyan
$consoleSession = ($exps | Select-Object -First 1).SessionId
if ($me.SessionId -eq $consoleSession -and $fg -ne 0 -and $shellOk) {
    Write-Host "  PASS - this shell can drive interactive PowerToys tests." -ForegroundColor Green
} elseif ($me.SessionId -eq $consoleSession -and $fg -eq 0) {
    Write-Host "  WARN - same session as explorer but no foreground (workstation locked?). Unlock and re-run." -ForegroundColor Yellow
} elseif (-not $shellOk) {
    Write-Host "  FAIL - Shell COM unavailable (likely Session 0 / service context). Very few tests possible." -ForegroundColor Red
} else {
    Write-Host "  FAIL - shell in Session $($me.SessionId), console explorer in Session $consoleSession. Input injection denied." -ForegroundColor Red
    Write-Host "         Mitigation: relaunch in the console session with:" -ForegroundColor Yellow
    Write-Host "         psexec -accepteula -h -i $consoleSession -s pwsh.exe" -ForegroundColor Yellow
}
