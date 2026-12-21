#requires -Version 7.2
<#
.SYNOPSIS
FancyZones display model, layout plans, scoped file/driver actions, Task View transitions and desktop-case flows.
.NOTES
No live product operations occur on import. Private snapshots stay out of public evidence.
#>
foreach ($dependency in 'pt-file-io','pt-desktop','pt-directory-snapshot','pt-verification-report','pt-uia','pt-session-safety','pt-state-snapshot','pt-foreground-guard','pt-sendinput-chord','pt-shared-events','pt-owned-capture') {
    . "$PSScriptRoot\$dependency.ps1"
}

#region State and canonical JSON file-action tracking
function ConvertTo-PtFancyZonesJsonKey {
    param([System.Text.Json.JsonElement]$Element)
    switch ($Element.ValueKind.ToString()) {
        'Object' {
            $properties = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
            foreach ($property in $Element.EnumerateObject()) {
                $properties.Add($property.Name, (ConvertTo-PtFancyZonesJsonKey $property.Value))
            }
            '{' + (@(foreach ($key in $properties.Keys) {
                (ConvertTo-Json -InputObject $key -Compress) + ':' + $properties[$key]
            }) -join ',') + '}'
        }
        'Array' {
            '[' + (@(foreach ($item in $Element.EnumerateArray()) {
                ConvertTo-PtFancyZonesJsonKey $item
            }) -join ',') + ']'
        }
        'String' { ConvertTo-Json -InputObject $Element.GetString() -Compress }
        default { $Element.GetRawText() }
    }
}

function Get-PtFancyZonesJsonKey {
    param([Parameter(Mandatory)][string]$Json)
    $document = [System.Text.Json.JsonDocument]::Parse($Json)
    try {
        if ($document.RootElement.ValueKind -ne [System.Text.Json.JsonValueKind]::Object) {
            throw 'FancyZones state must be a JSON object.'
        }
        ConvertTo-PtFancyZonesJsonKey $document.RootElement
    } finally { $document.Dispose() }
}
#endregion

#region Display model and editor parameters
if (-not ('PtFancyZonesDisplays' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
public static class PtFancyZonesDisplays {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct MonitorInfo {
        public int Size; public Rect Bounds, Work; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string Device;
    }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct DisplayDevice {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Key;
    }
    public sealed class Monitor {
        public long Handle;
        public string Device, Name, Instance, Serial = "";
        public int Number;
        public uint Dpi;
        public bool Primary, HardwareIdentity;
        public Rect PhysicalBounds, PhysicalWork, LogicalBounds, LogicalWork;
    }
    delegate bool Callback(IntPtr monitor, IntPtr dc, ref Rect bounds, IntPtr data);
    [DllImport("user32.dll", SetLastError=true)] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, Callback callback, IntPtr data);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string device, uint index, ref DisplayDevice info, uint flags);
    [DllImport("user32.dll", SetLastError=true)] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
    [DllImport("user32.dll", SetLastError=true)] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    static MonitorInfo ReadInfo(IntPtr handle) {
        var info = new MonitorInfo { Size=Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(handle, ref info)) throw new Win32Exception();
        return info;
    }
    public static long Target(bool cursor) {
        if (!cursor) return MonitorFromWindow(GetForegroundWindow(), 1).ToInt64();
        Point point;
        if (!GetCursorPos(out point)) throw new Win32Exception();
        return MonitorFromPoint(point, 1).ToInt64();
    }
    public static Monitor[] Read() {
        var old = SetThreadDpiAwarenessContext(new IntPtr(-4));
        if (old == IntPtr.Zero) throw new Win32Exception();
        var result = new List<Monitor>();
        Exception error = null;
        Callback callback = (IntPtr handle, IntPtr dc, ref Rect bounds, IntPtr data) => {
            try {
                var physical = ReadInfo(handle);
                uint x, y;
                int hr = GetDpiForMonitor(handle, 0, out x, out y);
                if (hr != 0) Marshal.ThrowExceptionForHR(hr);
                if (x == 0 || x != y) throw new InvalidOperationException("Unsupported monitor DPI.");
                var prior = SetThreadDpiAwarenessContext(new IntPtr(-1));
                if (prior == IntPtr.Zero) throw new Win32Exception();
                MonitorInfo logical;
                try { logical = ReadInfo(handle); }
                finally {
                    if (SetThreadDpiAwarenessContext(prior) == IntPtr.Zero) throw new Win32Exception();
                }
                var monitor = new Monitor {
                    Handle=handle.ToInt64(), Device=physical.Device, Name=physical.Device, Instance="",
                    Dpi=x, Primary=(physical.Flags & 1)!=0, PhysicalBounds=physical.Bounds,
                    PhysicalWork=physical.Work, LogicalBounds=logical.Bounds, LogicalWork=logical.Work
                };
                string numberSource = physical.Device;
                for (uint index=0; index<128; index++) {
                    var device = new DisplayDevice { Size=Marshal.SizeOf<DisplayDevice>() };
                    if (!EnumDisplayDevicesW(physical.Device, index, ref device, 1)) break;
                    if ((device.Flags & 1)==0 || (device.Flags & 8)!=0) continue;
                    string[] pieces = device.Id.Split('#');
                    monitor.Name = pieces.Length >= 4 ? pieces[1] : device.Id;
                    monitor.Instance = pieces.Length >= 4 ? pieces[2] : "";
                    monitor.HardwareIdentity = true;
                    int separator = device.Name.LastIndexOf('\\');
                    numberSource = separator < 0 ? device.Name : device.Name.Substring(0, separator);
                    break;
                }
                string digits = "";
                foreach (char c in numberSource) if (c >= '0' && c <= '9') digits += c;
                int number;
                monitor.Number = int.TryParse(digits, out number) ? number : 0;
                result.Add(monitor);
                return true;
            } catch (Exception caught) { error=caught; return false; }
        };
        try {
            if (!EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero)) {
                if (error != null) throw error;
                throw new Win32Exception();
            }
            if (result.Count == 0) throw new InvalidOperationException("No active monitors.");
            return result.ToArray();
        } finally {
            if (SetThreadDpiAwarenessContext(old) == IntPtr.Zero) throw new Win32Exception();
        }
    }
}
'@
}

function Get-PtFancyZonesDisplayModel {
    [CmdletBinding()]
    param()
    $monitors = @([PtFancyZonesDisplays]::Read())
    $hardwareStatus = 'Observed'
    $hardwareError = $null
    try { $hardware = @(Get-CimInstance -Namespace root\wmi -ClassName WmiMonitorID -ErrorAction Stop) }
    catch {
        $hardware = @()
        $hardwareStatus = 'ReadError: empty serial fallback requires live host comparison'
        $hardwareError = $_.Exception.Message
    }
    foreach ($entry in $hardware) {
        $parts = $entry.InstanceName -split '\\'
        if ($parts.Count -lt 3) { continue }
        $wmiInstance = $parts[2] -replace '_\d+$', ''
        $serial = -join @($entry.SerialNumberID | Where-Object { $_ -ne 0 } | ForEach-Object { [char]$_ })
        foreach ($monitor in $monitors) {
            if ($monitor.Name -ieq $parts[1] -and
                ($monitor.Instance -ieq $wmiInstance -or $monitor.Instance -ieq $parts[2])) {
                $monitor.Serial = $serial
            }
        }
    }
    $sessionId = [Diagnostics.Process]::GetCurrentProcess().SessionId
    $base = 'Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops'
    $ids = @()
    $current = $null
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($base, $false)
    if ($key) {
        try {
            $bytes = $key.GetValue('VirtualDesktopIDs', $null)
            if ($null -ne $bytes) {
                if ($bytes -isnot [byte[]] -or $bytes.Length % 16) { throw 'Malformed virtual desktop IDs.' }
                $ids = @(for ($i=0; $i -lt $bytes.Length; $i+=16) {
                    [guid]::new([byte[]]$bytes[$i..($i+15)]).ToString('B').ToUpperInvariant()
                })
            }
            $bytes = $key.GetValue('CurrentVirtualDesktop', $null)
            if ($null -ne $bytes) { $current = [guid]::new([byte[]]$bytes).ToString('B').ToUpperInvariant() }
        } finally { $key.Dispose() }
    }
    if (-not $current) {
        $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("Software\Microsoft\Windows\CurrentVersion\Explorer\SessionInfo\$sessionId\VirtualDesktops", $false)
        if ($key) {
            try {
                $bytes = $key.GetValue('CurrentVirtualDesktop', $null)
                if ($null -ne $bytes) { $current = [guid]::new([byte[]]$bytes).ToString('B').ToUpperInvariant() }
            } finally { $key.Dispose() }
        }
    }
    if (-not $current) { $current = if ($ids.Count) { $ids[0] } else { [guid]::Empty.ToString('B').ToUpperInvariant() } }
    [pscustomobject]@{ Monitors=$monitors; CurrentDesktop=$current; DesktopIds=$ids; SessionId=$sessionId
        HardwareIdentityStatus=$hardwareStatus; HardwareIdentityError=$hardwareError }
}

function New-PtFancyZonesEditorParameters {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$DisplayModel,
        [Parameter(Mandatory)][ValidateRange(1,2147483647)][int]$HostProcessId,
        [Parameter(Mandatory)][bool]$Spanning,
        [Parameter(Mandatory)][long]$TargetMonitor
    )
    $monitors = @($DisplayModel.Monitors)
    if (-not $monitors.Count) { throw 'An observed monitor model is required.' }
    if (-not $Spanning -and @($monitors | Where-Object Handle -EQ $TargetMonitor).Count -ne 1) {
        throw 'Editor target must identify exactly one observed monitor.'
    }
    $entries = if ($Spanning) {
        $physical = $monitors.PhysicalBounds
        $logical = $monitors.LogicalWork
        [pscustomobject][ordered]@{
            monitor='FancyZones'; 'monitor-instance-id'='MultiMonitorDevice'
            'monitor-serial-number'=''; 'monitor-number'=0; 'virtual-desktop'=$DisplayModel.CurrentDesktop
            dpi=0; 'top-coordinate'=[int](($logical.Top | Measure-Object -Minimum).Minimum)
            'left-coordinate'=[int](($logical.Left | Measure-Object -Minimum).Minimum)
            'work-area-width'=[int](($logical.Right | Measure-Object -Maximum).Maximum - ($logical.Left | Measure-Object -Minimum).Minimum)
            'work-area-height'=[int](($logical.Bottom | Measure-Object -Maximum).Maximum - ($logical.Top | Measure-Object -Minimum).Minimum)
            'monitor-width'=[int](($physical.Right | Measure-Object -Maximum).Maximum - ($physical.Left | Measure-Object -Minimum).Minimum)
            'monitor-height'=[int](($physical.Bottom | Measure-Object -Maximum).Maximum - ($physical.Top | Measure-Object -Minimum).Minimum)
            'is-selected'=$true
        }
    } else {
        foreach ($monitor in $monitors) {
            [pscustomobject][ordered]@{
                monitor=$monitor.Name; 'monitor-instance-id'=$monitor.Instance
                'monitor-serial-number'=$monitor.Serial; 'monitor-number'=$monitor.Number
                'virtual-desktop'=$DisplayModel.CurrentDesktop; dpi=$monitor.Dpi
                'top-coordinate'=$monitor.LogicalWork.Top; 'left-coordinate'=$monitor.LogicalWork.Left
                'work-area-width'=($monitor.LogicalWork.Right-$monitor.LogicalWork.Left)
                'work-area-height'=($monitor.LogicalWork.Bottom-$monitor.LogicalWork.Top)
                'monitor-width'=($monitor.LogicalBounds.Right-$monitor.LogicalBounds.Left)
                'monitor-height'=($monitor.LogicalBounds.Bottom-$monitor.LogicalBounds.Top)
                'is-selected'=($monitor.Handle -eq $TargetMonitor)
            }
        }
    }
    [pscustomobject][ordered]@{ 'process-id'=$HostProcessId; 'span-zones-across-monitors'=$Spanning; monitors=@($entries) }
}
#endregion

