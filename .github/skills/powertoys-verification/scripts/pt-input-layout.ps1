. "$PSScriptRoot\pt-desktop.ps1"
. "$PSScriptRoot\pt-state-snapshot.ps1"
. "$PSScriptRoot\pt-sendinput-chord.ps1"

function Initialize-PtInputLayoutNative {
if (-not ('PtInputLayout' -as [type])) {
    Add-Type @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
public static class PtInputLayout {
    [StructLayout(LayoutKind.Sequential)]
    public struct TF_INPUTPROCESSORPROFILE {
        public uint dwProfileType;
        public ushort langid;
        public Guid clsid;
        public Guid guidProfile;
        public Guid catid;
        public IntPtr hklSubstitute;
        public uint dwCaps;
        public IntPtr hkl;
        public uint dwFlags;
    }

    [ComImport, Guid("71C6E74D-0F28-11D8-A82A-00065B84435C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumTfInputProcessorProfiles {
        [PreserveSig] int Clone(out IEnumTfInputProcessorProfiles ppEnum);
        [PreserveSig] int Next(uint ulCount, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] TF_INPUTPROCESSORPROFILE[] pProfile, out uint pcFetch);
        [PreserveSig] int Reset();
        [PreserveSig] int Skip(uint ulCount);
    }

    [ComImport, Guid("71C6E74C-0F28-11D8-A82A-00065B84435C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITfInputProcessorProfileMgr {
        [PreserveSig] int ActivateProfile(uint dwProfileType, ushort langid, ref Guid clsid, ref Guid guidProfile, IntPtr hkl, uint dwFlags);
        [PreserveSig] int DeactivateProfile(uint dwProfileType, ushort langid, ref Guid clsid, ref Guid guidProfile, IntPtr hkl, uint dwFlags);
        [PreserveSig] int GetProfile(uint dwProfileType, ushort langid, ref Guid clsid, ref Guid guidProfile, IntPtr hkl, out TF_INPUTPROCESSORPROFILE pProfile);
        [PreserveSig] int EnumProfiles(ushort langid, out IEnumTfInputProcessorProfiles ppEnum);
        [PreserveSig] int ReleaseInputProcessor(ref Guid rclsid, uint dwFlags);
        [PreserveSig] int RegisterProfile(ref Guid rclsid, ushort langid, ref Guid guidProfile, [MarshalAs(UnmanagedType.LPWStr)] string pchDesc, uint cchDesc, [MarshalAs(UnmanagedType.LPWStr)] string pchIconFile, uint cchFile, uint uIconIndex, IntPtr hklsubstitute, uint dwPreferredLayout, bool bEnabledByDefault, uint dwFlags);
        [PreserveSig] int UnregisterProfile(ref Guid rclsid, ushort langid, ref Guid guidProfile, uint dwFlags);
        [PreserveSig] int GetActiveProfile(ref Guid catid, out TF_INPUTPROCESSORPROFILE pProfile);
    }

    public sealed class TsfProfile {
        public uint ProfileType;
        public string Kind;
        public ushort LangId;
        public string Clsid;
        public string GuidProfile;
        public long Hkl;
        public uint Flags;
    }

    static readonly Guid CLSID_TF_InputProcessorProfiles = new Guid("33C53A50-F456-4884-B049-85FD643ECFED");
    static readonly Guid GUID_TFCAT_TIP_KEYBOARD = new Guid("34745C63-B2F0-4784-8B67-5E12C8701A31");
    const uint TF_IPPMF_FORSESSION = 0x20000000;
    const uint TF_IPPMF_DONTCARECURRENTINPUTLANGUAGE = 0x00000004;

    [DllImport("user32.dll", SetLastError=true)] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int count, [Out] IntPtr[] layouts);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr LoadKeyboardLayout(string klid, uint flags);
    [DllImport("user32.dll", SetLastError=true)] static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam);

    static ITfInputProcessorProfileMgr CreateProfileMgr() {
        var type = Type.GetTypeFromCLSID(CLSID_TF_InputProcessorProfiles);
        if (type == null) return null;
        return (ITfInputProcessorProfileMgr)Activator.CreateInstance(type);
    }

    static TsfProfile ConvertProfile(TF_INPUTPROCESSORPROFILE p) {
        return new TsfProfile {
            ProfileType = p.dwProfileType,
            Kind = p.dwProfileType == 1 ? "TIP" : (p.dwProfileType == 2 ? "KeyboardLayout" : "Unknown"),
            LangId = p.langid,
            Clsid = p.clsid.ToString(),
            GuidProfile = p.guidProfile.ToString(),
            Hkl = p.hkl.ToInt64(),
            Flags = p.dwFlags
        };
    }

    public static long Read(long hwnd) {
        uint pid;
        var thread = GetWindowThreadProcessId((IntPtr)hwnd, out pid);
        if (thread == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        var layout = GetKeyboardLayout(thread);
        if (layout == IntPtr.Zero) throw new InvalidOperationException("Target thread has no observable keyboard layout.");
        return layout.ToInt64();
    }

    public static long[] LoadedLayouts() {
        var count = GetKeyboardLayoutList(0, null);
        if (count <= 0) return new long[0];
        var values = new IntPtr[count];
        count = GetKeyboardLayoutList(values.Length, values);
        var result = new long[count];
        for (var i = 0; i < count; i++) result[i] = values[i].ToInt64();
        return result;
    }

    public static bool Installed(long layout) {
        foreach (var item in LoadedLayouts()) if (item == layout) return true;
        return false;
    }

    public static long LoadLayoutHandle(string klid) {
        var handle = LoadKeyboardLayout(klid, 0);
        if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        return handle.ToInt64();
    }

    public static void Request(long hwnd, long layout) {
        if (!PostMessage((IntPtr)hwnd, 0x0050, IntPtr.Zero, (IntPtr)layout))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public static TsfProfile ReadTsfProfile() {
        try {
            var mgr = CreateProfileMgr();
            if (mgr == null) return null;
            Guid cat = GUID_TFCAT_TIP_KEYBOARD;
            TF_INPUTPROCESSORPROFILE active;
            if (mgr.GetActiveProfile(ref cat, out active) != 0) return null;
            return ConvertProfile(active);
        } catch {
            return null;
        }
    }

    public static void ActivateTsfProfile(uint profileType, ushort langId, string clsid, string guidProfile, long hkl) {
        var mgr = CreateProfileMgr();
        if (mgr == null) throw new InvalidOperationException("TSF ITfInputProcessorProfileMgr is unavailable.");
        Guid c = string.IsNullOrEmpty(clsid) ? Guid.Empty : new Guid(clsid);
        Guid g = string.IsNullOrEmpty(guidProfile) ? Guid.Empty : new Guid(guidProfile);
        int hr = mgr.ActivateProfile(profileType, langId, ref c, ref g, (IntPtr)hkl,
            TF_IPPMF_FORSESSION | TF_IPPMF_DONTCARECURRENTINPUTLANGUAGE);
        if (hr != 0) Marshal.ThrowExceptionForHR(hr);
    }
}
'@
}
}

function Get-PtUserProfileInputEntries {
    $root = 'HKCU:\Control Panel\International\User Profile'
    $entries = [Collections.Generic.List[string]]::new()
    if (Test-Path -LiteralPath $root) {
        foreach ($sub in @(Get-ChildItem -LiteralPath $root -ErrorAction SilentlyContinue)) {
            $props = Get-ItemProperty -LiteralPath $sub.PSPath -ErrorAction SilentlyContinue
            if (-not $props) { continue }
            foreach ($p in $props.PSObject.Properties) {
                if ($p.Name -cmatch '^[0-9A-Fa-f]{4}:([0-9A-Fa-f]{8}|\{[0-9A-Fa-f-]+\}\{[0-9A-Fa-f-]+\})$') {
                    $entries.Add($p.Name.ToUpperInvariant())
                }
            }
        }
    }
    @($entries | Select-Object -Unique)
}

function Test-PtTsfProfileEqual {
    param($Left, $Right)
    if ($null -eq $Left -and $null -eq $Right) { return $true }
    if ($null -eq $Left -or $null -eq $Right) { return $false }
    ([uint32]$Left.ProfileType -eq [uint32]$Right.ProfileType) -and
    ([uint16]$Left.LangId -eq [uint16]$Right.LangId) -and
    ([string]$Left.Clsid -ieq [string]$Right.Clsid) -and
    ([string]$Left.GuidProfile -ieq [string]$Right.GuidProfile) -and
    (([uint32]$Left.ProfileType -ne 2) -or ([long]$Left.Hkl -eq [long]$Right.Hkl))
}

function Get-PtInputMethodState {
    <#.SYNOPSIS
    Read-only snapshot of active TSF input profile, enabled User Profile layouts, and optional window HKL.
    #>
    [CmdletBinding()]
    param($Target)
    Initialize-PtInputLayoutNative
    $hwndLayout = $null
    if ($Target) {
        Assert-PtWindowIdentity $Target
        $hwndLayout = [PtInputLayout]::Read($Target.hwnd)
    }
    $tsf = [PtInputLayout]::ReadTsfProfile()
    $entries = @(Get-PtUserProfileInputEntries)
    $loaded = @([PtInputLayout]::LoadedLayouts())
    $latinEnabled = ($entries -contains '0409:00000409') -or (@($loaded | Where-Object { ($_ -band 0xFFFF) -eq 0x0409 }).Count -gt 0)
    [pscustomobject]@{
        TargetLayout = $hwndLayout
        TargetLayoutHex = if ($null -ne $hwndLayout) { '0x{0:X8}' -f ($hwndLayout -band 0xFFFFFFFFL) } else { $null }
        LoadedLayouts = @($loaded | ForEach-Object { '0x{0:X8}' -f ($_ -band 0xFFFFFFFFL) })
        TsfProfile = $tsf
        IsTipActive = [bool]($tsf -and $tsf.ProfileType -eq 1)
        EnabledUserProfileEntries = $entries
        EnglishUsAvailable = [bool]$latinEnabled
    }
}

function Get-PtKeyboardLayoutSnapshot {
    <#.SYNOPSIS
    Read an identity-checked window thread's layout and active TSF profile. Does not capture IME composition/conversion.
    #>
    param([Parameter(Mandatory)]$Target)
    Initialize-PtInputLayoutNative
    Assert-PtWindowIdentity $Target
    $layout = [PtInputLayout]::Read($Target.hwnd)
    $tsf = [PtInputLayout]::ReadTsfProfile()
    Assert-PtWindowIdentity $Target
    [pscustomobject]@{
        Schema = 'PtKeyboardLayout.v1'
        Target = [pscustomobject]@{
            hwnd = [long]$Target.hwnd
            processId = [int]$Target.processId
            processStartTicks = [long]$Target.processStartTicks
            className = [string]$Target.className
        }
        Layout = $layout
        TsfProfile = if ($tsf) {
            [pscustomobject]@{
                ProfileType = [uint32]$tsf.ProfileType
                Kind = [string]$tsf.Kind
                LangId = [uint16]$tsf.LangId
                Clsid = [string]$tsf.Clsid
                GuidProfile = [string]$tsf.GuidProfile
                Hkl = [long]$tsf.Hkl
            }
        } else { $null }
    }
}

function Set-PtInputProfile {
    <#.SYNOPSIS
    Switch a foreground identity-checked window to an already-installed keyboard layout via target-scoped WM_INPUTLANGCHANGEREQUEST.
    .NOTES
    Never installs language packs or modifies User Profile. Pure keyboard-layout switches use only target-HWND-scoped
    WM_INPUTLANGCHANGEREQUEST without affecting other applications. Switching away from an active TSF TIP requires
    session-wide TF_IPPMF_FORSESSION and fails closed unless -AllowSessionWideTsfSwitch is explicitly passed on an
    owned disposable desktop. Restore with Restore-PtKeyboardLayoutSnapshot using OriginalSnapshot, ExpectedLayout
    $receipt.TargetLayout, ExpectedTsfProfile $receipt.After.TsfProfile, and -AllowSessionWideTsfSwitch if used.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Target,
        [ValidatePattern('^[0-9A-Fa-f]{8}$')][string]$Klid = '00000409',
        [ValidateRange(1,65535)][uint16]$LangId = 0x0409,
        [ValidateRange(0.5,30)][double]$TimeoutSeconds = 5,
        [switch]$AllowSessionWideTsfSwitch
    )
    Initialize-PtInputLayoutNative
    Assert-PtWindowIdentity $Target
    if ([PtDesktop]::GetForegroundWindow().ToInt64() -ne $Target.hwnd) {
        throw 'Target window must already be foreground before switching input profile; this helper does not activate windows.'
    }
    foreach ($key in 16,17,18,91,92) {
        if (([PtChord]::GetAsyncKeyState($key) -band 0x8000) -ne 0) {
            throw 'A modifier is held; input-profile switch was not requested.'
        }
    }
    $profileTag = ('{0:X4}:{1}' -f $LangId, $Klid.ToUpperInvariant())
    $entries = @(Get-PtUserProfileInputEntries)
    $loaded = @([PtInputLayout]::LoadedLayouts())
    $expectedHklVal = [Convert]::ToInt64($Klid, 16)
    $isAvailable = ($entries -contains $profileTag) -or
        ($expectedHklVal -le 0xFFFF -and @($loaded | Where-Object {
            (($_ -band 0xFFFF) -eq $LangId) -and ((($_ -shr 16) -band 0xFFFF) -eq $expectedHklVal)
        }).Count -gt 0)
    if (-not $isAvailable) {
        throw "Requested input profile '$profileTag' is not installed/enabled in User Profile; no installation attempted."
    }
    $snapshot = Get-PtKeyboardLayoutSnapshot -Target $Target
    $targetHkl = [PtInputLayout]::LoadLayoutHandle($Klid.ToUpperInvariant())
    $targetTsf = if ($snapshot.TsfProfile) {
        [pscustomobject]@{ ProfileType=2; LangId=$LangId; Clsid=[guid]::Empty.ToString(); GuidProfile=[guid]::Empty.ToString(); Hkl=$targetHkl }
    }
    $needsSessionWideTsf = [bool]($snapshot.TsfProfile -and $snapshot.TsfProfile.ProfileType -eq 1)
    $alreadyMatches = ($snapshot.Layout -eq $targetHkl) -and (-not $needsSessionWideTsf)
    if ($alreadyMatches) {
        return [pscustomobject]@{
            OriginalSnapshot = $snapshot
            TargetLayout = $targetHkl
            ProfileTag = $profileTag
            Changed = $false
            UsedSessionWideTsf = $false
            Before = $snapshot
            After = $snapshot
        }
    }
    if ($needsSessionWideTsf -and -not $AllowSessionWideTsfSwitch) {
        throw 'Active TSF TIP requires session-wide TF_IPPMF_FORSESSION (affects all threads on the desktop). Refusing to overwrite unrelated apps; pass -AllowSessionWideTsfSwitch only on an explicitly owned disposable desktop.'
    }
    Assert-PtWindowIdentity $Target
    $mutationStarted = $false
    try {
        if ($needsSessionWideTsf) {
            $mutationStarted = $true
            [PtInputLayout]::ActivateTsfProfile(2, $LangId, '', '', $targetHkl)
        }
        $mutationStarted = $true
        [PtInputLayout]::Request($Target.hwnd, $targetHkl)
        Wait-PtCondition -Description "input profile $profileTag on HWND $($Target.hwnd)" -TimeoutSeconds $TimeoutSeconds -Probe {
            Assert-PtWindowIdentity $Target
            $curHkl = [PtInputLayout]::Read($Target.hwnd)
            if ($curHkl -ne $targetHkl) { return $false }
            if ($needsSessionWideTsf) {
                $curTsf = [PtInputLayout]::ReadTsfProfile()
                return (Test-PtTsfProfileEqual $curTsf $targetTsf)
            }
            $true
        } | Out-Null
        $after = Get-PtKeyboardLayoutSnapshot -Target $Target
        if ($after.Layout -ne $targetHkl -or ($needsSessionWideTsf -and -not (Test-PtTsfProfileEqual $after.TsfProfile $targetTsf))) {
            throw 'Input profile changed before the final switch snapshot.'
        }
    } catch {
        $originalError = $_
        $originalError.Exception.Data['OriginalSnapshot'] = $snapshot
        $originalError.Exception.Data['TargetLayout'] = $targetHkl
        $originalError.Exception.Data['ExpectedTsfProfile'] = $targetTsf
        if ($mutationStarted) {
            try {
                Restore-PtKeyboardLayoutSnapshot -Snapshot $snapshot -ExpectedLayout $targetHkl -ExpectedTsfProfile $targetTsf -AllowSessionWideTsfSwitch:$needsSessionWideTsf | Out-Null
                $originalError.Exception.Data['RolledBack'] = $true
            } catch {
                $originalError.Exception.Data['RolledBack'] = $false
                $originalError.Exception.Data['RollbackError'] = $_.Exception.Message
            }
        }
        throw
    }
    [pscustomobject]@{
        OriginalSnapshot = $snapshot
        TargetLayout = $targetHkl
        ProfileTag = $profileTag
        Changed = $true
        UsedSessionWideTsf = $needsSessionWideTsf
        Before = $snapshot
        After = $after
    }
}

