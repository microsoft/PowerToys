#requires -Version 7.2
# Unified Explorer automation: Shell COM file selection + Win11 modern/classic (#32768) context menus.
# All winapp ui calls route through Invoke-PtWinApp so active verification attempts record them.
if (-not (Get-Command Invoke-PtWinApp -ErrorAction Ignore)) { . "$PSScriptRoot\pt-desktop.ps1" }

function Initialize-PtExplorerNative {
    if ('PtCtx' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices;
public static class PtCtx {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string win);
  [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
  [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool f);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  public const uint RIGHTDOWN=0x0008, RIGHTUP=0x0010, KEYUP=0x0002;
  public static void ShiftF10() {
    keybd_event(0x10,0,0,IntPtr.Zero); System.Threading.Thread.Sleep(40);
    keybd_event(0x79,0,0,IntPtr.Zero); System.Threading.Thread.Sleep(60); keybd_event(0x79,0,KEYUP,IntPtr.Zero);
    System.Threading.Thread.Sleep(40); keybd_event(0x10,0,KEYUP,IntPtr.Zero);
  }
  public static void EscKey() { keybd_event(0x1B,0,0,IntPtr.Zero); System.Threading.Thread.Sleep(40); keybd_event(0x1B,0,KEYUP,IntPtr.Zero); }
  public static void ForceForeground(IntPtr h) {
    IntPtr fg = GetForegroundWindow(); uint fp;
    uint ft = GetWindowThreadProcessId(fg, out fp); uint ct = GetCurrentThreadId();
    ShowWindow(h, 9);
    if (ft != 0 && ft != ct) AttachThreadInput(ct, ft, true);
    BringWindowToTop(h); SetForegroundWindow(h);
    if (ft != 0 && ft != ct) AttachThreadInput(ct, ft, false);
  }
  public static void RightClick(int x, int y) {
    SetCursorPos(x, y); System.Threading.Thread.Sleep(250);
    mouse_event(RIGHTDOWN,0,0,0,IntPtr.Zero); System.Threading.Thread.Sleep(70); mouse_event(RIGHTUP,0,0,0,IntPtr.Zero);
  }
}
'@ -ErrorAction Stop
}

function Get-PtExplorerWindows {
    <# .SYNOPSIS Return open Explorer Shell COM windows (empty array if none). #>
    try {
        $shell = New-Object -ComObject Shell.Application
        return @($shell.Windows() | Where-Object { $_.Name -eq 'File Explorer' -or $_.FullName -match 'explorer\.exe$' })
    } catch { return @() }
}

function Open-PtExplorerAtPath {
    <# .SYNOPSIS Open a fresh Explorer window at -Path and return its Shell COM window object. #>
    [CmdletBinding()] param([Parameter(Mandatory)][string]$Path, [int]$TimeoutSec = 10)
    $folder = Get-Item -LiteralPath $Path -ErrorAction Stop
    if ($folder -isnot [IO.DirectoryInfo]) { throw 'Explorer requires a filesystem folder.' }
    $location = [IO.Path]::TrimEndingDirectorySeparator($folder.FullName)
    $before = @(Get-PtNativeWindow -ClassName CabinetWClass | ForEach-Object Hwnd)
    Start-Process explorer.exe -ArgumentList "/n,`"$location`"" -ErrorAction Stop
    Wait-PtCondition -Description 'new Explorer window at the exact fixture folder' -TimeoutSeconds $TimeoutSec -Probe {
        $fresh = @(Get-PtNativeWindow -ClassName CabinetWClass -Visible | Where-Object { $_.Hwnd -notin $before } | ForEach-Object Hwnd)
        $candidates = @(Get-PtExplorerWindows | Where-Object {
            [long]$_.HWND -in $fresh -and $_.Document.Folder.Self.Path -ieq $location
        })
        if ($candidates.Count -gt 1) { throw 'Ambiguous new Explorer windows for the requested folder.' }
        if ($candidates.Count -eq 1) { $candidates[0] }
    }
}

function Select-PtExplorerFiles {
    <# .SYNOPSIS Select 1+ files in an open Explorer Shell COM window (0x2D first, 0x09 subsequent). #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$ExplorerWindow, [Parameter(Mandatory)][string[]]$FileNames)
    if (-not $ExplorerWindow.Document) { return $false }
    $folder = $ExplorerWindow.Document.Folder
    $first = $true
    foreach ($name in $FileNames) {
        $item = $folder.ParseName($name)
        if (-not $item) { Write-Warning "File not found in folder: $name"; return $false }
        $ExplorerWindow.Document.SelectItem($item, $(if ($first) { 0x2D } else { 0x09 }))
        $first = $false
    }
    Start-Sleep -Milliseconds 300
    return $true
}

function Invoke-PtPeekWithExplorerSelection {
    <# .SYNOPSIS Select files in Explorer via Shell COM and trigger Peek via Ctrl+Space. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$FolderPath, [Parameter(Mandatory)][string[]]$FileNames)
    $win = Get-PtExplorerWindows | Where-Object { $_.LocationURL -match [regex]::Escape(($FolderPath -replace '\\','/')) } | Select-Object -First 1
    if (-not $win) { $win = Open-PtExplorerAtPath -Path $FolderPath }
    if (-not $win -or -not (Select-PtExplorerFiles -ExplorerWindow $win -FileNames $FileNames)) { return $null }
    $beforeHwnds = @(Get-Process PowerToys.Peek.UI -EA SilentlyContinue | ForEach-Object MainWindowHandle)
    if (-not (Get-Command Send-PtChord -EA SilentlyContinue)) { throw 'Send-PtChord not loaded. Dot-source scripts/pt-sendinput-chord.ps1 first.' }
    Send-PtChord -Mods 0x11 -Key 0x20 | Out-Null
    Start-Sleep -Milliseconds 1200
    $afterHwnds = @(Get-Process PowerToys.Peek.UI -EA SilentlyContinue | ForEach-Object MainWindowHandle)
    $new = $afterHwnds | Where-Object { $_ -ne 0 -and $_ -notin $beforeHwnds } | Select-Object -First 1
    if (-not $new) { $new = $afterHwnds | Where-Object { $_ -ne 0 } | Select-Object -First 1 }
    return $new
}

function Test-PtInteractiveDesktop {
    <# .SYNOPSIS Probe whether foreground desktop and Shell COM are both responsive. #>
    $hasFg = $false
    for ($i = 0; $i -lt 5; $i++) {
        if ([PtDesktop]::GetForegroundWindow() -ne [IntPtr]::Zero) { $hasFg = $true; break }
        Start-Sleep -Milliseconds 200
    }
    $shellOk = $false
    try { @((New-Object -ComObject Shell.Application).Windows()).Count | Out-Null; $shellOk = $true } catch {}
    [pscustomobject]@{ ForegroundOk = $hasFg; ShellComOk = $shellOk }
}

function Test-PtDesktopInteractive {
    <# .SYNOPSIS Poll up to -TimeoutSec for an attached interactive foreground window. #>
    param([int]$TimeoutSec = 5)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    do {
        if ([PtDesktop]::GetForegroundWindow() -ne [IntPtr]::Zero) { return $true }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    return $false
}

function Find-PtExplorerPopupMenu {
    try {
        (Invoke-PtWinApp -Arguments @('list-windows','--json') | ConvertFrom-Json) |
            Where-Object { $_.className -match 'PopupWindowSiteBridge' } |
            Sort-Object height -Descending | Select-Object -First 1
    } catch { $null }
}

function Assert-PtExplorerItemSelection {
    param($Target)
    $selected = @($Target.Document.SelectedItems())
    if ($selected.Count -ne 1 -or $selected[0].Path -cne $Target.Path) {
        throw 'Explorer selection differs from the requested file; menu input refused.'
    }
}

function Select-PtExplorerItemViaCom {
    param([int]$ExplorerHwnd, [string]$FileName, [int]$Flags = 0x2D)
    $windows = @(Get-PtExplorerWindows | Where-Object { [long]$_.HWND -eq $ExplorerHwnd })
    if ($windows.Count -ne 1 -or [IO.Path]::GetFileName($FileName) -cne $FileName) { throw 'Expected one Explorer view and a literal file name.' }
    $document = $windows[0].Document
    $path = Join-Path $document.Folder.Self.Path $FileName
    $entries = @($document.Folder.Items())
    $exact = @($entries | Where-Object { $_.Path -ceq $path })
    if ($exact.Count -ne 1) { throw 'Expected one exact Shell item for the requested file.' }
    # Explorer may hide extensions. Only use its display name when it identifies one entry.
    $label = $exact[0].Name
    if (-not $label -or @($entries | Where-Object { $_.Name -ceq $label }).Count -ne 1) { throw 'Ambiguous Explorer display name.' }
    $document.SelectItem($exact[0], $Flags)
    Start-Sleep -Milliseconds 300
    $target = [pscustomobject]@{ Document=$document; Path=$path; Selector=$null }
    Assert-PtExplorerItemSelection $target
    $search = Invoke-PtWinApp -Arguments @('search',$label,'--type','ListItem','-w',"$ExplorerHwnd",'--json') -AllowNoMatches | ConvertFrom-Json
    $rows = @($search.matches | Where-Object { $_.type -ceq 'ListItem' -and $_.name -ceq $label })
    if ($search.hasMore -ne $false -or $rows.Count -ne 1 -or -not $rows[0].selector) { throw 'Expected one exact Explorer UIA row.' }
    $target.Selector = $rows[0].selector
    $target
}

function Open-PtExplorerContextMenu {
    <# .SYNOPSIS Open the Win11 modern context menu for a selected file (coordinate-free Shift+F10 first). #>
    param([Parameter(Mandatory)][int]$ExplorerHwnd, [Parameter(Mandatory)][string]$FileName, [int]$MaxTries = 3)
    Initialize-PtExplorerNative
    if (-not (Test-PtDesktopInteractive)) { throw 'BLK-ENV: desktop is locked / no foreground (GetForegroundWindow()=0). Unlock and retry.' }
    try { Disable-PtPreviewPane -ExplorerHwnd $ExplorerHwnd | Out-Null } catch { }
    $fgEverOk = $false
    for ($try = 1; $try -le $MaxTries; $try++) {
        $fgThisTry = $false
        for ($f = 0; $f -lt 3; $f++) {
            [PtCtx]::ForceForeground([IntPtr]$ExplorerHwnd); Start-Sleep -Milliseconds 400
            if ([PtCtx]::GetForegroundWindow() -eq [IntPtr]$ExplorerHwnd) { $fgThisTry = $true; $fgEverOk = $true; break }
        }
        if (-not $fgThisTry) { Start-Sleep -Milliseconds 500; continue }
        $item = Select-PtExplorerItemViaCom -ExplorerHwnd $ExplorerHwnd -FileName $FileName
        Invoke-PtWinApp -Arguments @('focus',$item.selector,'-w',"$ExplorerHwnd") | Out-Null
        Start-Sleep -Milliseconds 200
        Assert-PtExplorerItemSelection $item
        if ([PtCtx]::GetForegroundWindow() -ne [IntPtr]$ExplorerHwnd) { continue }
        [PtCtx]::ShiftF10()
        $menu = $null
        for ($poll = 0; $poll -lt 12 -and -not $menu; $poll++) {
            Start-Sleep -Milliseconds 300
            $menu = Find-PtExplorerPopupMenu
        }
        if (-not $menu) {
            Assert-PtExplorerItemSelection $item
            if ([PtCtx]::GetForegroundWindow() -ne [IntPtr]$ExplorerHwnd) { continue }
            try { Invoke-PtWinApp -Arguments @('click','--right',$item.selector,'-w',"$ExplorerHwnd") | Out-Null } catch { }
            Start-Sleep -Seconds 2
            $menu = Find-PtExplorerPopupMenu
        }
        if ($menu) {
            Assert-PtExplorerItemSelection $item
            $names = Get-PtContextMenuItems -MenuHwnd $menu.hwnd
            if ($names -match '^(Open|Cut|Copy|Delete|Rename)$') { return $menu.hwnd }
            if ([PtCtx]::GetForegroundWindow() -ne [IntPtr]$ExplorerHwnd) { continue }
            [PtCtx]::EscKey(); Start-Sleep -Milliseconds 400
        }
        Start-Sleep -Milliseconds 500
    }
    if (-not $fgEverOk) {
        throw "BLK-ENV: could not bring Explorer (HWND $ExplorerHwnd) to the foreground after $MaxTries attempts (detached/locked input desktop). See references/guides/environment-setup.md and SKILL.md pitfall #7."
    }
    throw "Could not open the FILE context menu for '$FileName' after $MaxTries attempts (got background/none). Use Open-PtBackgroundContextMenu for folder-background entries."
}

function Open-PtBackgroundContextMenu {
    <# .SYNOPSIS Open the folder-background Win11 context menu via coordinate-free Shift+F10. #>
    param([Parameter(Mandatory)][int]$ExplorerHwnd, [int]$MaxTries = 3)
    Initialize-PtExplorerNative
    if (-not (Test-PtDesktopInteractive)) { throw 'BLK-ENV: desktop is locked / no foreground (GetForegroundWindow()=0). Unlock and retry.' }
    for ($try = 1; $try -le $MaxTries; $try++) {
        [PtCtx]::ForceForeground([IntPtr]$ExplorerHwnd); Start-Sleep -Milliseconds 400
        if ([PtCtx]::GetForegroundWindow() -ne [IntPtr]$ExplorerHwnd) { continue }
        [PtCtx]::EscKey(); Start-Sleep -Milliseconds 200
        $listSel = try {
            (Invoke-PtWinApp -Arguments @('search','Items View','-w',"$ExplorerHwnd",'--json') -AllowNoMatches | ConvertFrom-Json).matches |
                Where-Object { $_.type -eq 'List' } | Select-Object -First 1 -ExpandProperty selector
        } catch { $null }
        if ($listSel) {
            try { Invoke-PtWinApp -Arguments @('focus',$listSel,'-w',"$ExplorerHwnd") | Out-Null } catch { }
            Start-Sleep -Milliseconds 200
        }
        if ([PtCtx]::GetForegroundWindow() -ne [IntPtr]$ExplorerHwnd) { continue }
        [PtCtx]::ShiftF10()
        $menu = $null
        for ($poll = 0; $poll -lt 12 -and -not $menu; $poll++) {
            Start-Sleep -Milliseconds 300
            $menu = Find-PtExplorerPopupMenu
        }
        if ($menu) {
            $names = Get-PtContextMenuItems -MenuHwnd $menu.hwnd
            if ($names -match '^(View|Sort by|Group by)$') { return $menu.hwnd }
            if ([PtCtx]::GetForegroundWindow() -ne [IntPtr]$ExplorerHwnd) { continue }
            [PtCtx]::EscKey(); Start-Sleep -Milliseconds 400
        }
        Start-Sleep -Milliseconds 500
    }
    throw "Could not open the folder BACKGROUND context menu after $MaxTries attempts."
}

function Invoke-PtContextMenuItem {
    <# .SYNOPSIS Invoke one exact MenuItem caption on -MenuHwnd; returns $false if absent. #>
    param([Parameter(Mandatory)][long]$MenuHwnd, [Parameter(Mandatory)][string]$ItemName)
    $items = @(Get-PtContextMenuItems -MenuHwnd $MenuHwnd -PassThru | Where-Object { $_.name -ceq $ItemName })
    if ($items.Count -eq 0) { return $false }
    if ($items.Count -ne 1) { throw "Ambiguous menu caption '$ItemName' on HWND ${MenuHwnd}: $($items.Count) exact matches." }
    Invoke-PtWinApp -Arguments @('invoke',$items[0].selector,'-w',"$MenuHwnd") | Out-Null
    return $true
}

function Get-PtContextMenuItems {
    <# .SYNOPSIS List realized MenuItem captions (or objects with -PassThru) on a visible menu popup. #>
    param([Parameter(Mandatory)][long]$MenuHwnd, [switch]$PassThru)
    $window = Get-PtNativeWindow -Hwnd $MenuHwnd -Visible
    if ($window.ClassName -notin '#32768','Microsoft.UI.Content.PopupWindowSiteBridge') {
        throw "HWND $MenuHwnd is not a visible Explorer menu popup."
    }
    $json = Invoke-PtWinApp -Arguments @('search','--type','MenuItem','--max','512','-w',"$MenuHwnd",'--json')
    $result = ConvertFrom-Json -InputObject $json -NoEnumerate -ErrorAction Stop
    if ($result -isnot [pscustomobject] -or $result.PSObject.Properties['error'] -or
        $result.hasMore -isnot [bool] -or $result.hasMore -or $result.matches -isnot [array] -or
        ($result.matchCount -isnot [int] -and $result.matchCount -isnot [long]) -or
        $result.matchCount -ne $result.matches.Count -or $result.matchCount -lt 1) {
        throw "No complete, populated menu result for HWND $MenuHwnd."
    }
    foreach ($item in $result.matches) {
        if ($item.type -cne 'MenuItem' -or $item.name -isnot [string] -or
            $item.selector -isnot [string] -or [string]::IsNullOrWhiteSpace($item.selector)) {
            throw "Malformed menu item returned for HWND $MenuHwnd."
        }
    }
    foreach ($item in $result.matches) {
        if ($PassThru) { $item } else { $item.name }
    }
}

function Get-PtExplorerPreviewPaneState {
    <# .SYNOPSIS Inspect locale-independent Win11 Explorer Preview Pane UIA landmarks (PreviewThumbnailInner, RPaneCoverSheet_NoSel, PreviewPaneToggleButton). #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][long]$ExplorerHwnd)
    if (-not (Get-Command Initialize-PtUiAutomation -ErrorAction Ignore)) { . "$PSScriptRoot\pt-uia.ps1" }
    Initialize-PtUiAutomation
    $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$ExplorerHwnd)
    $cond = [Windows.Automation.OrCondition]::new(
        [Windows.Automation.Condition[]]@(
            [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'PreviewThumbnailInner'),
            [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ClassNameProperty, 'PreviewThumbnailInner'),
            [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'RPaneCoverSheet_NoSel'),
            [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'PreviewPaneToggleButton')
        )
    )
    $all = $root.FindAll([Windows.Automation.TreeScope]::Descendants, $cond)
    $region = $null
    $noSel = $null
    $toggleBtn = $null
    foreach ($el in $all) {
        try {
            $aid = $el.Current.AutomationId
            $cls = $el.Current.ClassName
            $r = $el.Current.BoundingRectangle
            if ($aid -eq 'PreviewThumbnailInner' -or $cls -eq 'PreviewThumbnailInner') {
                if ($r.Width -gt 80 -and $r.Height -gt 80) {
                    $region = [pscustomobject]@{ X = [int]$r.X; Y = [int]$r.Y; Width = [int]$r.Width; Height = [int]$r.Height }
                }
            } elseif ($aid -eq 'RPaneCoverSheet_NoSel') {
                if ($r.Width -gt 20 -and $r.Height -gt 10) {
                    $noSel = [pscustomobject]@{ Name = $el.Current.Name; X = [int]$r.X; Y = [int]$r.Y; Width = [int]$r.Width; Height = [int]$r.Height }
                }
            } elseif ($aid -eq 'PreviewPaneToggleButton') {
                $toggleBtn = $el
            }
        } catch { }
    }
    [pscustomobject]@{
        IsOpen = ($null -ne $region) -or ($null -ne $noSel)
        PreviewRegion = $region
        NoSelectionBanner = $noSel
        HasToggleButton = ($null -ne $toggleBtn)
    }
}

function Set-PtExplorerPreviewPaneOpen {
    <# .SYNOPSIS Ensure Explorer Preview Pane is open or closed via UIA PreviewPaneToggleButton (fallback Alt+P) after validating Explorer identity. #>
    [CmdletBinding()]
    param(
        $WindowIdentity,
        [long]$ExplorerHwnd = 0,
        [Parameter(Mandatory)][bool]$Open
    )
    Initialize-PtExplorerNative
    if (-not (Get-Command Initialize-PtUiAutomation -ErrorAction Ignore)) { . "$PSScriptRoot\pt-uia.ps1" }
    Initialize-PtUiAutomation
    if (-not (Get-Command Get-PtWindowIdentity -ErrorAction Ignore)) { . "$PSScriptRoot\pt-state-snapshot.ps1" }

    # Validate exact recorded owned Explorer window whenever a resource session is active; otherwise validate CabinetWClass/explorer identity.
    $session = if (Get-Command Get-PtActiveResourceSession -ErrorAction Ignore) { Get-PtActiveResourceSession } else { $null }
    if ($session) {
        Assert-PtResourceSession $session
        $targetHwnd = if ($null -ne $WindowIdentity) { [long]$WindowIdentity.hwnd } else { $ExplorerHwnd }
        if ($targetHwnd -le 0) { throw 'Set-PtExplorerPreviewPaneOpen requires -WindowIdentity or a positive -ExplorerHwnd.' }
        $rec = @($session.Windows | Where-Object { $_.Ownership -eq 'Owned' -and -not $_.Closed -and $_.Identity.hwnd -eq $targetHwnd })
        if ($rec.Count -ne 1) { throw "No unique active owned Explorer record found for HWND $targetHwnd." }
        if ($null -ne $WindowIdentity -and (ConvertTo-Json $rec[0].Identity -Compress) -cne (ConvertTo-Json $WindowIdentity -Compress)) {
            throw 'Supplied WindowIdentity does not match an active recorded owned Explorer window.'
        }
        $WindowIdentity = $rec[0].Identity
        Assert-PtWindowIdentity $WindowIdentity
    } else {
        $targetHwnd = if ($null -ne $WindowIdentity) { [long]$WindowIdentity.hwnd } else { $ExplorerHwnd }
        if ($targetHwnd -le 0) { throw 'Set-PtExplorerPreviewPaneOpen requires -WindowIdentity or a positive -ExplorerHwnd.' }
        if ($null -eq $WindowIdentity) { $WindowIdentity = Get-PtWindowIdentity -Hwnd $targetHwnd }
        else { Assert-PtWindowIdentity $WindowIdentity }
        if ($WindowIdentity.className -ine 'CabinetWClass' -or $WindowIdentity.processName -ine 'explorer') {
            throw "Refusing Preview Pane toggle on non-Explorer window HWND $targetHwnd ($($WindowIdentity.className) / $($WindowIdentity.processName))."
        }
    }
    $ExplorerHwnd = [long]$WindowIdentity.hwnd

    $before = Get-PtExplorerPreviewPaneState -ExplorerHwnd $ExplorerHwnd
    $route = 'AlreadyDesired'
    if ($before.IsOpen -ne $Open) {
        Assert-PtWindowIdentity $WindowIdentity
        $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$ExplorerHwnd)
        $btnCond = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'PreviewPaneToggleButton')
        $btn = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $btnCond)
        if ($btn) {
            Assert-PtWindowIdentity $WindowIdentity
            $btn.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            $route = 'UIA-PreviewPaneToggleButton'
        } else {
            if (-not (Get-Command Send-PtChord -ErrorAction Ignore)) { . "$PSScriptRoot\pt-sendinput-chord.ps1" }
            Assert-PtWindowIdentity $WindowIdentity
            [PtCtx]::ForceForeground([IntPtr]$ExplorerHwnd) | Out-Null
            Start-Sleep -Milliseconds 250
            Assert-PtWindowIdentity $WindowIdentity
            Send-PtChord -Mods @(0x12) -Key 0x50 -Hwnd $ExplorerHwnd | Out-Null
            $route = 'Chord-AltP'
        }
        Start-Sleep -Milliseconds 900
    }
    $after = Get-PtExplorerPreviewPaneState -ExplorerHwnd $ExplorerHwnd
    [pscustomobject]@{
        WasOpen = $before.IsOpen
        IsOpen = $after.IsOpen
        Toggled = ($before.IsOpen -ne $after.IsOpen)
        Route = $route
        PreviewRegion = $after.PreviewRegion
    }
}

function Get-PtPreviewPaneOn {
    <# .SYNOPSIS Best-effort check whether Explorer's preview pane is currently open. #>
    param([Parameter(Mandatory)][int]$ExplorerHwnd)
    try {
        $state = Get-PtExplorerPreviewPaneState -ExplorerHwnd ([long]$ExplorerHwnd)
        if ($state.IsOpen) { return $true }
        if ($state.HasToggleButton) { return $false }
    } catch { }
    try {
        $win = (Invoke-PtWinApp -Arguments @('list-windows','--json') | ConvertFrom-Json) |
            Where-Object { $_.hwnd -eq $ExplorerHwnd } | Select-Object -First 1
        if (-not $win) { return $false }
        $line = ((Invoke-PtWinApp -Arguments @('inspect','-w',"$ExplorerHwnd",'--depth','10')) | Out-String) -split "`r?`n" |
            Where-Object { $_ -match 'Shell Folder View' } | Select-Object -First 1
        if ($line -match '\((\d+),(\d+)\s+(\d+)x(\d+)\)') {
            return (($win.width - ([int]$matches[1] + [int]$matches[3])) -gt 200)
        }
    } catch { }
    return $false
}

function Disable-PtPreviewPane {
    <# .SYNOPSIS Best-effort UIA toggle to turn Explorer's preview pane off. #>
    param([Parameter(Mandatory)][int]$ExplorerHwnd)
    for ($i = 0; $i -lt 2; $i++) {
        if (-not (Get-PtPreviewPaneOn -ExplorerHwnd $ExplorerHwnd)) { return $true }
        try { Set-PtExplorerPreviewPaneOpen -ExplorerHwnd ([long]$ExplorerHwnd) -Open $false | Out-Null }
        catch {
            try { Invoke-PtWinApp -Arguments @('invoke','PreviewPaneToggleButton','-w',"$ExplorerHwnd") | Out-Null } catch { }
            Start-Sleep -Milliseconds 900
        }
    }
    return (-not (Get-PtPreviewPaneOn -ExplorerHwnd $ExplorerHwnd))
}

function Open-PtExplorerWindow {
    <# .SYNOPSIS Open Explorer at -Path and return its CabinetWClass HWND. #>
    param([Parameter(Mandatory)][string]$Path, [int]$TimeoutSec = 10)
    $h = (Open-PtExplorerAtPath -Path $Path -TimeoutSec $TimeoutSec).HWND
    try { Disable-PtPreviewPane -ExplorerHwnd ([int]$h) | Out-Null } catch { }
    [int]$h
}

function Open-PtShowMoreOptionsMenu {
    <# .SYNOPSIS Expand 'Show more options' from a modern menu and return the classic #32768 HWND. #>
    param([Parameter(Mandatory)][int]$MenuHwnd, [int]$TimeoutSec = 6)
    Initialize-PtExplorerNative
    if (-not (Invoke-PtContextMenuItem -MenuHwnd $MenuHwnd -ItemName 'Show more options')) {
        throw "No 'Show more options' entry on the modern menu (HWND $MenuHwnd) - is this a Win11 packaged menu?"
    }
    $classic = [IntPtr]::Zero; $deadline = (Get-Date).AddSeconds($TimeoutSec)
    do { Start-Sleep -Milliseconds 500; $classic = [PtCtx]::FindWindow('#32768', $null) }
    while ($classic -eq [IntPtr]::Zero -and (Get-Date) -lt $deadline)
    if ($classic -eq [IntPtr]::Zero) { throw 'Classic #32768 menu did not appear after invoking "Show more options".' }
    [int64]$classic
}

function Expand-PtModernSubmenu {
    <# .SYNOPSIS Expand a modern submenu parent (e.g. 'New+') and return the child PopupWindowSiteBridge HWND. #>
    param([Parameter(Mandatory)][int]$MenuHwnd, [Parameter(Mandatory)][string]$ItemName, [string]$ContainsItem, [int]$TimeoutSec = 6)
    $before = @(try {
        (Invoke-PtWinApp -Arguments @('list-windows','--json') | ConvertFrom-Json) |
            Where-Object { $_.className -match 'PopupWindowSiteBridge' } | ForEach-Object { [int]$_.hwnd }
    } catch { })
    $invoked = $false; $itemDeadline = (Get-Date).AddSeconds([Math]::Max(2, [Math]::Floor($TimeoutSec / 2)))
    do {
        if (Invoke-PtContextMenuItem -MenuHwnd $MenuHwnd -ItemName $ItemName) { $invoked = $true; break }
        Start-Sleep -Milliseconds 400
    } while ((Get-Date) -lt $itemDeadline)
    if (-not $invoked) { throw "No '$ItemName' entry on the modern menu (HWND $MenuHwnd) to expand." }
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    do {
        Start-Sleep -Milliseconds 300
        $popups = try {
            (Invoke-PtWinApp -Arguments @('list-windows','--json') | ConvertFrom-Json) |
                Where-Object { $_.className -match 'PopupWindowSiteBridge' }
        } catch { @() }
        if ($ContainsItem) {
            foreach ($p in $popups) { if ((Get-PtContextMenuItems -MenuHwnd $p.hwnd) -contains $ContainsItem) { return [int]$p.hwnd } }
        } else {
            $new = $popups | Where-Object { [int]$_.hwnd -notin $before } | Sort-Object height -Descending | Select-Object -First 1
            if ($new) { return [int]$new.hwnd }
        }
    } while ((Get-Date) -lt $deadline)
    throw "Submenu for '$ItemName' did not appear within $TimeoutSec s."
}

function Open-PtShiftRightClickMenu {
    <# .SYNOPSIS Open the extended (CMF_EXTENDEDVERBS) classic #32768 menu via genuine Shift+right-click. #>
    param([Parameter(Mandatory)][int]$ExplorerHwnd, [Parameter(Mandatory)][string]$FileName, [int]$MaxTries = 3)
    Initialize-PtExplorerNative
    if (-not (Test-PtDesktopInteractive)) { throw 'BLK-ENV: desktop is locked / no foreground (GetForegroundWindow()=0). Unlock and retry.' }
    for ($try = 1; $try -le $MaxTries; $try++) {
        [PtCtx]::ForceForeground([IntPtr]$ExplorerHwnd); Start-Sleep -Milliseconds 500
        if ([PtCtx]::GetForegroundWindow() -ne [IntPtr]$ExplorerHwnd) { continue }
        $item = Select-PtExplorerItemViaCom -ExplorerHwnd $ExplorerHwnd -FileName $FileName -Flags 0x1D
        Assert-PtExplorerItemSelection $item
        if ([PtCtx]::GetForegroundWindow() -ne [IntPtr]$ExplorerHwnd) { continue }
        try {
            [PtCtx]::keybd_event(0x10, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 60
            if ([PtCtx]::GetForegroundWindow() -ne [IntPtr]$ExplorerHwnd) { continue }
            Invoke-PtWinApp -Arguments @('click','--right',$item.selector,'-w',"$ExplorerHwnd") | Out-Null
            Start-Sleep -Milliseconds 80
        } finally { [PtCtx]::keybd_event(0x10, 0, 0x2, [IntPtr]::Zero) }
        Start-Sleep -Milliseconds 800
        $classic = [int64][PtCtx]::FindWindow('#32768', $null)
        if ($classic -ne 0) { Assert-PtExplorerItemSelection $item; return [int]$classic }
        Start-Sleep -Milliseconds 500
    }
    throw "Could not open the extended (Shift+right-click) #32768 menu for '$FileName' after $MaxTries attempts."
}

function Set-PtModuleEnabledViaSettingsUI {
    <# .SYNOPSIS Toggle a module's master enable switch via Settings UI (--open-settings=<PageTag>). #>
    param([Parameter(Mandatory)][string]$PageTag, [Parameter(Mandatory)][bool]$Enabled, [string]$EnabledKey, [int]$TimeoutSec = 20)
    if (-not (Test-PtDesktopInteractive)) { throw 'BLK-ENV: desktop locked / no foreground; cannot drive the Settings UI toggle.' }
    if (-not (Get-Command Get-PtLifecycleRunner -ErrorAction Ignore)) { . "$PSScriptRoot\pt-module-lifecycle.ps1" }
    $runner = Get-PtLifecycleRunner
    $profile = @{
        ProcessName = 'PowerToys.Settings'
        ProcessPath = Join-Path (Split-Path -Parent $runner.path) 'WinUI3Apps\PowerToys.Settings.exe'
        PageAutomationId = "${PageTag}NavItem"
        ModuleKey = $EnabledKey
    }
    Start-Process -FilePath $runner.path -ArgumentList "--open-settings=$PageTag" -ErrorAction Stop
    $snapshot = Wait-PtCondition -Description "selected Settings page $PageTag" -TimeoutSeconds $TimeoutSec -Probe {
        $hosts = @(foreach ($process in Get-PtLifecycleProcesses $profile $runner.sessionId) {
            Get-PtNativeWindow -ProcessId $process.processId -ClassName WinUIDesktopWin32WindowClass -Visible
        })
        if ($hosts.Count -ne 1 -or $hosts[0].Minimized) { return }
        $target = Get-PtWindowIdentity $hosts[0].Hwnd
        try {
            $page = Resolve-PtUiElement -Hwnd $target.hwnd -AutomationId $profile.PageAutomationId -ControlType ListItem
            if (-not $page.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { return }
            $profile.ToggleName = $page.Current.Name
            $candidate = @{ SettingsTarget = $target; Profile = $profile }
            Get-PtLifecycleToggle $candidate | Out-Null
            $candidate
        } catch {
            if ($_.Exception.Data['PtUiResolutionStatus'] -eq 'Missing') { return }
            throw
        }
    }
    $toggle = Get-PtLifecycleToggle $snapshot
    if ($toggle.Enabled -ne $Enabled) { $toggle.Pattern.Toggle() }
    Wait-PtCondition -Description "$PageTag enablement = $Enabled" -TimeoutSeconds $TimeoutSec -Probe {
        $current = Get-PtLifecycleToggle $snapshot
        if ($current.Enabled -ne $Enabled) { return }
        $flag = if ($EnabledKey) { Get-PtLifecycleConfiguredEnabled $profile }
        if ($EnabledKey -and $flag -ne $Enabled) { return }
        [pscustomobject]@{
            SettingsHwnd = $snapshot.SettingsTarget.hwnd; Selector = $current.Control.Current.AutomationId
            State = if ($current.Enabled) { 'on' } else { 'off' }; EnabledFlag = $flag; Matched = $true
        }
    }
}

#region Classic HKCR shell verb enumeration (non-PT / negative checks)
# Enumerate Windows classic shell verbs (HKCR-registered) via Shell.Application COM.
#
# SCOPE WARNING: this does NOT find PowerToys context-menu items on Win11. PT registers
# PowerRename, Image Resizer, File Locksmith, New+ etc. via IExplorerCommand (Tier-1 modern
# menu), which is invisible to Shell.Application.Verbs(). For PT-context-menu drives, use
# `pt-explorer.ps1` (synthetic right-click + UIA invoke). See
# `explorer-context-menu-flow.md` for the canonical pattern.
#
# Useful for: enumerating non-PT classic verbs (Open, Edit, Send-to, third-party shell extensions),
# and as a negative check that PT verbs are NOT classic-shadowed.

function Get-PtShellVerbs {
    <#
    .SYNOPSIS
    Enumerate classic HKCR shell verbs on a file or folder. Returns Name + the underlying Verb COM object.
    .EXAMPLE
    Get-PtShellVerbs -Path 'D:\fixtures\image.png' | Format-Table Name
    #>
    [CmdletBinding()] param([Parameter(Mandatory)][string]$Path)
    if (-not (Test-Path $Path)) { throw "Path not found: $Path" }
    $abs = (Resolve-Path $Path).Path
    $folder = Split-Path -Parent $abs
    $leaf = Split-Path -Leaf $abs
    $shell = New-Object -ComObject Shell.Application
    $ns = $shell.NameSpace($folder)
    if (-not $ns) { throw "Cannot open folder namespace: $folder" }
    $item = $ns.ParseName($leaf)
    if (-not $item) { throw "File not in folder: $leaf" }
    return @($item.Verbs()) | ForEach-Object {
        [pscustomobject]@{ Name = $_.Name; Verb = $_ }
    }
}

function Invoke-PtShellVerb {
    <#
    .SYNOPSIS
    Invoke a classic shell verb on a file by name-regex match. Returns $true on success.
    Does NOT work for PT Win11 modern-menu items - see SCOPE WARNING at top.
    .EXAMPLE
    Invoke-PtShellVerb -Path 'D:\fixtures\img.png' -NamePattern '^Edit$'
    #>
    [CmdletBinding()] param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$NamePattern
    )
    $verb = Get-PtShellVerbs -Path $Path | Where-Object { $_.Name -match $NamePattern } | Select-Object -First 1
    if (-not $verb) {
        Write-Warning "No classic shell verb matching '$NamePattern' on '$Path'. (Win11 PT modern-menu items are NOT visible here - use pt-explorer.ps1 instead.)"
        return $false
    }
    $verb.Verb.DoIt()
    return $true
}

function Reset-PtShellComCache {
    <#
    .SYNOPSIS
    Release current Shell.Application COM instance + force a fresh one on next call.
    Use when you've installed/registered a shell handler mid-test and the cached verb list
    still reflects the old state.
    #>
    [System.Runtime.InteropServices.Marshal]::CleanupUnusedObjectsInCurrentContext()
    [System.GC]::Collect()
    [System.GC]::WaitForPendingFinalizers()
}
#endregion