#region Layout plans and serialization models
function Test-PtFancyZonesFrameEqual {
    param([Parameter(Mandatory)]$Actual,[Parameter(Mandatory)]$Expected,
        [ValidateRange(0,10)][int]$Tolerance=2)
    foreach($edge in 'Left','Top','Right','Bottom'){
        if($null -eq $Actual.$edge -or $null -eq $Expected.$edge){throw 'Complete physical frame observations are required.'}
        if([Math]::Abs([double]$Actual.$edge-[double]$Expected.$edge) -gt $Tolerance){return $false}
    }
    return $true
}

function Get-PtFancyZonesRelayoutObservation {
    <#.SYNOPSIS
    Separate the reduced rectangle from the retained requested zone-index stamp.
    #>
    param([Parameter(Mandatory)]$Original,[Parameter(Mandatory)]$Reduced,
        [Parameter(Mandatory)]$Returned,[Parameter(Mandatory)]$ExpectedOneZoneFrame)
    if($Original.ZoneMask -ne 3){throw 'The original zones-1-2 assignment was not established.'}
    [pscustomobject]@{
        FitsRemainingZone=(Test-PtFancyZonesFrameEqual $Reduced.Frame $ExpectedOneZoneFrame)
        ReturnsToOriginalGeometry=(Test-PtFancyZonesFrameEqual $Returned.Frame $Original.Frame)
        ReturnsToOriginalAssignment=($Returned.ZoneMask -eq $Original.ZoneMask)
        OriginalRequestedMask=$Original.ZoneMask
        ReducedObservedMask=$Reduced.ZoneMask
        ReturnedObservedMask=$Returned.ZoneMask
    }
}

function Get-PtFancyZonesMonitorOrdinal {
    param([Parameter(Mandatory)]$EditorParameters,[Parameter(Mandatory)][int]$MonitorNumber)
    if($EditorParameters.'span-zones-across-monitors'){throw 'Combined mode has no individual monitor selection.'}
    $matches=@(for($i=0;$i -lt $EditorParameters.monitors.Count;$i++){
        if($EditorParameters.monitors[$i].'monitor-number' -eq $MonitorNumber){$i+1}
    })
    if($matches.Count -ne 1){throw 'Native monitor number must map uniquely to the current editor input.'}
    $matches[0]
}

function ConvertTo-PtFancyZonesDevice {
    param([Parameter(Mandatory)]$Monitor)
    [pscustomobject][ordered]@{
        monitor=[string]$Monitor.monitor
        'monitor-instance'=[string]$Monitor.'monitor-instance-id'
        'monitor-number'=[int]$Monitor.'monitor-number'
        'serial-number'=[string]$Monitor.'monitor-serial-number'
        'virtual-desktop'=([guid]$Monitor.'virtual-desktop').ToString('B').ToUpperInvariant()
    }
}

function Test-PtFancyZonesNativeDevice {
    param($Left, $Right)
    if ([guid]$Left.'virtual-desktop' -ne [guid]$Right.'virtual-desktop' -or
        $Left.monitor -cne $Right.monitor) { return $false }
    if ($Left.'serial-number' -and $Right.'serial-number' -and
        $Left.'serial-number' -cne $Right.'serial-number') { return $false }
    if ([string]$Left.'monitor-instance' -cne [string]$Right.'monitor-instance') {
        return $Left.'monitor-number' -eq $Right.'monitor-number'
    }
    return $true
}

function ConvertTo-PtFancyZonesLayout {
    param([Parameter(Mandatory)]$Layout, [switch]$DefaultValues)
    if ($Layout.type -cnotin @('blank','focus','columns','rows','grid','priority-grid','custom')) {
        throw 'Unsupported layout type in serialization plan.'
    }
    [pscustomobject][ordered]@{
        uuid=$(if ($DefaultValues -and -not $Layout.uuid) { [guid]::Empty.ToString('B').ToUpperInvariant() } else { ([guid]$Layout.uuid).ToString('B').ToUpperInvariant() })
        type=[string]$Layout.type
        'show-spacing'=$(if ($DefaultValues -and -not $Layout.PSObject.Properties['show-spacing']) { $true } else { [bool]$Layout.'show-spacing' })
        spacing=$(if ($DefaultValues -and -not $Layout.PSObject.Properties['spacing']) { 16 } else { [int]$Layout.spacing })
        'zone-count'=$(if ($DefaultValues -and -not $Layout.PSObject.Properties['zone-count']) { 3 } else { [int]$Layout.'zone-count' })
        'sensitivity-radius'=$(if ($Layout.PSObject.Properties['sensitivity-radius']) { [int]$Layout.'sensitivity-radius' } else { 20 })
    }
}

function ConvertTo-PtFancyZonesNativeLayouts {
    <#.SYNOPSIS
    Project modern assignment JSON through the native reader's first-wins identity map.
    .NOTES
    Native device identity is not the editor's monitor-number-based matching rule.
    This projection alone neither authorizes a write nor proves its producing action.
    #>
    param([Parameter(Mandatory)]$Document)
    $records = [Collections.Generic.List[object]]::new()
    foreach ($record in $Document.'applied-layouts') {
        if (-not $record.device -or -not $record.'applied-layout') {
            throw 'Legacy or malformed assignments need a separate sourced plan.'
        }
        $device = $record.device
        $instance = [string]$device.'monitor-instance'
        $name = [string]$device.monitor
        if (-not $instance -and $name.Contains('#')) {
            $parts = $name.Split('#', 2)
            $name = $parts[0]; $instance = $parts[1]
        }
        $normalized = [pscustomobject][ordered]@{
            device=[pscustomobject][ordered]@{
                monitor=$name; 'monitor-instance'=$instance
                'monitor-number'=[int]$device.'monitor-number'; 'serial-number'=[string]$device.'serial-number'
                'virtual-desktop'=([guid]$device.'virtual-desktop').ToString('B').ToUpperInvariant()
            }
            'applied-layout'=(ConvertTo-PtFancyZonesLayout $record.'applied-layout')
        }
        if (-not @($records | Where-Object { Test-PtFancyZonesNativeDevice $_.device $normalized.device }).Count) {
            $records.Add($normalized)
        }
    }
    [pscustomobject]@{ 'applied-layouts'=@($records) }
}
#endregion

#region Scoped mutation and persistence readiness
function Get-PtFancyZonesSnapshotJson {
    param([Parameter(Mandatory)]$Snapshot, [Parameter(Mandatory)][string]$FileName)
    $entries = @($Snapshot.FileState.Files | Where-Object RelativePath -CEQ $FileName)
    if ($entries.Count -eq 0) { return $null }
    if ($entries.Count -ne 1) { throw 'Snapshot entry is not unique.' }
    ConvertFrom-PtReportJson ([Text.UTF8Encoding]::new($false, $true).GetString(
        [Convert]::FromBase64String($entries[0].Base64)).TrimStart([char]0xFEFF))
}

function Test-PtFancyZonesJsonEqual {
    param($Left, $Right)
    if ($null -eq $Left -or $null -eq $Right) { return $null -eq $Left -and $null -eq $Right }
    (Get-PtFancyZonesJsonKey ($Left | ConvertTo-Json -Depth 80 -Compress)) -ceq
        (Get-PtFancyZonesJsonKey ($Right | ConvertTo-Json -Depth 80 -Compress))
}

function Wait-PtFancyZonesPersistence {
    <#.SYNOPSIS
    Wait for declared persistence readiness and stable selected bytes without adopting them.
    .NOTES
    Snapshots remain private. Stability is a bounded readiness signal, not a writer lock or
    permission to replace expected state. Attribution still runs in the enclosing action.
    #>
    param([Parameter(Mandatory)]$Context,[Parameter(Mandatory)][scriptblock]$Ready,
        [object[]]$ArgumentList=@(),[ValidateRange(0.1,30)][double]$TimeoutSeconds=8)
    $poll=@{Signature=$null;Stable=0;Samples=0;Ready=$false}
    try {
        Wait-PtCondition -Description 'declared FancyZones persistence and selected-file stability' -TimeoutSeconds $TimeoutSeconds -Probe {
            $snapshot=Get-PtFileSetSnapshot -Path $Context.ModuleRoot -FileNames $Context.ExpectedModule.FileNames -MaxBytes 8MB
            $poll.Samples++
            $signature=ConvertTo-Json -InputObject @($snapshot.FileState.Files|Select-Object RelativePath,Length,Sha256) -Compress
            $readyResult=@(& $Ready $snapshot @ArgumentList)
            if($readyResult.Count -ne 1 -or $readyResult[0] -isnot [bool]){throw 'Persistence readiness must return exactly one Boolean.'}
            $poll.Ready=$readyResult[0]
            if($poll.Ready){
                if($signature -ceq $poll.Signature){$poll.Stable++}else{$poll.Stable=1}
            }else{$poll.Stable=0}
            $poll.Signature=$signature
            if($poll.Ready -and $poll.Stable -ge 3){
                [pscustomobject]@{Ready=$true;Samples=$poll.Samples;StableSamples=3}
            }
        }
    } catch {
        $_.Exception.Data['FancyZonesPersistenceReadiness']=[pscustomobject]@{
            Samples=$poll.Samples;Ready=$poll.Ready;StableSamples=$poll.Stable
        }
        throw
    }
}

