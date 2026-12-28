#requires -Version 7.2
foreach($dependency in 'pt-uia','pt-foreground-guard','pt-sendinput-chord'){. "$PSScriptRoot\$dependency.ps1"}

function Invoke-PtQuickAccentGesture {
    <#
    .SYNOPSIS
    Hold a base letter during Quick Accent observations using the shared input lifetime.
    .NOTES
    Run inside a recorded case. The caller owns the editor and its text, file and usage baselines.
    No activation, foreground change, readiness verdict or automatic retry is inferred.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateRange(1,[long]::MaxValue)][long]$WindowHandle,
        [Parameter(Mandatory)][ValidateRange(1,254)][uint16]$KeyCode,
        [ValidateRange(0,254)][uint16]$TriggerCode=0,
        [uint16[]]$Modifiers=@(),
        [ValidateRange(0,10000)][int]$DelayMs=1000,
        [Parameter(Mandatory)][scriptblock]$Observe,
        [object[]]$ArgumentList=@()
    )
    $target=Get-PtWindowIdentity $WindowHandle
    if(-not(Test-PtForeground -Hwnd $WindowHandle)){throw 'The exact owned editor must already be foreground.'}
    $keys=@($Modifiers)+@($KeyCode)
    if($TriggerCode){$keys+=@($TriggerCode)}
    if(@($keys|Select-Object -Unique).Count -ne $keys.Count -or
        @($keys|Where-Object {$_ -lt 1 -or $_ -gt 254}).Count){throw 'Gesture keys must be distinct virtual-key codes in 1..254.'}
    foreach($key in $keys){
        if(([PtChord]::GetAsyncKeyState($key) -band 0x8000) -ne 0){throw "Key $key is already held; no gesture issued."}
    }
    Invoke-PtHeldKeys -Keys @($Modifiers+$KeyCode) -KeyDownDelayMilliseconds 0 -Action {
        Assert-PtWindowIdentity $target
        if(-not(Test-PtForeground -Hwnd $WindowHandle)){throw 'Editor lost foreground before the trigger; no trigger issued.'}
        if($TriggerCode){Send-PtChord -Key $TriggerCode|Out-Null}
        if($DelayMs){Start-Sleep -Milliseconds $DelayMs}
        Assert-PtWindowIdentity $target
        & $Observe $target @ArgumentList
    }
}

function Get-PtQuickAccentDialogControl {
    param([Parameter(Mandatory)]$Target,[Parameter(Mandatory)][string]$AutomationId,
        [Parameter(Mandatory)][string]$ControlType,[switch]$Optional)
    Assert-PtWindowIdentity $Target
    try{Resolve-PtUiElement -Hwnd $Target.hwnd -AutomationId $AutomationId -ControlType $ControlType}
    catch{
        if($Optional -and $_.Exception.Data['PtUiResolutionStatus'] -ceq 'Missing'){return}
        throw
    }
}

function Invoke-PtQuickAccentCharacterDialog {
    <#
    .SYNOPSIS
    Open one character-set draft, then cancel only that same draft if the callback leaves it open.
    .NOTES
    Run inside a recorded case with a captured Settings baseline. The callback receives the owned
    search control and Settings identity; scope its actions to that dialog. Provider errors propagate.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateRange(1,[long]::MaxValue)][long]$WindowHandle,
        [Parameter(Mandatory)][string]$ManageButtonName,
        [Parameter(Mandatory)][scriptblock]$Action,
        [object[]]$ArgumentList=@(),
        [ValidateRange(0.1,30)][double]$TimeoutSeconds=5
    )
    Initialize-PtUiAutomation
    $target=Get-PtWindowIdentity $WindowHandle
    foreach($id in 'CharacterSetsSearchBox','PrimaryButton'){
        $type=if($id -eq 'PrimaryButton'){'Button'}else{'Group'}
        if(Get-PtQuickAccentDialogControl -Target $target -AutomationId $id -ControlType $type -Optional){
            throw 'An existing dialog must be preserved; no character dialog opened.'
        }
    }
    $button=Resolve-PtUiElement -Hwnd $WindowHandle -Name $ManageButtonName -ControlType Button
    if(-not $button.Current.IsEnabled -or $button.Current.IsOffscreen){throw 'Manage character sets must be visible and enabled.'}
    $ownedId=$null;$failure=$null
    try{
        Assert-PtWindowIdentity $target
        $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        $search=Wait-PtCondition -Description 'owned character-set draft' -TimeoutSeconds $TimeoutSeconds -Probe {
            Get-PtQuickAccentDialogControl -Target $target -AutomationId CharacterSetsSearchBox -ControlType Group -Optional
        }
        $ownedId=@($search.GetRuntimeId()) -join ','
        if(-not $ownedId){throw 'Character-set draft has no runtime identity.'}
        & $Action $search $target @ArgumentList
    }catch{$failure=$_}
    finally{
        if($ownedId){
            try{
                $current=Get-PtQuickAccentDialogControl -Target $target -AutomationId CharacterSetsSearchBox -ControlType Group -Optional
                if($current){
                    if((@($current.GetRuntimeId()) -join ',') -cne $ownedId){throw 'Character dialog was replaced; preserving the unowned replacement.'}
                    $cancel=Get-PtQuickAccentDialogControl -Target $target -AutomationId CloseButton -ControlType Button
                    if(-not $cancel.Current.IsEnabled -or $cancel.Current.IsOffscreen){throw 'Owned dialog Cancel is not usable.'}
                    $cancel.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
                    Wait-PtCondition -Description 'owned character-set draft closed' -TimeoutSeconds $TimeoutSeconds -Probe {
                        -not(Get-PtQuickAccentDialogControl -Target $target -AutomationId CharacterSetsSearchBox -ControlType Group -Optional)
                    }|Out-Null
                }
            }catch{
                if($failure){$failure.Exception.Data['CharacterDialogCleanupFailure']=$_.Exception.Message}else{$failure=$_}
            }
        }
    }
    if($failure){throw $failure}
}

