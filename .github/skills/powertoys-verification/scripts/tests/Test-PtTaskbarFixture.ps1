#requires -Version 7.2
<#
.SYNOPSIS
Offline contract acceptance for pt-shortcut-guide-taskbar.ps1 (slot discovery & Win+N routing).
No UI, registry, native input, processes or network are driven.
#>
param([string]$Workspace = (Join-Path $env:TEMP "pt-taskbar-offline-$([Guid]::NewGuid().ToString('N'))"))
$ErrorActionPreference = 'Stop'
if (('PtChord' -as [type]) -or ('PtDesktop' -as [type]) -or ('PtFg' -as [type])) {
    throw 'Run this offline suite in a fresh pwsh process.'
}
Add-Type @'
using System.Collections.Generic;
public static class PtDesktop {}
public static class PtFg {}
public static class PtChord {
    public static HashSet<int> Held = new HashSet<int>();
    public static List<string> Events = new List<string>();
    public static int FailDown, FailUp, LastDigitKey;
    public static short GetAsyncKeyState(int key) { return Held.Contains(key) ? unchecked((short)0x8000) : (short)0; }
    public static uint Key(ushort key, bool up) {
        Events.Add((up ? "Up:" : "Down:") + key);
        if (up) {
            if (key == FailUp) return 0;
            Held.Remove(key);
        } else {
            if (key == FailDown) return 0;
            Held.Add(key);
            if (key >= 0x30 && key <= 0x39) LastDigitKey = key;
        }
        return 1;
    }
}
'@
. "$PSScriptRoot\..\pt-shortcut-guide-taskbar.ps1"
if (Test-Path -LiteralPath $Workspace) { throw 'Use a new test workspace.' }
[IO.Directory]::CreateDirectory($Workspace) | Out-Null
$Workspace = [IO.Path]::GetFullPath($Workspace)
$results = [Collections.Generic.List[object]]::new()
function Require([bool]$Value,[string]$Message) { if (-not $Value) { throw $Message } }
function Reject([scriptblock]$Body,[string]$Pattern) {
    try { & $Body | Out-Null }
    catch { if ($_.Exception.Message -notmatch $Pattern) { throw }; return $_ }
    throw "Expected rejection: $Pattern"
}
function Check([string]$Name,[scriptblock]$Body) {
    try { & $Body | Out-Null; $results.Add([pscustomobject]@{ Name = $Name; Status = 'PASS' }) }
    catch { $results.Add([pscustomobject]@{ Name = $Name; Status = 'FAIL'; Error = $_.Exception.Message; Stack = $_.ScriptStackTrace }); throw }
    finally { ConvertTo-Json -InputObject @($results) -Depth 8 | Set-Content -LiteralPath "$Workspace\results.json" }
}

$taskbar = [pscustomobject]@{ hwnd = 90; processId = 900; processStartTicks = 9000; className = 'Shell_TrayWnd' }
$originWindow = [pscustomobject]@{ hwnd = 10; processId = 100; processStartTicks = 1000; className = 'UserWindow' }
$ownedWindow = [pscustomobject]@{ hwnd = 20; processId = 200; processStartTicks = 2000; className = 'Notepad' }
$guideWindow = [pscustomobject]@{ hwnd = 30; processId = 300; processStartTicks = 3000; className = 'WinUIDesktopWin32WindowClass' }