function Test-PtFancyZonesScopedFileChange {
    <#
    .SYNOPSIS
    Attribute only a predeclared operation's owned records, not its desired product result.
    .NOTES
    A wrong result inside an owned record can still be observed as a product FAIL and
    restored. Unowned records cannot be silently accepted as part of that result.
    Scope must be frozen before input and backed by resource/creation receipts.
    #>
    param(
        [Parameter(Mandatory)][string]$FileName,
        $Before,
        $After,
        [Parameter(Mandatory)]$Scope
    )
    if (Test-PtFancyZonesJsonEqual $Before $After) { return $true }
    if ($null -eq $After) { return $false }
    if ($FileName -ceq 'editor-parameters.json') {
        return $Scope.GeneratedEditorInput -eq $true -and
            $Scope.HostProcessId -gt 0 -and $After.'process-id' -eq $Scope.HostProcessId -and
            $After.'span-zones-across-monitors' -is [bool] -and $After.monitors -is [array] -and
            $After.monitors.Count -gt 0 -and @($After.PSObject.Properties).Count -eq 3
    }
    if ($null -eq $Before) {
        $array = switch -CaseSensitive ($FileName) {
            'custom-layouts.json' { if ($Scope.NewLayoutName) { 'custom-layouts' } }
            'app-zone-history.json' { if (@($Scope.ApplicationPaths).Count) { 'app-zone-history' } }
            'applied-layouts.json' { if (@($Scope.WorkAreas).Count) { 'applied-layouts' } }
            'layout-hotkeys.json' { if (@($Scope.HotkeyDigits).Count) { 'layout-hotkeys' } }
            'default-layouts.json' { if (@($Scope.DefaultOrientations).Count) { 'default-layouts' } }
            'layout-templates.json' { if (@($Scope.TemplateTypes).Count) { 'layout-templates' } }
        }
        if ($FileName -ceq 'last-used-virtual-desktop.json' -and $Scope.TargetDesktop) {
            return $After.'last-used-virtual-desktop' -ceq $Scope.TargetDesktop -and @($After.PSObject.Properties).Count -eq 1
        }
        if (-not $array) { return $false }
        $Before = [pscustomobject]@{ $array=@() }
    }
    $old = ConvertFrom-PtReportJson ($Before | ConvertTo-Json -Depth 80 -Compress)
    $new = ConvertFrom-PtReportJson ($After | ConvertTo-Json -Depth 80 -Compress)
    switch -CaseSensitive ($FileName) {
        'settings.json' {
            foreach ($key in @($Scope.SettingKeys)) {
                $old.properties.PSObject.Properties.Remove($key)
                $new.properties.PSObject.Properties.Remove($key)
            }
        }
        'applied-layouts.json' {
            if ($Scope.NativeSerialization) {
                $old.'applied-layouts' = (ConvertTo-PtFancyZonesNativeLayouts $old).'applied-layouts'
                $normalized = (ConvertTo-PtFancyZonesNativeLayouts $new).'applied-layouts'
                if (@($normalized).Count -ne @($new.'applied-layouts').Count) { return $false }
                for ($i=0; $i -lt @($normalized).Count; $i++) {
                    if (-not (Test-PtFancyZonesJsonEqual $normalized[$i] $new.'applied-layouts'[$i])) { return $false }
                }
            }
            foreach ($document in @($old,$new)) {
                $unowned = @(foreach ($record in $document.'applied-layouts') {
                    $owned = @($Scope.WorkAreas | Where-Object { Test-PtFancyZonesNativeDevice $_ $record.device }).Count -gt 0
                    if (-not $owned) { $record }
                })
                $document.'applied-layouts' = @($unowned | Sort-Object {
                    Get-PtFancyZonesJsonKey ($_ | ConvertTo-Json -Depth 30 -Compress)
                })
            }
        }
        'custom-layouts.json' {
            $oldIds = @($old.'custom-layouts' | ForEach-Object uuid)
            $newIds = @($new.'custom-layouts' | ForEach-Object uuid)
            if (@($newIds | Sort-Object -Unique).Count -ne $newIds.Count) { return $false }
            $created = @($new.'custom-layouts' | Where-Object uuid -CNotIn $oldIds)
            if ($created.Count) {
                if ($created.Count -ne 1 -or -not $Scope.NewLayoutName -or
                    $created[0].name -cne $Scope.NewLayoutName -or
                    $created[0].type -cne $Scope.NewLayoutType) { return $false }
                $id = [guid]::Empty
                if (-not [guid]::TryParse($created[0].uuid, [ref]$id) -or $id -eq [guid]::Empty) { return $false }
            }
            $owned = @($Scope.LayoutIds | Where-Object { $_ }) + @($created | ForEach-Object uuid)
            $old.'custom-layouts' = @($old.'custom-layouts' | Where-Object uuid -CNotIn $owned)
            $new.'custom-layouts' = @($new.'custom-layouts' | Where-Object uuid -CNotIn $owned)
        }
        'app-zone-history.json' {
            $old.'app-zone-history' = @($old.'app-zone-history' | Where-Object 'app-path' -NotIn @($Scope.ApplicationPaths))
            $new.'app-zone-history' = @($new.'app-zone-history' | Where-Object 'app-path' -NotIn @($Scope.ApplicationPaths))
        }
        'layout-hotkeys.json' {
            $old.'layout-hotkeys' = @($old.'layout-hotkeys' | Where-Object key -NotIn @($Scope.HotkeyDigits))
            $new.'layout-hotkeys' = @($new.'layout-hotkeys' | Where-Object key -NotIn @($Scope.HotkeyDigits))
        }
        'default-layouts.json' {
            if($Scope.PSObject.Properties['PredictedDefaults']){
                return Test-PtFancyZonesJsonEqual $Scope.PredictedDefaults $After
            }
            $old.'default-layouts' = @($old.'default-layouts' | Where-Object 'monitor-configuration' -CNotIn @($Scope.DefaultOrientations))
            $new.'default-layouts' = @($new.'default-layouts' | Where-Object 'monitor-configuration' -CNotIn @($Scope.DefaultOrientations))
        }
        'layout-templates.json' {
            $old.'layout-templates' = @($old.'layout-templates' | Where-Object type -CNotIn @($Scope.TemplateTypes))
            $new.'layout-templates' = @($new.'layout-templates' | Where-Object type -CNotIn @($Scope.TemplateTypes))
        }
        'last-used-virtual-desktop.json' {
            return $Scope.TargetDesktop -and
                $After.'last-used-virtual-desktop' -ceq $Scope.TargetDesktop -and
                @($After.PSObject.Properties).Count -eq 1
        }
        default { return $false }
    }
    Test-PtFancyZonesJsonEqual $old $new
}

