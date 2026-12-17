#requires -Version 7.2
# Contract tests for scripts/pt-input-layout.ps1 (TSF profile detection, guarded switching,
# conflict/stale-identity refusals, and exact HKL + TSF TIP restoration).
# Uses only an owned dummy WinForms window; never touches PowerToys or installs language packs.
param(
    [string]$Workspace = (Join-Path $env:TEMP "pt-input-layout-test-$([guid]::NewGuid().ToString('N'))")
)
$ErrorActionPreference = 'Stop'
$skill = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
foreach ($name in 'pt-desktop','pt-state-snapshot','pt-foreground-guard','pt-sendinput-chord','pt-input-layout') {
    . "$skill\scripts\$name.ps1"
}

function Require([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw "ASSERTION FAILED: $Message" }
}

if (Test-Path -LiteralPath $Workspace) { throw 'Supply a new test workspace path.' }
[IO.Directory]::CreateDirectory($Workspace) | Out-Null
$results = [Collections.Generic.List[object]]::new()

# 1. Read-only Get-PtInputMethodState probe
$state = Get-PtInputMethodState
Require ($null -ne $state) 'Get-PtInputMethodState returned null.'
Require ($state.LoadedLayouts.Count -ge 1) 'Expected at least one loaded keyboard layout.'
$results.Add([pscustomobject]@{ Name = 'Read-only Get-PtInputMethodState'; Status = 'PASS'; IsTip = $state.IsTipActive; EnglishUsAvailable = $state.EnglishUsAvailable })

# 2. Launch an owned dummy WinForms window to exercise guarded switch/conflict/restore safely
$dummyScript = Join-Path $Workspace 'dummy-window.ps1'
$readyFile = Join-Path $Workspace 'ready.json'
@'
param([Parameter(Mandatory)][string]$ReadyFile)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$form = [Windows.Forms.Form]::new()
$form.Text = 'PT-InputLayout-Test-Target'
$form.StartPosition = 'Manual'
$form.Location = [Drawing.Point]::new(160, 160)
$form.Size = [Drawing.Size]::new(360, 180)
$box = [Windows.Forms.TextBox]::new()
$box.Dock = 'Fill'
$form.Controls.Add($box)
$form.Add_Shown({
    $form.Activate()
    @{ ProcessId = $PID; Hwnd = $form.Handle.ToInt64() } | ConvertTo-Json | Set-Content -LiteralPath $ReadyFile
})
try { [Windows.Forms.Application]::Run($form) } finally { $form.Dispose() }
'@ | Set-Content -LiteralPath $dummyScript -Encoding UTF8