$fake = @{
    Apps = @(); Foreground = $originWindow; ValidHwnds = @(10,20,30,90)
    RouteTarget = $ownedWindow; RouteSucceeds = $true; ReleaseWinDuringRoute = $false
}
function New-FakeSurface([object[]]$Apps, $Rect = $null, $Monitor = $null, $Bar = $null) {
    [pscustomobject]@{
        Taskbar = if ($Bar) { $Bar } else { $taskbar }
        Rect = if ($Rect) { $Rect } else { [pscustomobject]@{ Left = 0; Top = 1032; Right = 1920; Bottom = 1080 } }
        Monitor = if ($Monitor) { $Monitor } else { [pscustomobject]@{ Left = 0; Top = 0; Right = 1920; Bottom = 1080 } }
        Apps = $Apps
    }
}
function New-AppSlots([string[]]$Ids) {
    $list = @()
    for ($i = 0; $i -lt $Ids.Count; $i++) {
        $list += [pscustomobject]@{ AutomationId = "Appid: $($Ids[$i])"; Offscreen = $false; X = 200 + ($i * 60); Y = 1034; Width = 48; Height = 44 }
    }
    $list
}
function Reset-Fake {
    [PtChord]::Held.Clear(); [PtChord]::Events.Clear(); [PtChord]::FailDown = 0; [PtChord]::FailUp = 0; [PtChord]::LastDigitKey = 0
    $fake.Apps = New-AppSlots @('app.1','app.2','app.3','Microsoft.WindowsNotepad_8wekyb3d8bbwe!App')
    $fake.Foreground = $originWindow
    $fake.ValidHwnds = @(10,20,30,90)
    $fake.RouteTarget = $ownedWindow
    $fake.RouteSucceeds = $true
    $fake.ReleaseWinDuringRoute = $false
}

# Override live desktop/UIA/input boundaries with offline fakes
function Get-PtTaskbarSurface { New-FakeSurface $fake.Apps }
function Get-PtForegroundWindow { [pscustomobject]@{ Hwnd = $fake.Foreground.hwnd } }
function Assert-PtWindowIdentity { param($Identity) if ($Identity.hwnd -notin $fake.ValidHwnds) { throw "Stale HWND $($Identity.hwnd)" } }
function Send-PtChord {
    param([uint16[]]$Mods = @(), [uint16]$Key)
    [PtChord]::Key($Key, $false) | Out-Null
    [PtChord]::Key($Key, $true) | Out-Null
    if ($fake.ReleaseWinDuringRoute) { [PtChord]::Held.Remove(0x5B) | Out-Null; [PtChord]::Held.Remove(0x5C) | Out-Null }
    if ($fake.RouteSucceeds) { $fake.Foreground = $fake.RouteTarget }
    return 2
}

Check 'Helper parses cleanly and exposes expected Win+N ABI' {
    Initialize-PtTaskbarNative
    Require ([Runtime.InteropServices.Marshal]::SizeOf([type][PtTaskbarNative+INPUT]) -eq 40) 'Incorrect INPUT size'
    foreach ($path in @("$PSScriptRoot\..\pt-shortcut-guide-taskbar.ps1",$PSCommandPath)) {
        $tokens = $null; $parseErrors = $null
        [Management.Automation.Language.Parser]::ParseFile($path,[ref]$tokens,[ref]$parseErrors) | Out-Null
        Require ($parseErrors.Count -eq 0) "Parse errors: $path"
    }
}

Check 'Get-PtTaskbarSlots sorts by physical X and maps slots 1..10 to keys 1..9 and 0' {
    Reset-Fake
    $eleven = @('a1','a2','a3','a4','a5','a6','a7','a8','a9','a10','a11')
    $raw = New-AppSlots $eleven
    $fake.Apps = @($raw[10], $raw[0], $raw[9], $raw[1], $raw[2], $raw[3], $raw[4], $raw[5], $raw[6], $raw[7], $raw[8])
    $slots = Get-PtTaskbarSlots
    Require ($slots.CoordinateSpace -eq 'Physical' -and $slots.Apps.Count -eq 11) 'Unexpected slot count'
    Require ($slots.Apps[0].Slot -eq 1 -and $slots.Apps[0].KeyCode -eq 0x31 -and $slots.Apps[0].AppId -eq 'a1') 'Slot 1 wrong'
    Require ($slots.Apps[8].Slot -eq 9 -and $slots.Apps[8].KeyCode -eq 0x39 -and $slots.Apps[8].AppId -eq 'a9') 'Slot 9 wrong'
    Require ($slots.Apps[9].Slot -eq 10 -and $slots.Apps[9].KeyCode -eq 0x30 -and $slots.Apps[9].AppId -eq 'a10') 'Slot 10 must map to VK 0x30 (0)'
    Require ($slots.Apps[10].Slot -eq 11 -and $null -eq $slots.Apps[10].KeyCode) 'Slot 11 must not have a Win+digit key'
}