function Invoke-PtFancyZonesScopedAction {
    <#
    .SYNOPSIS
    Execute one owned UI operation and retain only its independently scoped file changes.
    .DESCRIPTION
    Scope declares owned layout/work-area/application identities and selected setting keys.
    It is deep-copied before Action. Ownership must come from the resource session and
    preceding creation receipts, never from these snapshots. Caller privately persists
    ExpectedState in finally and records the action through the shared recorder.
    No prior-run conflict can be adopted: the current pre-state must match this run's
    expected state byte-for-byte before any UI operation is dispatched.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ref]$ExpectedState,
        [Parameter(Mandatory)]$Scope,
        [Parameter(Mandatory)][scriptblock]$Action,
        [object[]]$ArgumentList=@(),
        [ValidateRange(1,2147483647)][long]$MaxBytes=8MB
    )
    $frozen = ConvertFrom-PtReportJson ($Scope | ConvertTo-Json -Depth 30 -Compress)
    foreach ($key in @('WorkAreas','LayoutIds','ApplicationPaths','SettingKeys','HotkeyDigits','DefaultOrientations','TemplateTypes')) {
        $values = @($frozen.$key | Where-Object { $null -ne $_ })
        $frozen | Add-Member -MemberType NoteProperty -Name $key -Value $values -Force
    }
    $previous = ConvertFrom-PtReportJson ($ExpectedState.Value | ConvertTo-Json -Depth 10 -Compress)
    $oldMap = ConvertTo-PtFileSetSnapshotMap $previous $MaxBytes
    $now = Get-PtFileSetSnapshot -Path $previous.FileState.Path -FileNames $previous.FileNames -MaxBytes $MaxBytes
    $nowMap = ConvertTo-PtFileSetSnapshotMap $now $MaxBytes
    foreach ($name in $previous.FileNames) {
        if (-not (Test-PtDirectoryEntryEqual $oldMap[$name] $nowMap[$name])) {
            throw "Pre-action file conflict; no input dispatched: $name"
        }
    }
    $actionError = $null
    try { & $Action @ArgumentList | Out-Null } catch { $actionError = $_ }
    $after = Get-PtFileSetSnapshot -Path $previous.FileState.Path -FileNames $previous.FileNames -MaxBytes $MaxBytes
    $afterMap = ConvertTo-PtFileSetSnapshotMap $after $MaxBytes
    $accepted = [Collections.Generic.List[string]]::new()
    $conflicts = [Collections.Generic.List[string]]::new()
    $files = [Collections.Generic.List[object]]::new()
    foreach ($name in $previous.FileNames) {
        $valid = Test-PtDirectoryEntryEqual $oldMap[$name] $afterMap[$name]
        if (-not $valid) {
            try {
                $valid = Test-PtFancyZonesScopedFileChange -FileName $name -Scope $frozen `
                    -Before (Get-PtFancyZonesSnapshotJson $previous $name) -After (Get-PtFancyZonesSnapshotJson $after $name)
            } catch { $valid = $false }
            if ($valid) { $accepted.Add($name) } else { $conflicts.Add($name) }
        }
        $entry = if ($valid) { $afterMap[$name] } else { $oldMap[$name] }
        if ($null -ne $entry) { $files.Add($entry) }
    }
    $previous.FileState.Files = @($files | Select-Object RelativePath,Length,Sha256,Base64)
    $ExpectedState.Value = $previous
    $receipt = [pscustomobject]@{ConfirmedFiles=@($accepted);Conflicts=@($conflicts);ActionSucceeded=($null -eq $actionError)}
    if ($conflicts.Count) {
        $error = [InvalidOperationException]::new("Unattributed FancyZones file changes: $($conflicts -join ', ')")
        $error.Data['PtFancyZonesMutationReceipt'] = $receipt
        if ($actionError) { $error.Data['ActionError'] = $actionError.Exception.Message }
        throw $error
    }
    if ($actionError) {
        $actionError.Exception.Data['PtFancyZonesMutationReceipt'] = $receipt
        throw $actionError
    }
    $receipt
}
#endregion

#region Task View shell transition scope
function Get-PtTaskViewSurface {
    param([Parameter(Mandatory)][string]$Title)
    $windows=@(Get-PtNativeWindow -Visible)
    try {
        $foreground=Get-PtForegroundWindow
        if($foreground.Hwnd -notin @($windows.Hwnd)){$windows+=@($foreground)}
    } catch {
        if($_.Exception.Data['PtDesktopStatus'] -cne 'NoForeground'){throw}
    }
    foreach($window in $windows){
        if($window.ClassName -cnotin @('MultitaskingViewFrame','XamlExplorerHostIslandWindow') -or
            $window.Title -cne $Title){continue}
        $process=Get-PtResourceProcessIdentity $window.ProcessId
        if($process.path -ine (Join-Path $env:WINDIR 'explorer.exe')){continue}
        Get-PtWindowIdentity $window.Hwnd
    }
}

function Close-PtTaskViewTransition {
    <#.SYNOPSIS
    Dismiss only an exactly identified test-opened Task View, including normal destruction.
    #>
    param([Parameter(Mandatory)]$Transition,[ValidateRange(0.1,30)][double]$TimeoutSeconds=5)
    if($Transition.State -ceq 'NotOpened'){return}
    if($Transition.State -ceq 'Closed'){return}
    if($Transition.State -cne 'Opened' -or -not $Transition.Surface){
        throw 'Task View transition ownership is unresolved; no closing input sent.'
    }
    if(-not(Test-PtTrackedWindowClosed $Transition.Surface -AllowHidden)){
        Assert-PtWindowIdentity $Transition.Surface
        $matching=@(Get-PtTaskViewSurface -Title $Transition.Title|Where-Object hwnd -EQ $Transition.Surface.hwnd)
        if($matching.Count -ne 1){
            if(Test-PtTrackedWindowClosed $Transition.Surface -AllowHidden){$Transition.State='Closed';return}
            throw 'The tracked Shell surface no longer identifies Task View; no Escape sent.'
        }
        $foreground=Get-PtForegroundWindow
        if($foreground.Hwnd -ne $Transition.Surface.hwnd){
            throw 'The test-opened Task View is no longer foreground; no Escape sent elsewhere.'
        }
        Send-PtChord -Hwnd $Transition.Surface.hwnd -Key 0x1B|Out-Null
        Wait-PtTrackedWindowClosed -Identity $Transition.Surface -AllowHidden -TimeoutSeconds $TimeoutSeconds
    }
    $Transition.State='Closed'
}

function Invoke-PtTaskViewScope {
    <#
    .SYNOPSIS
    Open an initially absent Task View over a tracked fixture and restore the transition.
    .NOTES
    Title is the actual localized Task View caption, not an arbitrary Shell class exemption.
    Transition is assigned before input and retained on failure for the caller's cleanup.
    Desktop creation/pinning and their restoration are separate caller-owned operations.
    #>
    param(
        [Parameter(Mandatory)]$TargetIdentity,
        [Parameter(Mandatory)][ref]$Transition,
        [Parameter(Mandatory)][scriptblock]$Action,
        [object[]]$ArgumentList=@(),
        [string]$Title='Task View',
        [ValidateRange(0.1,30)][double]$TimeoutSeconds=5
    )
    if($Transition.Value -and $Transition.Value.State -cnotin @('NotOpened','Closed')){
        throw 'An earlier Task View transition remains unresolved.'
    }
    Assert-PtWindowIdentity $TargetIdentity
    if(@(Get-PtTaskViewSurface -Title $Title).Count){throw 'Task View already exists; do not adopt or dismiss it.'}
    $state=[pscustomobject]@{State='NotOpened';Target=$TargetIdentity;Surface=$null;Title=$Title}
    $Transition.Value=$state
    $failure=$null
    try {
        Assert-PtForegroundOrAbort -Hwnd $TargetIdentity.hwnd
        $state.State='Opening'
        Send-PtChord -Hwnd $TargetIdentity.hwnd -Mods @(0x5B) -Key 0x09|Out-Null
        $surface=Wait-PtCondition -Description 'new foreground Task View identity' -TimeoutSeconds $TimeoutSeconds -Probe {
            $found=@(Get-PtTaskViewSurface -Title $Title)
            if($found.Count -gt 1){throw 'Ambiguous Task View surface; no ownership inferred.'}
            if($found.Count -eq 1){
                try{$foreground=Get-PtForegroundWindow}catch{
                    if($_.Exception.Data['PtDesktopStatus'] -ceq 'NoForeground'){return $null}
                    throw
                }
                if($foreground.Hwnd -eq $found[0].hwnd){$found[0]}
            }
        }
        $state.Surface=$surface
        $state.State='Opened'
        & $Action $surface @ArgumentList
    } catch {$failure=$_;throw}
    finally {
        try {
            Close-PtTaskViewTransition -Transition $state -TimeoutSeconds $TimeoutSeconds
            Assert-PtWindowIdentity $TargetIdentity
            Assert-PtForegroundOrAbort -Hwnd $TargetIdentity.hwnd
        } catch {
            if($failure){$failure.Exception.Data['TaskViewCleanupFailure']=$_.Exception.Message}
            else{throw}
        }
    }
}
#endregion

#region Driver context, editor, settings and cleanup plan
if (-not ('PtFancyZonesDriverNative' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
public static class PtFancyZonesDriverNative {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr GetPropW(IntPtr window, string name);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr window, out uint key, out byte alpha, out uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out Rect rect, int size);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", SetLastError=true)]
    static extern IntPtr SendMessageTimeoutW(IntPtr window, uint message, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    public static void RefreshEditorInput(long window) {
        uint message = RegisterWindowMessageW("{d8f9c0e3-5d77-4e83-8a4f-7c704c2bfb4a}");
        if (message == 0) throw new Win32Exception();
        IntPtr result;
        if (SendMessageTimeoutW(new IntPtr(window), message, IntPtr.Zero, IntPtr.Zero, 3, 5000, out result)==IntPtr.Zero)
            throw new Win32Exception();
    }
    public static long ZoneMask(long window) { return GetPropW(new IntPtr(window), "FancyZones_zones").ToInt64(); }
    public static object Read(long window) {
        IntPtr handle=new IntPtr(window);
        Rect frame;
        int hr=DwmGetWindowAttribute(handle, 9, out frame, Marshal.SizeOf<Rect>());
        if(hr != 0) Marshal.ThrowExceptionForHR(hr);
        uint color, flags; byte alpha;
        bool alphaRead=GetLayeredWindowAttributes(handle,out color,out alpha,out flags);
        return new {
            Frame=frame, ZoneMask=ZoneMask(window), Dpi=GetDpiForWindow(handle),
            Maximized=IsZoomed(handle), Owner=GetWindow(handle,4).ToInt64(),
            Layered=(GetWindowLongPtr(handle,-20).ToInt64() & 0x80000)!=0,
            AlphaRead=alphaRead, Alpha=alpha, AlphaFlags=flags
        };
    }
}
'@
}

function Get-PtFancyZonesWindowState {
    param([Parameter(Mandatory)]$Identity)
    Assert-PtWindowIdentity $Identity
    $session = Get-PtActiveResourceSession
    $owned = @($session.Windows | Where-Object {
        $_.Ownership -ceq 'Owned' -and -not $_.Closed -and $_.Identity.hwnd -eq $Identity.hwnd
    })
    if ($owned.Count -ne 1) { throw 'Window observations require the exact owned fixture identity.' }
    Assert-PtWindowIdentity $owned[0].Identity
    [pscustomobject]@{
        Identity=$Identity
        Native=([PtFancyZonesDriverNative]::Read($Identity.hwnd))
        Window=(Get-PtNativeWindow -Hwnd $Identity.hwnd)
    }
}

function Assert-PtFancyZonesHost {
    param([Parameter(Mandatory)]$Creation)
    $session = Get-PtActiveResourceSession
    if (-not $session) { throw 'FancyZones driver requires an active resource session.' }
    $registered = @($session.Processes | Where-Object Id -CEQ $Creation.Id)
    $actual = Get-PtResourceProcessIdentity -ProcessId $Creation.ProcessId
    if ($registered.Count -ne 1 -or $registered[0].State -cne 'Started' -or
        $registered[0].ProcessId -ne $Creation.ProcessId -or
        $registered[0].ProcessStartTicks -ne $Creation.ProcessStartTicks -or
        -not $actual -or $actual.processStartTicks -ne $Creation.ProcessStartTicks -or
        $actual.path -ine $Creation.ImagePath) {
        throw 'FancyZones host is not the exact owned live process.'
    }
}

function New-PtFancyZonesDriverContext {
    param(
        [Parameter(Mandatory)]$ExpectedState,
        [Parameter(Mandatory)]$HostCreation,
        [Parameter(Mandatory)]$Settings,
        [Parameter(Mandatory)][string]$EditorPath,
        [Parameter(Mandatory)][string]$PrivateRecoveryDirectory
    )
    Assert-PtFancyZonesHost $HostCreation
    Assert-PtWindowIdentity $Settings
    ConvertTo-PtFileSetSnapshotMap $ExpectedState 8MB | Out-Null
    if ('last-used-virtual-desktop.json' -cnotin $ExpectedState.FileNames) {
        throw 'Snapshot last-used-virtual-desktop.json before module/desktop activation.'
    }
    $root = [IO.Path]::GetFullPath($PrivateRecoveryDirectory).TrimEnd('\')
    if (-not [IO.Directory]::Exists($root) -or
        $root.StartsWith($ExpectedState.FileState.Path, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Use a separate existing private recovery directory.'
    }
    $path = Join-Path $root 'driver-expected-module.json'
    if (Test-Path -LiteralPath $path) { throw 'Driver recovery already exists; retain the original context.' }
    $copy = ConvertFrom-PtReportJson ($ExpectedState | ConvertTo-Json -Depth 10 -Compress)
    [IO.File]::WriteAllText($path, ($copy | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
    [pscustomobject]@{
        ModuleRoot=$copy.FileState.Path; ExpectedModule=$copy; ExpectedSnapshotPath=$path
        HostCreation=$HostCreation; Settings=$Settings; EditorPath=$EditorPath
        EditorCreation=$null; Editor=$null; InMutation=$false; SelectedMonitorNumber=$null
        StopFile=$null
        LayoutIds=@(); ApplicationPaths=@(); HotkeyDigits=@(); DefaultOrientations=@(); TemplateTypes=@()
    }
}

function New-PtFancyZonesDriverScope {
    param([Parameter(Mandatory)]$Context)
    Assert-PtFancyZonesHost $Context.HostCreation
    $model = Get-PtFancyZonesDisplayModel
    $areas = @(foreach ($span in $false,$true) {
        $parameters = New-PtFancyZonesEditorParameters -DisplayModel $model -HostProcessId $Context.HostCreation.ProcessId `
            -Spanning $span -TargetMonitor $model.Monitors[0].Handle
        foreach ($monitor in $parameters.monitors) { ConvertTo-PtFancyZonesDevice $monitor }
    })
    [pscustomobject]@{
        WorkAreas=$areas; LayoutIds=@($Context.LayoutIds); ApplicationPaths=@($Context.ApplicationPaths)
        SettingKeys=@(); HotkeyDigits=@($Context.HotkeyDigits); DefaultOrientations=@($Context.DefaultOrientations)
        TemplateTypes=@($Context.TemplateTypes); GeneratedEditorInput=$false
        HostProcessId=$Context.HostCreation.ProcessId; NativeSerialization=$false
        NewLayoutName=$null; NewLayoutType=$null; TargetDesktop=$null
    }
}

function Invoke-PtFancyZonesDriverAction {
    param(
        [Parameter(Mandatory)]$Context,
        [Parameter(Mandatory)]$Scope,
        [Parameter(Mandatory)][scriptblock]$Action,
        [object[]]$ArgumentList=@()
    )
    $attempt = Get-PtActiveVerificationAttempt
    if (-not $attempt) { throw 'Drive FancyZones inside a recorded verification attempt.' }
    if ($Context.StopFile -and [IO.File]::Exists($Context.StopFile) -and $attempt.Phase -cne 'Cleanup') {
        throw 'Stop requested; no further product action dispatched. Original-state cleanup remains enabled.'
    }
    if ($Context.InMutation) { throw 'Do not nest FancyZones mutation scopes.' }
    $expected = $Context.ExpectedModule
    $Context.InMutation = $true
    $primaryError = $null
    try {
        Invoke-PtFancyZonesScopedAction -ExpectedState ([ref]$expected) -Scope $Scope `
            -Action $Action -ArgumentList $ArgumentList
    } catch {
        $primaryError = $_
        throw
    } finally {
        $Context.InMutation = $false
        $Context.ExpectedModule = $expected
        try {
            Assert-PtReportNoLink $Context.ExpectedSnapshotPath
            Write-PtAtomicText -Path $Context.ExpectedSnapshotPath -Content ($expected | ConvertTo-Json -Depth 12)
        } catch {
            if ($primaryError) { $primaryError.Exception.Data['PrivateRecoveryWriteFailure'] = $_.Exception.Message }
            else { throw }
        }
    }
}

function Open-PtFancyZonesEditor {
    param([Parameter(Mandatory)]$Context)
    Assert-PtFancyZonesHost $Context.HostCreation
    if ($Context.EditorCreation) {
        Assert-PtWindowIdentity $Context.Editor
        return $Context.Editor
    }
    $scope = New-PtFancyZonesDriverScope $Context
    $scope.GeneratedEditorInput = $true
    $scope.NativeSerialization = $true
    Invoke-PtFancyZonesDriverAction -Context $Context -Scope $scope -ArgumentList @($Context) -Action {
        param($driver)
        $settings = ConvertFrom-PtReportJson (Read-PtSharedFileText (Join-Path $driver.ModuleRoot 'settings.json'))
        Get-PtFancyZonesCurrentEditorInput -Context $driver -Spanning $settings.properties.fancyzones_span_zones_across_monitors.value | Out-Null
        $driver.EditorCreation = Invoke-PtOwnedProcessActivation -FilePath $driver.EditorPath -TimeoutSeconds 15 `
            -Action { Invoke-PtSharedEvent -Name FancyZones.ToggleEditor }
        $window = Wait-PtCondition -Description 'owned FancyZones editor main' -TimeoutSeconds 15 -Probe {
            $windows = @(Get-PtNativeWindow -ProcessId $driver.EditorCreation.ProcessId -Visible |
                Where-Object { $_.Title -match 'FancyZones Editor' })
            if ($windows.Count -gt 1) { throw 'Ambiguous FancyZones editor main.' }
            if ($windows.Count -eq 1) { $windows[0] }
        }
        $driver.Editor = Get-PtWindowIdentity $window.Hwnd
        Register-PtCreatedProcessWindows $driver.EditorCreation | Out-Null
        Assert-PtForegroundOrAbort -Hwnd $driver.Editor.hwnd
    } | Out-Null
    $parameters=Get-PtFancyZonesSnapshotJson $Context.ExpectedModule 'editor-parameters.json'
    $selected=@($parameters.monitors|Where-Object 'is-selected' -EQ $true)
    if($selected.Count -ne 1){throw 'Host editor input has no unique selected monitor.'}
    $Context.SelectedMonitorNumber=[int]$selected[0].'monitor-number'
    $Context.Editor
}