$desktop = Get-PtDesktopSnapshot
$proc = $null
$target = $null
$switchReceipt = $null
try {
    $pwshExe = (Get-Process -Id $PID).Path
    $proc = Start-Process -FilePath $pwshExe -ArgumentList @('-NoProfile','-STA','-File',"`"$dummyScript`"",'-ReadyFile',"`"$readyFile`"") -PassThru
    $ready = Wait-PtCondition -Description 'owned dummy test window' -TimeoutSeconds 12 -Probe {
        if (Test-Path -LiteralPath $readyFile) {
            $t = Get-Content -LiteralPath $readyFile -Raw -EA SilentlyContinue
            if ($t -and $t.Trim().EndsWith('}')) { ConvertFrom-Json $t }
        }
    }
    $target = Get-PtWindowIdentity -Hwnd ([long]$ready.Hwnd)

    # Focus owned dummy window
    Invoke-PtWinApp -Arguments @('focus', '-w', "$($target.hwnd)") -SkipRecording | Out-Null
    Wait-PtCondition -Description 'dummy window foreground' -TimeoutSeconds 5 -Probe { Test-PtForeground -Hwnd $target.hwnd } | Out-Null

    # 3. Snapshot captures both HKL and TSF profile
    $snap = Get-PtKeyboardLayoutSnapshot -Target $target
    Require ($snap.Schema -ceq 'PtKeyboardLayout.v1' -and $snap.Layout -ne 0) 'Snapshot missing valid schema/Layout.'
    $results.Add([pscustomobject]@{ Name = 'Snapshot captures HKL + TSF profile'; Status = 'PASS'; Layout = ('0x{0:X8}' -f ($snap.Layout -band 0xFFFFFFFFL)); TsfKind = if ($snap.TsfProfile) { $snap.TsfProfile.Kind } else { 'none' } })

    # 4. Uninstalled profile is rejected without mutation
    $uninstalledRejected = $false
    try { Set-PtInputProfile -Target $target -Klid '00009999' -LangId 0x9999 | Out-Null }
    catch { $uninstalledRejected = ($_.Exception.Message -match 'not installed/enabled') }
    Require $uninstalledRejected 'Uninstalled profile was not rejected.'
    Require ([PtInputLayout]::Read($target.hwnd) -eq $snap.Layout) 'Layout mutated after uninstalled profile refusal.'
    $results.Add([pscustomobject]@{ Name = 'Uninstalled profile rejected without mutation'; Status = 'PASS' })

    # 5. Stale window identity is rejected
    $staleSnap = ConvertFrom-Json (ConvertTo-Json $snap -Depth 8)
    $staleSnap.Target.processStartTicks--
    $staleRejected = $false
    try { Restore-PtKeyboardLayoutSnapshot -Snapshot $staleSnap -ExpectedLayout @($snap.Layout) | Out-Null }
    catch { $staleRejected = ($_.Exception.Message -match 'identity changed') }
    Require $staleRejected 'Stale target identity was not rejected.'
    $results.Add([pscustomobject]@{ Name = 'Stale target identity rejected'; Status = 'PASS' })

    # 6. Live round-trip switch to installed en-US (0409:00000409), conflict refusal, exact TSF+HKL restore, and idempotent re-restore
    if ($state.EnglishUsAvailable) {
        $switchReceipt = Set-PtInputProfile -Target $target -Klid '00000409' -LangId 0x0409
        Require ([PtInputLayout]::Read($target.hwnd) -eq $switchReceipt.TargetLayout) 'Target HKL did not switch to 0x04090409.'
        if ($snap.TsfProfile) {
            $curTsf = [PtInputLayout]::ReadTsfProfile()
            Require ($curTsf.ProfileType -eq 2 -and $curTsf.LangId -eq 0x0409) 'Active TSF profile did not switch to en-US KeyboardLayout.'
        }

        if ($switchReceipt.Changed) {
            # Verify conflict refusal when ExpectedLayout omits the current post-layout
            $conflictRejected = $false
            try { Restore-PtKeyboardLayoutSnapshot -Snapshot $switchReceipt.OriginalSnapshot -ExpectedLayout @($switchReceipt.OriginalSnapshot.Layout) | Out-Null }
            catch { $conflictRejected = ($_.Exception.Message -match 'conflict') }
            Require $conflictRejected 'Conflict on unexpected layout was not refused.'
            Require ([PtInputLayout]::Read($target.hwnd) -eq $switchReceipt.TargetLayout) 'Conflict refusal altered layout.'
            $results.Add([pscustomobject]@{ Name = 'Foreign/unexpected post-layout conflict refused'; Status = 'PASS' })

            # Exact restore back to original HKL + TSF profile (e.g. exact TIP CLSID/GUID)
            $restored = Restore-PtKeyboardLayoutSnapshot -Snapshot $switchReceipt.OriginalSnapshot -ExpectedLayout @($switchReceipt.TargetLayout)
            Require ($restored.Changed -and $restored.Restored -and $restored.After -eq $snap.Layout) 'Original layout was not restored.'
            if ($snap.TsfProfile) {
                Require (Test-PtTsfProfileEqual $restored.AfterTsfProfile $snap.TsfProfile) 'Exact original TSF profile (CLSID/GUID) was not restored.'
            }
            $results.Add([pscustomobject]@{ Name = 'Live en-US switch + exact HKL/TSF TIP restoration'; Status = 'PASS' })

            # Idempotent second restore must report Changed = $false
            $again = Restore-PtKeyboardLayoutSnapshot -Snapshot $switchReceipt.OriginalSnapshot -ExpectedLayout @($switchReceipt.TargetLayout)
            Require ((-not $again.Changed) -and $again.Restored) 'Second restore unnecessarily reported Changed=True.'
            $results.Add([pscustomobject]@{ Name = 'Idempotent restore after already restored'; Status = 'PASS' })
        } else {
            $results.Add([pscustomobject]@{ Name = 'Live en-US switch (already on en-US no-op)'; Status = 'PASS' })
            # If an enabled non-English TSF TIP exists in User Profile, test TIP -> en-US -> exact TIP restore -> original en-US on the owned dummy window
            $tipEntry = @($state.EnabledUserProfileEntries | Where-Object { $_ -cmatch '^([0-9A-F]{4}):(\{[0-9A-F-]+\})(\{[0-9A-F-]+\})$' -and (-not $_.StartsWith('0409:')) }) | Select-Object -First 1
            $tipMatch = if ($tipEntry) { [regex]::Match($tipEntry, '^([0-9A-F]{4}):(\{[0-9A-F-]+\})(\{[0-9A-F-]+\})$') } else { $null }
            if ($tipMatch -and $tipMatch.Success) {
                $tipLang = [Convert]::ToUInt16($tipMatch.Groups[1].Value, 16)
                $tipClsid = $tipMatch.Groups[2].Value; $tipGuid = $tipMatch.Groups[3].Value
                $tipHkl = [PtInputLayout]::LoadLayoutHandle(('0000' + $tipMatch.Groups[1].Value))
                try {
                    [PtInputLayout]::ActivateTsfProfile(1, $tipLang, $tipClsid, $tipGuid, 0)
                    [PtInputLayout]::Request($target.hwnd, $tipHkl)
                    Wait-PtCondition -Description 'owned dummy TIP activation' -TimeoutSeconds 5 -Probe {
                        $t = [PtInputLayout]::ReadTsfProfile()
                        $t -and $t.ProfileType -eq 1 -and $t.LangId -eq $tipLang -and ($t.Clsid -ieq $tipClsid.Trim('{}'))
                    } | Out-Null
                    $tipSnap = Get-PtKeyboardLayoutSnapshot -Target $target
                    $tipSwitch = Set-PtInputProfile -Target $target -Klid '00000409' -LangId 0x0409
                    Require ($tipSwitch.Changed -and [PtInputLayout]::Read($target.hwnd) -eq $tipSwitch.TargetLayout) 'TIP -> en-US switch failed.'

                    $conflictRejected = $false
                    try { Restore-PtKeyboardLayoutSnapshot -Snapshot $tipSwitch.OriginalSnapshot -ExpectedLayout @($tipSwitch.OriginalSnapshot.Layout) | Out-Null }
                    catch { $conflictRejected = ($_.Exception.Message -match 'conflict') }
                    Require $conflictRejected 'Conflict on unexpected layout was not refused.'
                    $results.Add([pscustomobject]@{ Name = 'Foreign/unexpected post-layout conflict refused'; Status = 'PASS' })

                    $tipRestored = Restore-PtKeyboardLayoutSnapshot -Snapshot $tipSwitch.OriginalSnapshot -ExpectedLayout @($tipSwitch.TargetLayout)
                    Require ($tipRestored.Changed -and $tipRestored.Restored -and (Test-PtTsfProfileEqual $tipRestored.AfterTsfProfile $tipSnap.TsfProfile)) 'Exact TSF TIP CLSID/GUID was not restored.'
                    $results.Add([pscustomobject]@{ Name = 'Live TIP -> en-US -> exact TSF TIP CLSID restoration'; Status = 'PASS' })

                    $tipAgain = Restore-PtKeyboardLayoutSnapshot -Snapshot $tipSwitch.OriginalSnapshot -ExpectedLayout @($tipSwitch.TargetLayout)
                    Require ((-not $tipAgain.Changed) -and $tipAgain.Restored) 'Second restore unnecessarily reported Changed=True.'
                    $results.Add([pscustomobject]@{ Name = 'Idempotent restore after already restored'; Status = 'PASS' })
                } finally {
                    # Return owned window back to original en-US snapshot
                    Restore-PtKeyboardLayoutSnapshot -Snapshot $snap -ExpectedLayout @($tipHkl, $snap.Layout) | Out-Null
                }
            }
        }
        $switchReceipt = $null
    } else {
        $results.Add([pscustomobject]@{ Name = 'Live en-US switch + restore'; Status = 'SKIPPED'; Note = '0409:00000409 not enabled in User Profile' })
    }
} finally {
    if ($switchReceipt -and $target -and [PtDesktop]::IsWindow([IntPtr]$target.hwnd)) {
        try {
            Invoke-PtWinApp -Arguments @('focus', '-w', "$($target.hwnd)") -SkipRecording | Out-Null
            Restore-PtKeyboardLayoutSnapshot -Snapshot $switchReceipt.OriginalSnapshot -ExpectedLayout @($switchReceipt.TargetLayout) | Out-Null
        } catch { Write-Warning "Emergency layout restore failed: $($_.Exception.Message)" }
    }
    if ($target -and [PtDesktop]::IsWindow([IntPtr]$target.hwnd)) {
        [void][PtDesktop]::PostMessage([IntPtr]$target.hwnd, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
    }
    if ($proc -and -not $proc.HasExited) {
        [void]$proc.WaitForExit(5000)
    }
    try { Restore-PtDesktopSnapshot $desktop | Out-Null } catch {}
    Remove-Item -LiteralPath $Workspace -Recurse -Force -EA SilentlyContinue
}

$results | Format-Table -AutoSize
Write-Host "PASS: $($results.Count) pt-input-layout contract checks passed."