function Invoke-PtQuickAccentLlKeyCapture {
    <#
    .SYNOPSIS
    Observe low-level keyboard events (vkCode, up/down, LLKHF_INJECTED, dwExtraInfo) around one action.
    .NOTES
    Read-only WH_KEYBOARD_LL observer on a dedicated message-loop thread; never swallows or modifies keys
    and always unhooks in finally. Intended for QA-HOOKS-INJECTION dwExtraInfo=0x110 verification.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][scriptblock]$Action,
        [object[]]$ArgumentList=@(),
        [ValidateRange(0,5000)][int]$SettleMilliseconds=300
    )
    if(-not ('PtQaLlKeyObserver' -as [type])){
        Add-Type -TypeDefinition @'
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

public sealed class PtQaLlKeyObserver : IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT {
        public uint vkCode, scanCode, flags, time;
        public UIntPtr dwExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MSG {
        public IntPtr hwnd;
        public uint message;
        public UIntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int x, y;
    }
    public sealed class KeyEvent {
        public uint VkCode;
        public bool IsUp;
        public bool Injected;
        public ulong ExtraInfo;
    }
    delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError=true)] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll", SetLastError=true)] static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint idThread, uint Msg, UIntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    readonly ConcurrentQueue<KeyEvent> _events = new ConcurrentQueue<KeyEvent>();
    readonly ManualResetEventSlim _ready = new ManualResetEventSlim(false);
    readonly LowLevelKeyboardProc _proc;
    readonly Thread _thread;
    uint _tid;
    IntPtr _hook;
    int _hookError;

    public PtQaLlKeyObserver() {
        _proc = HookCallback;
        _thread = new Thread(Run) { IsBackground = true };
        _thread.Start();
        if (!_ready.Wait(5000)) throw new TimeoutException("Timed out initializing WH_KEYBOARD_LL observer.");
        if (_hook == IntPtr.Zero) throw new Win32Exception(_hookError, "SetWindowsHookEx(WH_KEYBOARD_LL) failed.");
    }
    void Run() {
        _tid = GetCurrentThreadId();
        _hook = SetWindowsHookEx(13, _proc, IntPtr.Zero, 0);
        if (_hook == IntPtr.Zero) { _hookError = Marshal.GetLastWin32Error(); _ready.Set(); return; }
        _ready.Set();
        MSG msg;
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }
    IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam) {
        if (nCode >= 0) {
            var s = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
            int m = wParam.ToInt32();
            _events.Enqueue(new KeyEvent {
                VkCode = s.vkCode,
                IsUp = (m == 0x0101 || m == 0x0105),
                Injected = (s.flags & 0x10) != 0,
                ExtraInfo = s.dwExtraInfo.ToUInt64()
            });
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }
    public KeyEvent[] Drain() {
        var list = new List<KeyEvent>();
        KeyEvent item;
        while (_events.TryDequeue(out item)) list.Add(item);
        return list.ToArray();
    }
    public void Dispose() {
        if (_tid != 0) PostThreadMessage(_tid, 0x0012, UIntPtr.Zero, IntPtr.Zero);
        if (_thread.IsAlive) _thread.Join(3000);
        _ready.Dispose();
    }
}
'@
    }
    $observer=[PtQaLlKeyObserver]::new()
    try{
        $null=$observer.Drain()
        $result=& $Action @ArgumentList
        if($SettleMilliseconds){Start-Sleep -Milliseconds $SettleMilliseconds}
        [pscustomobject]@{Result=$result;Events=@($observer.Drain())}
    }finally{$observer.Dispose()}
}