function Get-PtFancyZonesCurrentEditorInput {
    <#.SYNOPSIS
    Request the installed host's current editor-input model, without changing its settings.
    .NOTES
    This writes the generated cache and must run inside a GeneratedEditorInput mutation
    scope. Unlike a fixed sleep or persisted Settings value, the reply observes the host.
    No layout-update notification, restart, input gesture or test-result inference occurs.
    #>
    param([Parameter(Mandatory)]$Context, [Parameter(Mandatory)][bool]$Spanning)
    if (-not $Context.InMutation) { throw 'Generated editor input requires an active driver mutation scope.' }
    Assert-PtFancyZonesHost $Context.HostCreation
    $windows = @(Get-PtNativeWindow -ProcessId $Context.HostCreation.ProcessId -ClassName SuperFancyZones)
    if ($windows.Count -ne 1) { throw 'Expected exactly one owned FancyZones message window.' }
    Register-PtCreatedProcessWindows $Context.HostCreation | Out-Null
    $identity = Get-PtWindowIdentity $windows[0].Hwnd
    Wait-PtCondition -Description 'host acknowledges the current work-area mode' -TimeoutSeconds 12 -Probe {
        Assert-PtWindowIdentity $identity
        [PtFancyZonesDriverNative]::RefreshEditorInput($identity.hwnd)
        $document = ConvertFrom-PtReportJson (Read-PtSharedFileText (Join-Path $Context.ModuleRoot 'editor-parameters.json'))
        if ($document.'process-id' -eq $Context.HostCreation.ProcessId -and
            $document.'span-zones-across-monitors' -eq $Spanning -and @($document.monitors).Count -gt 0) {
            $document
        }
    }
}

function Close-PtFancyZonesEditor {
    param([Parameter(Mandatory)]$Context)
    if (-not $Context.EditorCreation) { return }
    $scope = New-PtFancyZonesDriverScope $Context
    $scope.GeneratedEditorInput = $true
    Invoke-PtFancyZonesDriverAction -Context $Context -Scope $scope -ArgumentList @($Context) -Action {
        param($driver)
        Register-PtCreatedProcessWindows $driver.EditorCreation | Out-Null
        Stop-PtOwnedProcess -Creation $driver.EditorCreation -TimeoutSeconds 15 -ArgumentList @($driver.Editor) -RequestExit {
            param($process, $window)
            Close-PtTrackedWindow $window
        } | Out-Null
        $driver.EditorCreation = $null
        $driver.Editor = $null
    } | Out-Null
}

function Invoke-PtFancyZonesElementClick {
    param([Parameter(Mandatory)][long]$Hwnd, [Parameter(Mandatory)]$Element)
    Assert-PtForegroundOrAbort -Hwnd $Hwnd
    $scroll = $null
    if ($Element.TryGetCurrentPattern([Windows.Automation.ScrollItemPattern]::Pattern, [ref]$scroll)) { $scroll.ScrollIntoView() }
    $bounds = $Element.Current.BoundingRectangle
    if ($Element.Current.IsOffscreen -or -not $Element.Current.IsEnabled -or $bounds.Width -le 0 -or $bounds.Height -le 0) {
        throw 'The actual FancyZones control is not clickable.'
    }
    $point = '{0},{1}' -f [int]($bounds.Left+$bounds.Width/2), [int]($bounds.Top+$bounds.Height/2)
    Invoke-PtWinApp -Arguments @('drag',$point,$point,'-w',"$Hwnd",'--hold-ms','30') | Out-Null
}

function Select-PtFancyZonesMonitor {
    param([Parameter(Mandatory)]$Context, [Parameter(Mandatory)][int]$MonitorNumber)
    $hwnd = (Open-PtFancyZonesEditor $Context).hwnd
    $parameters = Get-PtFancyZonesSnapshotJson $Context.ExpectedModule 'editor-parameters.json'
    $ordinal = Get-PtFancyZonesMonitorOrdinal -EditorParameters $parameters -MonitorNumber $MonitorNumber
    $list = Resolve-PtUiElement -Hwnd $hwnd -AutomationId Monitors -ControlType List
    $items = @($list.FindAll([Windows.Automation.TreeScope]::Descendants,
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,
            [Windows.Automation.ControlType]::ListItem)))
    $matching = @($items | Where-Object {
        @($_.FindAll([Windows.Automation.TreeScope]::Descendants,
            [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,"$ordinal"))).Count -gt 0
    })
    $target = Select-PtUniqueUiElement -Elements $matching -Description "actual monitor $MonitorNumber"
    Invoke-PtFancyZonesElementClick -Hwnd $hwnd -Element $target
    Wait-PtCondition -Description 'actual monitor selection readback' -TimeoutSeconds 5 -Probe {
        $selection=$target.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)
        $selection.Current.IsSelected
    }|Out-Null
    $Context.SelectedMonitorNumber=$MonitorNumber
}

function Set-PtFancyZonesBoolean {
    param(
        [Parameter(Mandatory)]$Context,
        [Parameter(Mandatory)][string]$ContainerId,
        [Parameter(Mandatory)][string]$SettingKey,
        [Parameter(Mandatory)][bool]$Value
    )
    $scope = New-PtFancyZonesDriverScope $Context
    $scope.SettingKeys = @($SettingKey)
    if ($SettingKey -ceq 'fancyzones_span_zones_across_monitors') {
        if ($Context.EditorCreation) { throw 'Close the owned editor before changing spanning.' }
        $scope.NativeSerialization = $true
        $scope.GeneratedEditorInput = $true
    } else {
        $scope.WorkAreas = @()
    }
    $result = [pscustomobject]@{Requested=$Value;Actual=$null}
    Invoke-PtFancyZonesDriverAction -Context $Context -Scope $scope -ArgumentList @($Context,$ContainerId,$SettingKey,$Value,$result) -Action {
        param($driver,$containerId,$settingKey,$requested,$output)
        Assert-PtWindowIdentity $driver.Settings
        Assert-PtForegroundOrAbort -Hwnd $driver.Settings.hwnd
        Initialize-PtUiAutomation
        $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$driver.Settings.hwnd)
        $container = Select-PtUniqueUiElement -Description $containerId -Elements @(
            $root.FindAll([Windows.Automation.TreeScope]::Descendants,
                [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$containerId)))
        $scroll = $null
        if ($container.TryGetCurrentPattern([Windows.Automation.ScrollItemPattern]::Pattern,[ref]$scroll)) {
            $scroll.ScrollIntoView()
        }
        $controls = @($container) + @($container.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition))
        $toggle = @(foreach ($element in $controls) {
            $pattern = $null
            if ($element.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern,[ref]$pattern)) {
                $ancestor = $element
                $nestedCard = $false
                while ($ancestor -and -not [Windows.Automation.Automation]::Compare($ancestor, $container)) {
                    if ($ancestor.Current.ControlType -eq [Windows.Automation.ControlType]::Group -and
                        $ancestor.Current.AutomationId) {
                        $nestedCard = $true
                        break
                    }
                    $ancestor = [Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($ancestor)
                }
                if ($nestedCard) { continue }
                [pscustomobject]@{Element=$element;Pattern=$pattern}
            }
        })
        if ($toggle.Count -ne 1) { throw "Expected one actual toggle under $containerId." }
        if (-not $toggle[0].Element.Current.IsEnabled) { throw "The toggle under $containerId is disabled." }
        if (($toggle[0].Pattern.Current.ToggleState -eq 'On') -ne $requested) { $toggle[0].Pattern.Toggle() }
        Wait-PtCondition -Description 'FancyZones setting persistence' -TimeoutSeconds 8 -Probe {
            $json = ConvertFrom-PtReportJson (Read-PtSharedFileText (Join-Path $driver.ModuleRoot 'settings.json'))
            $json.properties.$settingKey.value -eq $requested
        } | Out-Null
        $output.Actual = $toggle[0].Pattern.Current.ToggleState -eq 'On'
        if ($settingKey -ceq 'fancyzones_span_zones_across_monitors') {
            Get-PtFancyZonesCurrentEditorInput -Context $driver -Spanning $requested | Out-Null
        }
    } | Out-Null
    $result
}

function Get-PtFancyZonesGeneralRollback {
    param($Context)
    $original=$Context.OriginalGeneral
    if(-not $original){return}
    $settings=Get-PtFancyZonesSnapshotJson $original 'settings.json'
    if(-not $Context.Host -or $settings.enabled.FancyZones -ne $true){return $original}

    # Leave the off bit in sync with Runner until the Settings toggle starts the host.
    $settings.enabled.FancyZones=$false
    $disabled=Get-PtFancyZonesSnapshotJson $Context.ExpectedGeneral 'settings.json'
    if(-not (Test-PtFancyZonesJsonEqual $settings $disabled)){throw 'Unexpected general settings changes while FancyZones was disabled.'}
    $copy=ConvertFrom-PtReportJson (ConvertTo-Json $original -Depth 12)
    $copy.FileState.Files=@($copy.FileState.Files|Where-Object RelativePath -CNE 'settings.json')+
        @($Context.ExpectedGeneral.FileState.Files|Where-Object RelativePath -CEQ 'settings.json')
    $copy
}