Check 'ConvertTo-PtTaskbarSlots rejects vertical, empty, duplicate, overlapping, offscreen and multi-row geometry' {
    Reset-Fake
    $vertical = New-FakeSurface $fake.Apps ([pscustomobject]@{ Left = 0; Top = 0; Right = 64; Bottom = 1080 })
    Reject { ConvertTo-PtTaskbarSlots $vertical } 'horizontal primary taskbar'
    Reject { ConvertTo-PtTaskbarSlots (New-FakeSurface @()) } 'No taskbar app slots'
    $dup = New-AppSlots @('same','same')
    Reject { ConvertTo-PtTaskbarSlots (New-FakeSurface $dup) } 'duplicate taskbar app identity'
    $overlap = @(
        [pscustomobject]@{ AutomationId = 'Appid: a'; Offscreen = $false; X = 200; Y = 1034; Width = 60; Height = 44 }
        [pscustomobject]@{ AutomationId = 'Appid: b'; Offscreen = $false; X = 240; Y = 1034; Width = 60; Height = 44 }
    )
    Reject { ConvertTo-PtTaskbarSlots (New-FakeSurface $overlap) } 'zero, overlapping, offscreen'
    $offscreen = @([pscustomobject]@{ AutomationId = 'Appid: a'; Offscreen = $true; X = 200; Y = 1034; Width = 48; Height = 44 })
    Reject { ConvertTo-PtTaskbarSlots (New-FakeSurface $offscreen) } 'zero, overlapping, offscreen'
    $twoRows = @(
        [pscustomobject]@{ AutomationId = 'Appid: a'; Offscreen = $false; X = 200; Y = 1032; Width = 48; Height = 20 }
        [pscustomobject]@{ AutomationId = 'Appid: b'; Offscreen = $false; X = 260; Y = 1056; Width = 48; Height = 20 }
    )
    Reject { ConvertTo-PtTaskbarSlots (New-FakeSurface $twoRows) } 'Multiple taskbar rows'
}

Check 'Find-PtTaskbarSlot resolves unique routable slot and rejects missing, ambiguous, or slot > 10' {
    Reset-Fake
    $found = Find-PtTaskbarSlot -AppIdPattern 'WindowsNotepad'
    Require ($found.Slot -eq 4 -and $found.KeyCode -eq 0x34) 'Wrong slot matched'
    Reject { Find-PtTaskbarSlot -AppIdPattern 'NoSuchApp' } 'found 0'
    Reject { Find-PtTaskbarSlot -AppIdPattern '^app\.' } 'found 3'
    $fake.Apps = New-AppSlots @('a1','a2','a3','a4','a5','a6','a7','a8','a9','a10','target.11')
    Reject { Find-PtTaskbarSlot -AppIdPattern 'target\.11' } 'outside Win\+1\.\.0'
}

Check 'Invoke-PtTaskbarSlot routes standalone Win+N (slots 4 and 10) and releases Windows cleanly' {
    Reset-Fake
    $res = Invoke-PtTaskbarSlot -Slot 4 -TargetIdentity $ownedWindow -ExpectedAppId 'Microsoft.WindowsNotepad_8wekyb3d8bbwe!App'
    Require ($res.Slot -eq 4 -and $res.KeyCode -eq 0x34 -and $res.ForegroundHwnd -eq 20 -and -not $res.WindowsHeldAfter) 'Standalone Win+4 routing failed'
    Require ([PtChord]::LastDigitKey -eq 0x34 -and [PtChord]::Held.Count -eq 0) 'Standalone Win+4 leaked held keys'

    Reset-Fake
    $fake.Apps = New-AppSlots @('a1','a2','a3','a4','a5','a6','a7','a8','a9','target.10')
    $res10 = Invoke-PtTaskbarSlot -Slot 10 -TargetIdentity $ownedWindow -ExpectedAppId 'target.10'
    Require ($res10.Slot -eq 10 -and $res10.KeyCode -eq 0x30 -and [PtChord]::LastDigitKey -eq 0x30) 'Slot 10 did not send VK 0x30 (0)'
}