function Restore-PtKeyboardLayoutSnapshot {
    <#.SYNOPSIS
    Restore an explicitly affected foreground thread only from its known owned post-layout.
    .NOTES
    Call after final owned-writer closure and Settings/desktop restoration, before sealing the run.
    Pure keyboard-layout restoration uses target-HWND-scoped WM_INPUTLANGCHANGEREQUEST only.
    Restoring a TSF TIP requires -AllowSessionWideTsfSwitch on an explicitly owned disposable desktop.
    No activation, layout installation, global configuration change, key injection or automatic retry.
    #>
    param(
        [Parameter(Mandatory)]$Snapshot,
        [Parameter(Mandatory)][ValidateCount(1,16)][long[]]$ExpectedLayout,
        $ExpectedTsfProfile,
        [switch]$AllowSessionWideTsfSwitch
    )
    Initialize-PtInputLayoutNative
    if ($Snapshot.Schema -cne 'PtKeyboardLayout.v1' -or
        ($Snapshot.Layout -isnot [long] -and $Snapshot.Layout -isnot [int]) -or
        $Snapshot.Layout -eq 0 -or @($ExpectedLayout | Where-Object { $_ -eq 0 }).Count) {
        throw 'Keyboard-layout restoration requires an original snapshot and explicit nonzero owned post-layouts.'
    }
    Assert-PtWindowIdentity $Snapshot.Target
    $hasTsf = ($Snapshot.PSObject.Properties['TsfProfile'] -and $null -ne $Snapshot.TsfProfile)
    $before = [PtInputLayout]::Read($Snapshot.Target.hwnd)
    $beforeTsf = if ($hasTsf) { [PtInputLayout]::ReadTsfProfile() } else { $null }
    $hklChanged = $before -ne $Snapshot.Layout
    $tsfChanged = $hasTsf -and (-not (Test-PtTsfProfileEqual $beforeTsf $Snapshot.TsfProfile))
    $changed = $hklChanged -or $tsfChanged
    $needsSessionWideTsfRestore = $tsfChanged -and ([uint32]$Snapshot.TsfProfile.ProfileType -eq 1)
    if ($changed) {
        if ($hklChanged -and ($before -notin $ExpectedLayout)) {
            throw 'Keyboard-layout restoration conflict: current layout is neither original nor an expected owned post-state.'
        }
        if ($tsfChanged -and (-not $ExpectedTsfProfile -or -not (Test-PtTsfProfileEqual $beforeTsf $ExpectedTsfProfile))) {
            throw 'TSF restoration conflict: current profile is neither original nor the expected owned post-state.'
        }
        if ($needsSessionWideTsfRestore -and -not $AllowSessionWideTsfSwitch) {
            throw 'Restoring a TSF TIP profile requires session-wide TF_IPPMF_FORSESSION (affects all threads on the desktop); pass -AllowSessionWideTsfSwitch only on an explicitly owned disposable desktop.'
        }
        if ([PtDesktop]::GetForegroundWindow().ToInt64() -ne $Snapshot.Target.hwnd) {
            throw 'Restore the original physical desktop before its keyboard layout; this helper does not activate windows.'
        }
        $origInstalled = [PtInputLayout]::Installed($Snapshot.Layout)
        if (-not $origInstalled -and $hasTsf) {
            $entries = @(Get-PtUserProfileInputEntries)
            $origInstalled = @($entries | Where-Object { $_ -like ('{0:X4}:*' -f [uint16]$Snapshot.TsfProfile.LangId) }).Count -gt 0
        }
        if (-not $origInstalled) {
            throw 'Original keyboard layout is no longer installed; no installation attempted.'
        }
        foreach ($key in 16,17,18,91,92) {
            if (([PtChord]::GetAsyncKeyState($key) -band 0x8000) -ne 0) {
                throw 'A modifier is held; keyboard-layout restoration was not requested.'
            }
        }
        Assert-PtWindowIdentity $Snapshot.Target
        if ([PtInputLayout]::Read($Snapshot.Target.hwnd) -ne $before) {
            throw 'Keyboard-layout restoration conflict: layout changed during the guarded check.'
        }
        if ($hasTsf -and -not (Test-PtTsfProfileEqual ([PtInputLayout]::ReadTsfProfile()) $beforeTsf)) {
            throw 'TSF restoration conflict: profile changed during the guarded check.'
        }
        if ($needsSessionWideTsfRestore) {
            [PtInputLayout]::ActivateTsfProfile([uint32]$Snapshot.TsfProfile.ProfileType, [uint16]$Snapshot.TsfProfile.LangId,
                [string]$Snapshot.TsfProfile.Clsid, [string]$Snapshot.TsfProfile.GuidProfile, [long]$Snapshot.TsfProfile.Hkl)
        }
        [PtInputLayout]::Request($Snapshot.Target.hwnd, $Snapshot.Layout)
        Wait-PtCondition -Description 'original foreground thread keyboard layout' -TimeoutSeconds 5 -Probe {
            Assert-PtWindowIdentity $Snapshot.Target
            if ([PtInputLayout]::Read($Snapshot.Target.hwnd) -ne $Snapshot.Layout) { return $false }
            if ($needsSessionWideTsfRestore) {
                return (Test-PtTsfProfileEqual ([PtInputLayout]::ReadTsfProfile()) $Snapshot.TsfProfile)
            }
            $true
        } | Out-Null
    }
    $after = Get-PtKeyboardLayoutSnapshot -Target $Snapshot.Target
    if ($after.Layout -ne $Snapshot.Layout -or ($needsSessionWideTsfRestore -and -not (Test-PtTsfProfileEqual $after.TsfProfile $Snapshot.TsfProfile))) {
        throw 'Final keyboard-layout comparison failed.'
    }
    [pscustomobject]@{
        Target = $Snapshot.Target
        Original = $Snapshot.Layout
        Before = $before
        After = $after.Layout
        OriginalTsfProfile = if ($hasTsf) { $Snapshot.TsfProfile } else { $null }
        AfterTsfProfile = $after.TsfProfile
        Changed = $changed
        Restored = $true
        Scope = 'Thread keyboard layout and TSF input profile only; intra-IME composition/conversion is not certified.'
    }
}