function New-PtFancyZonesCleanupPlan {
    param([Parameter(Mandatory)]$Context,[Parameter(Mandatory)][scriptblock]$SetEnabled)
    if(-not [object]::ReferenceEquals($Context,$global:FzCase)){throw 'Cleanup requires the active finite-case context.'}
    # Private snapshots must stay out of the recorder's serialized step arguments.
    @(
        @{Id='task-view';Phase='Ui';DependsOn=@();Arguments=@();Action={
            $context=$global:FzCase
            if($context.TaskView){Close-PtTaskViewTransition $context.TaskView}
        };Verify={-not $global:FzCase.TaskView -or $global:FzCase.TaskView.State -ceq 'Closed'}},
        @{Id='editor';Phase='Quiesce';DependsOn=@('task-view');Arguments=@();Action={
            $context=$global:FzCase
            if($context.Driver -and $context.Driver.EditorCreation){Close-PtFancyZonesEditor $context.Driver}
        };Verify={@(Get-PtResourceProcessCandidates $global:FzCase.EditorPath).Count -eq 0}},
        @{Id='surface';Phase='Quiesce';DependsOn=@();Arguments=@();Action={
            $context=$global:FzCase
            if($context.Surface){
                Restore-PtPointerPosition $context.Desktop.pointer|Out-Null
                Register-PtCreatedProcessWindows $context.Surface|Out-Null
                Stop-PtOwnedProcess -Creation $context.Surface -TimeoutSeconds 12 -ArgumentList @($context.SurfaceState) -RequestExit {
                    param($identity,$state)
                    [IO.File]::WriteAllText("$state\exit",'exit')
                }|Out-Null
            }
        };Verify={
            $context=$global:FzCase
            if(-not $context.Surface){return $true}
            $current=Get-PtResourceProcessIdentity $context.Surface.ProcessId
            -not $current -or $current.processStartTicks -ne $context.Surface.ProcessStartTicks
        }},
        @{Id='host';Phase='Quiesce';DependsOn=@('editor');Arguments=@($SetEnabled);Action={
            param($setEnabled)
            $context=$global:FzCase
            if($context.Host){
                Register-PtCreatedProcessWindows $context.Host|Out-Null
                Stop-PtOwnedProcess -Creation $context.Host -TimeoutSeconds 15 -ArgumentList @($setEnabled) -RequestExit {
                    param($identity,$restore)
                    & $restore $false|Out-Null
                }|Out-Null
            }
        };Verify={param($setEnabled) @(Get-PtResourceProcessCandidates $global:FzCase.HostPath).Count -eq 0}},
        @{Id='settings-ui';Phase='Quiesce';DependsOn=@('host');Arguments=@();Action={
            $context=$global:FzCase
            if($context.SettingsSnapshot){$context.SettingsRestoration=Restore-PtSettingsUiSnapshot $context.SettingsSnapshot}
        };Verify={-not $global:FzCase.SettingsSnapshot -or $global:FzCase.SettingsRestoration.Restored -eq $true}},
        @{Id='module-files';Phase='Files';DependsOn=@('host','editor','surface');Arguments=@();Action={
            $context=$global:FzCase
            if($context.OriginalModule){
                $expected=if($context.Driver){$context.Driver.ExpectedModule}else{$context.ExpectedModule}
                $receipt=Restore-PtFileSetSnapshot $context.OriginalModule $expected $context.OriginalModule.FileNames
                if(-not $receipt.SelectedFilesMatchBaseline){throw 'Module comparison differs.'}
            }
        };Verify={
            $context=$global:FzCase
            if(-not $context.OriginalModule){return $true}
            (Restore-PtFileSetSnapshot $context.OriginalModule $context.OriginalModule @()).SelectedFilesMatchBaseline
        }},
        @{Id='general-files';Phase='Files';DependsOn=@('host','editor','settings-ui');Arguments=@();Action={
            $context=$global:FzCase
            if($context.OriginalGeneral){
                $baseline=Get-PtFancyZonesGeneralRollback $context
                $receipt=Restore-PtFileSetSnapshot $baseline $context.ExpectedGeneral $baseline.FileNames
                if(-not $receipt.SelectedFilesMatchBaseline){throw 'General comparison differs.'}
            }
        };Verify={
            $context=$global:FzCase
            if(-not $context.OriginalGeneral){return $true}
            $baseline=Get-PtFancyZonesGeneralRollback $context
            (Restore-PtFileSetSnapshot $baseline $baseline @()).SelectedFilesMatchBaseline
        }},
        @{Id='enablement';Phase='Lifecycle';DependsOn=@('module-files','general-files');Arguments=@($SetEnabled);Action={
            param($setEnabled)
            $context=$global:FzCase
            if($context.Host -and $context.OriginalGeneral -and (Get-PtFancyZonesSnapshotJson $context.OriginalGeneral 'settings.json').enabled.FancyZones -eq $true){
                try{& $setEnabled $true|Out-Null}
                finally{if($context.SettingsSnapshot){$context.SettingsRestoration=Restore-PtSettingsUiSnapshot $context.SettingsSnapshot}}
            }
        };Verify={
            $context=$global:FzCase
            if(-not $context.Host -or -not $context.OriginalGeneral){return $true}
            $enabled=(Get-PtFancyZonesSnapshotJson $context.OriginalGeneral 'settings.json').enabled.FancyZones
            $enabled -is [bool] -and @(Get-PtResourceProcessCandidates $context.HostPath).Count -eq [int]$enabled -and
                (Restore-PtFileSetSnapshot $context.OriginalGeneral $context.OriginalGeneral @()).SelectedFilesMatchBaseline -and
                (-not $context.OriginalModule -or (Restore-PtFileSetSnapshot $context.OriginalModule $context.OriginalModule @()).SelectedFilesMatchBaseline)
        }},
        @{Id='desktop-input';Phase='Windows';DependsOn=@('task-view','surface','settings-ui');Arguments=@();Action={
            $context=$global:FzCase
            if($context.Desktop){Restore-PtDesktopSnapshot $context.Desktop|Out-Null}
            if($context.Keyboard){Restore-PtKeyboardLayoutSnapshot $context.Keyboard -ExpectedLayout @($context.Keyboard.Layout)|Out-Null}
            $context.DesktopRestored=$true
        };Verify={$global:FzCase.DesktopRestored -eq $true}}
    )
}
#endregion

#region Finite desktop-case flows and overlay capture
if(-not ('PtFancyZonesCaption' -as [type])){
    Add-Type @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
public static class PtFancyZonesCaption {
    [DllImport("user32.dll",SetLastError=true)]
    static extern IntPtr SendMessageTimeoutW(IntPtr window,uint message,IntPtr w,IntPtr l,uint flags,uint timeout,out IntPtr result);
    public static long Hit(long window,int x,int y) {
        IntPtr result;
        if(SendMessageTimeoutW(new IntPtr(window),0x84,IntPtr.Zero,new IntPtr((y<<16)|(x&0xffff)),3,1000,out result)==IntPtr.Zero)
            throw new Win32Exception();
        return result.ToInt64();
    }
}
'@
}

function Save-PtFancyZonesCasePrivate {
    param([Parameter(Mandatory)][string]$Name,$Value)
    if(-not $FzCase -or [string]::IsNullOrWhiteSpace($FzCase.Private)){throw 'FancyZones case context requires Private directory.'}
    [IO.Directory]::CreateDirectory($FzCase.Private)|Out-Null
    [IO.File]::WriteAllText((Join-Path $FzCase.Private $Name),($Value|ConvertTo-Json -Depth 35),[Text.UTF8Encoding]::new($false))
}

function Show-PtFancyZonesCaseSetting {
    param([Parameter(Mandatory)][string]$Id)
    if(-not $FzCase -or -not $FzCase.Settings){throw 'FancyZones case context requires Settings window identity.'}
    Assert-PtForegroundOrAbort -Hwnd $FzCase.Settings.hwnd
    Initialize-PtUiAutomation
    $root=[Windows.Automation.AutomationElement]::FromHandle([IntPtr]$FzCase.Settings.hwnd)
    $node=Select-PtUniqueUiElement -Description $Id -Elements @($root.FindAll(
        [Windows.Automation.TreeScope]::Descendants,
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$Id)))
    $scroll=$null
    if($node.TryGetCurrentPattern([Windows.Automation.ScrollItemPattern]::Pattern,[ref]$scroll)){$scroll.ScrollIntoView()}
    if($Id -ceq 'EnableFancyZonesToggleSwitch' -and $node.Current.IsOffscreen){
        $ancestor=$node
        while($ancestor){
            $scroll=$null
            if($ancestor.TryGetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern,[ref]$scroll) -and $scroll.Current.VerticallyScrollable){
                $scroll.SetScrollPercent(-1,0);break
            }
            $ancestor=[Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($ancestor)
        }
    }
    $node
}

function Invoke-PtFancyZonesSurfaceCommand {
    param([Parameter(Mandatory)][string]$Command)
    if(-not $FzCase -or [string]::IsNullOrWhiteSpace($FzCase.SurfaceState)){throw 'FancyZones case context requires SurfaceState directory.'}
    $path=Join-Path $FzCase.SurfaceState 'command.txt'
    if(Test-Path $path){throw 'Previous fixture command is pending.'}
    [IO.File]::Delete((Join-Path $FzCase.SurfaceState 'response.json'))
    Write-PtAtomicText -Path $path -Content $Command -Create
    $result=Wait-PtCondition -Description 'owned fixture command response' -TimeoutSeconds 5 -Probe {
        $response=Join-Path $FzCase.SurfaceState 'response.json'
        if(Test-Path $response){
            $json=ConvertFrom-PtReportJson (Read-PtSharedFileText $response)
            if($json.Command -ceq $Command){$json}
        }
    }
    if(-not $result.Success){throw "Fixture rejected operation: $($result.Error)"}
    $result
}