Check 'Invoke-PtTaskbarSlot -WhileWindowsHeld sends digit only, honors AllowedForegroundTarget, and keeps outer Win held' {
    Reset-Fake
    [PtChord]::Held.Add(0x5C) | Out-Null
    $fake.Foreground = $guideWindow
    $res = Invoke-PtTaskbarSlot -Slot 4 -TargetIdentity $ownedWindow -ExpectedAppId 'Microsoft.WindowsNotepad_8wekyb3d8bbwe!App' `
        -WhileWindowsHeld -WindowsKey 0x5C -AllowedForegroundTarget $guideWindow
    Require ($res.WhileWindowsHeld -and $res.WindowsHeldAfter -and [PtChord]::Held.Contains(0x5C)) 'Outer RWIN hold was released'
    Require ($res.ForegroundHwnd -eq 20 -and (@([PtChord]::Events) -join ',') -eq 'Down:52,Up:52') 'Expected digit-only input for slot 4'
}

Check 'Invoke-PtTaskbarSlot enforces all pre-input and post-input guards' {
    Reset-Fake
    Reject { Invoke-PtTaskbarSlot -Slot 4 -TargetIdentity $ownedWindow -AllowedForegroundTarget $guideWindow } 'requires -WhileWindowsHeld'
    $fake.Foreground = $ownedWindow
    Reject { Invoke-PtTaskbarSlot -Slot 4 -TargetIdentity $ownedWindow } 'already foreground'

    Reset-Fake
    Reject { Invoke-PtTaskbarSlot -Slot 4 -TargetIdentity $ownedWindow -ExpectedAppId 'wrong.app' } 'AppId mismatch'
    Reject { Invoke-PtTaskbarSlot -Slot 9 -TargetIdentity $ownedWindow } 'not observed'

    Reset-Fake
    Reject { Invoke-PtTaskbarSlot -Slot 4 -TargetIdentity $ownedWindow -WhileWindowsHeld -WindowsKey 0x5B } 'Windows key is not held'
    [PtChord]::Held.Add(0x11) | Out-Null
    Reject { Invoke-PtTaskbarSlot -Slot 4 -TargetIdentity $ownedWindow } 'not idle'

    Reset-Fake
    [PtChord]::Held.Add(0x5B) | Out-Null
    $fake.Foreground = $originWindow
    Reject { Invoke-PtTaskbarSlot -Slot 4 -TargetIdentity $ownedWindow -WhileWindowsHeld -WindowsKey 0x5B -AllowedForegroundTarget $guideWindow } 'not the current foreground'

    Reset-Fake
    [PtChord]::Held.Add(0x5B) | Out-Null
    $fake.ReleaseWinDuringRoute = $true
    Reject { Invoke-PtTaskbarSlot -Slot 4 -TargetIdentity $ownedWindow -WhileWindowsHeld -WindowsKey 0x5B } 'Windows key was released'
}

ConvertTo-Json -InputObject @(
    Get-FileHash -LiteralPath "$PSScriptRoot\..\pt-shortcut-guide-taskbar.ps1",$PSCommandPath,"$PSScriptRoot\Test-PtShortcutGuideTaskbarFlow.ps1"
    Get-FileHash -LiteralPath "$PSScriptRoot\..\..\references\modules\shortcut-guide\taskbar-fixture.md"
) -Depth 4 | Set-Content -LiteralPath "$Workspace\source-hashes.json"
"PASS: $($results.Count) offline Win+N taskbar contract groups. Results: $Workspace\results.json"