function Start-PtFancyZonesCaseSurface {
    param([string]$FixturePath)
    $exePath=if($FixturePath){$FixturePath}elseif($FzCase -and $FzCase.PSObject.Properties['FixturePath']){$FzCase.FixturePath}else{$null}
    if([string]::IsNullOrWhiteSpace($exePath) -or -not [IO.File]::Exists($exePath)){
        throw 'FancyZones case context requires an existing FixturePath compiled from scripts\fixtures\FancyZonesSurface.cs.'
    }
    [IO.Directory]::CreateDirectory($FzCase.SurfaceState)|Out-Null
    $quotedState='"' + $FzCase.SurfaceState.TrimEnd('\').Replace('"','\"') + '"'
    $FzCase.Surface=Start-PtOwnedProcess -FilePath $exePath -ArgumentList @($quotedState) -Lifetime Run
    $FzCase.SurfaceReady=Wait-PtCondition -Description 'owned test windows ready' -TimeoutSeconds 10 -Probe {
        if(Test-Path "$($FzCase.SurfaceState)\ready.json"){
            ConvertFrom-PtReportJson (Read-PtSharedFileText "$($FzCase.SurfaceState)\ready.json")
        }
    }
    if($FzCase.SurfaceReady.Pid -ne $FzCase.Surface.ProcessId){throw 'Fixture ready PID does not match launch.'}
    Register-PtCreatedProcessWindows $FzCase.Surface|Out-Null
    if($FzCase.Driver){$FzCase.Driver.ApplicationPaths=@($exePath)}
    Invoke-PtFancyZonesSurfaceCommand "hide|$($FzCase.SurfaceReady.Child)"|Out-Null
    Invoke-PtFancyZonesSurfaceCommand "hide|$($FzCase.SurfaceReady.Second)"|Out-Null
}

function Set-PtFancyZonesCaseOption {
    param([Parameter(Mandatory)][string]$Option,[Parameter(Mandatory)][bool]$Value)
    $map=@{
        Shift=@('FancyZonesShiftDragCheckBoxControlHeader','fancyzones_shiftDrag')
        Mouse=@('FancyZonesMouseDragCheckBoxControlHeader','fancyzones_mouseSwitch')
        ShowAll=@('FancyZonesShowZonesOnAllMonitorsCheckBoxControl','fancyzones_show_on_all_monitors')
        Transparent=@('FancyZonesMakeDraggedWindowTransparentCheckBoxControl','fancyzones_makeDraggedWindowTransparent')
        Relayout=@('FancyZonesZoneSetChangeMoveWindows','fancyzones_zoneSetChange_moveWindows')
        History=@('FancyZonesAppLastZoneMoveWindows','fancyzones_appLastZone_moveWindows')
        ActiveMonitor=@('FancyZonesOpenWindowOnActiveMonitor','fancyzones_openWindowOnActiveMonitor')
        Switching=@('FancyZonesWindowSwitchingGroupSettings','fancyzones_windowSwitching')
        Override=@('FancyZonesOverrideSnapHotkeys','fancyzones_overrideSnapHotkeys')
        Across=@('FancyZonesMoveWindowsAcrossAllMonitorsCheckBoxControl','fancyzones_moveWindowAcrossMonitors')
        Quick=@('FancyZonesQuickLayoutSwitch','fancyzones_quickLayoutSwitch')
        Flash=@('FancyZonesFlashZonesOnQuickSwitch','fancyzones_flashZonesOnQuickSwitch')
    }
    if(-not $map.ContainsKey($Option)){throw 'Unknown module option.'}
    $mapping=$map[$Option]
    $current=Get-PtFancyZonesSnapshotJson $FzCase.Driver.ExpectedModule 'settings.json'
    $property=$current.properties.PSObject.Properties[$mapping[1]]
    if(-not $property -or $property.Value.value -isnot [bool]){throw "Expected Boolean setting is unavailable: $Option"}
    if($property.Value.value -eq $Value){
        $actual=ConvertFrom-PtReportJson (Read-PtSharedFileText "$($FzCase.Driver.ModuleRoot)\settings.json")
        if(-not(Test-PtFancyZonesJsonEqual $current $actual)){throw 'No-op setting read found an external change.'}
        return
    }
    Set-PtFancyZonesBoolean -Context $FzCase.Driver -ContainerId $mapping[0] -SettingKey $mapping[1] -Value $Value|Out-Null
}

function Invoke-PtFancyZonesCaseTaskView {
    param([Parameter(Mandatory)]$Target,[Parameter(Mandatory)][scriptblock]$Action,
        [object[]]$ArgumentList=@(),[string]$Title='Task View')
    if($FzCase.TaskView -and $FzCase.TaskView.State -cne 'Closed'){
        throw 'An earlier Task View transition is unresolved.'
    }
    $transition=$null
    try {
        Invoke-PtTaskViewScope -TargetIdentity $Target -Transition ([ref]$transition) `
            -Action $Action -ArgumentList $ArgumentList -Title $Title
    } finally {
        $FzCase.TaskView=$transition
        Save-PtFancyZonesCasePrivate 'task-view-transition.json' $transition
    }
}

function Invoke-PtFancyZonesCaseButton {
    param([Parameter(Mandatory)][string]$AutomationId)
    $element=Resolve-PtUiElement -Hwnd $FzCase.Driver.Editor.hwnd -AutomationId $AutomationId -ControlType Button
    $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Open-PtFancyZonesCaseLayoutProperties {
    param([Parameter(Mandatory)][string]$Name)
    Open-PtFancyZonesEditor $FzCase.Driver|Out-Null
    $button=Resolve-PtUiElement -Hwnd $FzCase.Driver.Editor.hwnd -Name $Name -ControlType Button
    if($button.Current.AutomationId -cne 'EditLayoutButton'){throw 'Named element is not the expected layout edit control.'}
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Wait-PtCondition -Description 'layout properties save control' -TimeoutSeconds 5 -Probe {
        $root=[Windows.Automation.AutomationElement]::FromHandle([IntPtr]$FzCase.Driver.Editor.hwnd)
        $buttons=@($root.FindAll([Windows.Automation.TreeScope]::Descendants,
            [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,'PrimaryButton'))|
            Where-Object {-not $_.Current.IsOffscreen})
        if($buttons.Count -eq 1){$buttons[0]}
    }|Out-Null
}

function Save-PtFancyZonesDefaultEvidence {
    param([Parameter(Mandatory)]$Attempt,[Parameter(Mandatory)][string]$LayoutId,
        [Parameter(Mandatory)][ValidateSet('Horizontal','Vertical')][string]$Orientation)
    if($LayoutId -cnotin $FzCase.Driver.LayoutIds){throw 'Default observation requires a creation-owned custom layout.'}
    $layouts=Get-PtFancyZonesSnapshotJson $FzCase.Driver.ExpectedModule 'custom-layouts.json'
    $layout=@($layouts.'custom-layouts'|Where-Object uuid -CEQ $LayoutId)
    if($layout.Count -ne 1){throw 'Owned layout identity is not unique.'}
    Open-PtFancyZonesCaseLayoutProperties $layout[0].name
    try {
        $selectedId="${Orientation}DefaultLayoutButton"
        $unselectedId="SetLayoutAs${Orientation}DefaultButton"
        $root=[Windows.Automation.AutomationElement]::FromHandle([IntPtr]$FzCase.Driver.Editor.hwnd)
        $buttons=@($root.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)|
            Where-Object {$_.Current.ControlType -eq [Windows.Automation.ControlType]::Button -and
                $_.Current.AutomationId -cin @($selectedId,$unselectedId) -and -not $_.Current.IsOffscreen})
        $button=Select-PtUniqueUiElement -Elements $buttons -Description "actual $Orientation default state"
        $button.SetFocus()
        $ancestor=$button
        while($ancestor){
            $scroll=$null
            if($ancestor.TryGetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern,[ref]$scroll) -and $scroll.Current.VerticallyScrollable){
                $scroll.SetScrollPercent(-1,100)
                break
            }
            $ancestor=[Windows.Automation.TreeWalker]::RawViewWalker.GetParent($ancestor)
        }
        $viewportReadiness=@{Signature=$null;Stable=0}
        Wait-PtCondition -Description 'complete default control inside its viewport' -TimeoutSeconds 5 -Probe {
            $bounds=$button.Current.BoundingRectangle
            $clipped=@(Get-PtControlViewportBounds -Element $button -WindowIdentity $FzCase.Driver.Editor|
                Where-Object {$bounds.Left -lt $_.Left -or $bounds.Top -lt $_.Top -or $bounds.Right -gt $_.Right -or $bounds.Bottom -gt $_.Bottom})
            $signature="$($bounds.Left),$($bounds.Top),$($bounds.Right),$($bounds.Bottom)"
            if(-not $button.Current.IsOffscreen -and $clipped.Count -eq 0){
                if($signature -ceq $viewportReadiness.Signature){$viewportReadiness.Stable++}else{$viewportReadiness.Stable=1}
            }else{$viewportReadiness.Stable=0}
            $viewportReadiness.Signature=$signature
            $viewportReadiness.Stable -ge 2
        }|Out-Null
        $path=New-PtVerificationArtifactPath -Attempt $Attempt -Name "default-$Orientation.png"
        Save-PtOwnedControlScreenshot -Path $path -WindowIdentity $FzCase.Driver.Editor -Element $button `
            -OpaqueBackgroundIdentity $FzCase.Driver.Editor|Out-Null
        $image=Add-PtVerificationArtifact -Attempt $Attempt -Path $path -Kind Screenshot -Description "Exact $Orientation default control; not Save/Cancel or layout-creation controls"
        $state=Add-PtVerificationArtifact -Attempt $Attempt -Path "$path.state.json" -Kind Evidence -Description 'Control runtime identity and complete pre/post capture bounds'
        [pscustomobject]@{Selected=($button.Current.AutomationId -ceq $selectedId);ControlId=$button.Current.AutomationId
            Orientation=$Orientation;LayoutId=$LayoutId;Evidence=@($image,$state)}
    } finally {Invoke-PtFancyZonesCaseButton SecondaryButton}
}

function Get-PtFancyZonesTemplateType {
    param([Parameter(Mandatory)][string]$Name)
    $types=@{Columns='columns';Rows='rows';Grid='grid';Focus='focus';'Priority Grid'='priority-grid';'No layout'='blank'}
    if(-not $types.ContainsKey($Name)){throw "Unsupported layout template: $Name"}
    $types[$Name]
}

function Set-PtFancyZonesCaseZoneCount {
    param([Parameter(Mandatory)][string]$Template,[Parameter(Mandatory)][ValidateRange(1,64)][int]$Count)
    $tag=Get-PtFancyZonesTemplateType $Template
    Open-PtFancyZonesCaseLayoutProperties $Template
    $scope=New-PtFancyZonesDriverScope $FzCase.Driver
    $scope.TemplateTypes=@($tag)
    $FzCase.Driver.TemplateTypes=@($FzCase.Driver.TemplateTypes+$scope.TemplateTypes|Sort-Object -Unique)
    $defaults=Get-PtFancyZonesSnapshotJson $FzCase.Driver.ExpectedModule 'default-layouts.json'
    $referencing=@($defaults.'default-layouts'|Where-Object {$_.layout.type -ceq $tag})
    foreach($reference in $referencing){$reference.layout.'zone-count'=$Count}
    $scope|Add-Member NoteProperty PredictedDefaults $defaults
    Invoke-PtFancyZonesDriverAction -Context $FzCase.Driver -Scope $scope -ArgumentList @($Count,$tag,$defaults) -Action {
        param($count,$type,$predictedDefaults)
        $root=[Windows.Automation.AutomationElement]::FromHandle([IntPtr]$FzCase.Driver.Editor.hwnd)
        $elements=@($root.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)|
            Where-Object {$_.Current.AutomationId -in @('TemplateZoneCount','TemplateZoneSlider') -and -not $_.Current.IsOffscreen})
        $written=$false
        foreach($element in $elements){
            $pattern=$null
            if($element.TryGetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern,[ref]$pattern)){
                $pattern.SetValue($count);$written=$true;break
            }
            if($element.TryGetCurrentPattern([Windows.Automation.ValuePattern]::Pattern,[ref]$pattern)){
                $pattern.SetValue("$count");$written=$true;break
            }
        }
        if(-not $written){throw 'No supported numeric zone-count peer was found.'}
        Invoke-PtFancyZonesCaseButton PrimaryButton
        Wait-PtFancyZonesPersistence -Context $FzCase.Driver -ArgumentList @($type,$count,$predictedDefaults) -Ready {
            param($snapshot,$tag,$expectedCount,$expectedDefaults)
            $templates=Get-PtFancyZonesSnapshotJson $snapshot 'layout-templates.json'
            $savedDefaults=Get-PtFancyZonesSnapshotJson $snapshot 'default-layouts.json'
            @($templates.'layout-templates'|Where-Object {$_.type -ceq $tag -and $_.'zone-count' -eq $expectedCount}).Count -eq 1 -and
                (Test-PtFancyZonesJsonEqual $savedDefaults $expectedDefaults)
        }|Out-Null
    }|Out-Null
}

function Apply-PtFancyZonesCaseLayout {
    param([Parameter(Mandatory)][string]$Name,[int]$MonitorNumber=0)
    Open-PtFancyZonesEditor $FzCase.Driver|Out-Null
    if($MonitorNumber){Select-PtFancyZonesMonitor $FzCase.Driver $MonitorNumber}
    $parameters=Get-PtFancyZonesSnapshotJson $FzCase.Driver.ExpectedModule 'editor-parameters.json'
    $monitors=@($parameters.monitors|Where-Object 'monitor-number' -EQ $FzCase.Driver.SelectedMonitorNumber)
    if($monitors.Count -ne 1){throw 'Current editor selection is not uniquely bound to a native monitor.'}
    $device=ConvertTo-PtFancyZonesDevice $monitors[0]
    $custom=Get-PtFancyZonesSnapshotJson $FzCase.Driver.ExpectedModule 'custom-layouts.json'
    $layouts=@($custom.'custom-layouts'|Where-Object name -CEQ $Name)
    if($layouts.Count -gt 1){throw 'Layout expectation is ambiguous.'}
    $expectation=if($layouts.Count){@{Uuid=$layouts[0].uuid}}else{@{Type=Get-PtFancyZonesTemplateType $Name}}
    $scope=New-PtFancyZonesDriverScope $FzCase.Driver
    Invoke-PtFancyZonesDriverAction -Context $FzCase.Driver -Scope $scope -ArgumentList @($Name,$device,$expectation) -Action {
        param($name,$targetDevice,$expectedLayout)
        $card=Resolve-PtUiElement -Hwnd $FzCase.Driver.Editor.hwnd -Name $name -ControlType ListItem
        Invoke-PtFancyZonesElementClick -Hwnd $FzCase.Driver.Editor.hwnd -Element $card
        Wait-PtFancyZonesPersistence -Context $FzCase.Driver -ArgumentList @($card,$targetDevice,$expectedLayout) -Ready {
            param($snapshot,$selectedCard,$deviceId,$layoutId)
            $selection=$null
            if(-not $selectedCard.TryGetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern,[ref]$selection)){
                throw 'Layout card has no independent selection readback.'
            }
            $applied=ConvertTo-PtFancyZonesNativeLayouts (Get-PtFancyZonesSnapshotJson $snapshot 'applied-layouts.json')
            $matching=@($applied.'applied-layouts'|Where-Object {Test-PtFancyZonesNativeDevice $deviceId $_.device})
            if($matching.Count -ne 1){return $false}
            $layout=$matching[0].'applied-layout'
            $selection.Current.IsSelected -and $(if($layoutId.Uuid){$layout.uuid -ieq $layoutId.Uuid}else{$layout.type -ceq $layoutId.Type})
        }|Out-Null
    }|Out-Null
}

function Copy-PtFancyZonesCaseTemplate {
    param([Parameter(Mandatory)][ValidateSet('Columns','Rows','Grid')][string]$Template)
    Open-PtFancyZonesEditor $FzCase.Driver|Out-Null
    $before=Get-PtFancyZonesSnapshotJson $FzCase.Driver.ExpectedModule 'custom-layouts.json'
    $maximum=0
    foreach($layout in @($before.'custom-layouts')){
        $name=[string]$layout.name
        if(-not $name.StartsWith($Template,[StringComparison]::CurrentCulture)){continue}
        $open=$name.LastIndexOf('(')
        $close=$name.LastIndexOf(')')
        $index=0
        if($open -ge 0 -and $close -gt $open -and [int]::TryParse($name.Substring($open+1,$close-$open-1),[ref]$index)){
            $maximum=[Math]::Max($maximum,$index)
        }
    }
    $newName="$Template ($($maximum+1))"
    Open-PtFancyZonesCaseLayoutProperties $Template
    $scope=New-PtFancyZonesDriverScope $FzCase.Driver
    $scope.NewLayoutName=$newName;$scope.NewLayoutType='grid'
    Invoke-PtFancyZonesDriverAction -Context $FzCase.Driver -Scope $scope -ArgumentList @($newName,@($before.'custom-layouts'.uuid)) -Action {
        param($expectedName,$originalIds)
        Invoke-PtFancyZonesCaseButton createFromTemplateLayoutButton
        Wait-PtFancyZonesPersistence -Context $FzCase.Driver -ArgumentList @($expectedName,$originalIds) -Ready {
            param($snapshot,$name,$oldIds)
            $layouts=Get-PtFancyZonesSnapshotJson $snapshot 'custom-layouts.json'
            @($layouts.'custom-layouts'|Where-Object {$_.name -ceq $name -and $_.uuid -cnotin $oldIds}).Count -eq 1
        }|Out-Null
    }|Out-Null
    $after=Get-PtFancyZonesSnapshotJson $FzCase.Driver.ExpectedModule 'custom-layouts.json'
    $created=@($after.'custom-layouts'|Where-Object { $_.uuid -cnotin @($before.'custom-layouts'.uuid) -and $_.name -ceq $newName })
    if($created.Count -ne 1){throw 'Template duplication did not produce one uniquely identified owned layout.'}
    $FzCase.Driver.LayoutIds+=@($created[0].uuid)
    $created[0]
}

function Show-PtFancyZonesCaseWindow {
    param([Parameter(Mandatory)]$Target,[switch]$Backgrounds)
    if($FzCase.Driver.EditorCreation){Close-PtFancyZonesEditor $FzCase.Driver}
    if($Backgrounds){
        foreach($background in $FzCase.SurfaceReady.Backgrounds){
            Invoke-PtFancyZonesSurfaceCommand "show|$background"|Out-Null
            Assert-PtForegroundOrAbort -Hwnd $background
        }
    }
    Invoke-PtFancyZonesSurfaceCommand "show|$($Target.hwnd)"|Out-Null
    Invoke-PtFancyZonesSurfaceCommand "focus|$($Target.hwnd)"|Out-Null
    Assert-PtForegroundOrAbort -Hwnd $Target.hwnd
}

function Get-PtFancyZonesCaseMoveEvents {
    param([Parameter(Mandatory)]$Target,[Parameter(Mandatory)][long]$Since)
    $path=Join-Path $FzCase.SurfaceState 'events.ndjson'
    if(-not(Test-Path $path)){return @()}
    @((Read-PtSharedFileText $path) -split "`n"|Where-Object {$_}|ForEach-Object {ConvertFrom-PtReportJson $_}|
        Where-Object {$_.Hwnd -eq $Target.hwnd -and $_.Ticks -ge $Since})
}

function Invoke-PtFancyZonesCaseDrag {
    param([Parameter(Mandatory)]$Target,[Parameter(Mandatory)][int]$X,[Parameter(Mandatory)][int]$Y,
        [Parameter(Mandatory)][scriptblock]$During,[object[]]$ArgumentList=@(),[switch]$Cancel)
    Assert-PtWindowIdentity $Target
    Assert-PtForegroundOrAbort -Hwnd $Target.hwnd
    Initialize-PtTaskbarNative
    foreach($key in 1,2,4){if(([PtChord]::GetAsyncKeyState($key)-band 0x8000)-ne 0){throw 'A mouse button is already held.'}}
    $frame=(Get-PtFancyZonesWindowState $Target).Native.Frame
    $point=$null
    foreach($dx in 150,250,80){
        foreach($dy in 20,10,30){
            $px=[int]($frame.Left+$dx);$py=[int]($frame.Top+$dy)
            if($px -ge $frame.Right-40 -or $py -ge $frame.Bottom){continue}
            if([PtTaskbarNative]::PointWindow($px,$py) -eq $Target.hwnd -and
                [PtFancyZonesCaption]::Hit($Target.hwnd,$px,$py) -eq 2){$point=@{X=$px;Y=$py};break}
        }
        if($point){break}
    }
    if(-not $point){throw 'No unobscured physical caption hit on the owned fixture.'}
    Send-PtTaskbarMouse -Kind Move -X $point.X -Y $point.Y|Out-Null
    if([PtTaskbarNative]::PointWindow($point.X,$point.Y) -ne $Target.hwnd){throw 'Caption became occluded.'}
    $ticks=[Diagnostics.Stopwatch]::GetTimestamp()
    Send-PtTaskbarMouse -Kind Down|Out-Null
    try {
        for($i=1;$i -le 16;$i++){
            Send-PtTaskbarMouse -Kind Move -X ([int]($point.X+($X-$point.X)*$i/16)) -Y ([int]($point.Y+($Y-$point.Y)*$i/16))|Out-Null
            Start-Sleep -Milliseconds 20
        }
        Wait-PtCondition -Description 'actual owned modal move begins' -TimeoutSeconds 3 -Probe {
            @(Get-PtFancyZonesCaseMoveEvents $Target $ticks|Where-Object Kind -CEQ 'MoveBegin').Count -eq 1
        }|Out-Null
        & $During @ArgumentList
        if($Cancel){Send-PtChord -Hwnd $Target.hwnd -Key 0x1B|Out-Null}
    } finally {Send-PtTaskbarMouse -Kind Up|Out-Null}
    Wait-PtCondition -Description 'actual owned modal move ends' -TimeoutSeconds 3 -Probe {
        @(Get-PtFancyZonesCaseMoveEvents $Target $ticks|Where-Object Kind -CEQ 'MoveEnd').Count -eq 1
    }|Out-Null
    $FzCase.LastMoveEvents=@(Get-PtFancyZonesCaseMoveEvents $Target $ticks)
}

function Get-PtFancyZonesCaseOverlays {
    Register-PtCreatedProcessWindows $FzCase.Host|Out-Null
    @(Get-PtNativeWindow -ProcessId $FzCase.Host.ProcessId -ClassName FancyZones_ZonesOverlay)
}

function Save-PtFancyZonesCaseOverlayCapture {
    param([Parameter(Mandatory)]$Attempt,[Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)]$Region,[Parameter(Mandatory)][int]$MonitorIndex)
    Register-PtCreatedProcessWindows $FzCase.Surface|Out-Null
    $monitor=$FzCase.DisplayModel.Monitors[$MonitorIndex].PhysicalWork
    $backgrounds=@($FzCase.SurfaceReady.BackgroundInfo|Where-Object {
        $_.Area.Left -eq $monitor.Left -and $_.Area.Top -eq $monitor.Top -and
        $_.Area.Right -eq $monitor.Right -and $_.Area.Bottom -eq $monitor.Bottom
    })
    if($backgrounds.Count -ne 1){throw 'No exact opaque fixture background for the selected physical monitor.'}
    $background=Get-PtWindowIdentity $backgrounds[0].Hwnd
    $identities=@($background)+@(Get-PtFancyZonesCaseOverlays|Where-Object {
        $_.Visible -and $_.Rect.Left -lt ($Region.Left+$Region.Width) -and
        $_.Rect.Right -gt $Region.Left -and $_.Rect.Top -lt ($Region.Top+$Region.Height) -and $_.Rect.Bottom -gt $Region.Top
    }|ForEach-Object {Get-PtWindowIdentity $_.Hwnd})
    $path=New-PtVerificationArtifactPath -Attempt $Attempt -Name "$Name.png"
    Save-PtOwnedScreenshot -Path $path -WindowIdentity $identities -OpaqueBackgroundIdentity $background -Region $Region|Out-Null
    Add-PtVerificationArtifact -Attempt $Attempt -Path "$path.state.json" -Kind Evidence -Description 'Original before/after owned overlay scene'|Out-Null
    Add-PtVerificationArtifact -Attempt $Attempt -Path $path -Kind Screenshot -Description 'Live owned zone overlay region; actual pixels require review'
}
#endregion
