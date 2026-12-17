#requires -Version 7.2
param([string]$Workspace = (Join-Path $env:TEMP "pt-driver-lint-$([Guid]::NewGuid().ToString('N'))"))
$ErrorActionPreference = 'Stop'
$helpers = Split-Path $PSScriptRoot -Parent
. "$helpers\pt-driver-lint.ps1"
if (Test-Path -LiteralPath $Workspace) { throw 'Use a new test workspace.' }
[IO.Directory]::CreateDirectory($Workspace) | Out-Null
$results = [Collections.Generic.List[object]]::new()
function Require([bool]$Value,[string]$Message) { if (-not $Value) { throw $Message } }
function Check([string]$Name,[scriptblock]$Body) {
    try { & $Body | Out-Null; $results.Add([pscustomobject]@{ Name = $Name; Status = 'PASS' }) }
    catch { $results.Add([pscustomobject]@{ Name = $Name; Status = 'FAIL'; Error = $_.Exception.Message }); throw }
    finally { ConvertTo-Json -InputObject @($results) -Depth 8 | Set-Content -LiteralPath "$Workspace\results.json" }
}

Check 'Get-PtHelperSignatures extracts exact parameters and return keys without dot-sourcing' {
    $sg = @(Get-PtHelperSignatures -Pattern '^Get-PtSgFlowConfiguration$')
    Require ($sg.Count -eq 1 -and $sg[0].Script -eq 'pt-shortcut-guide-flow.ps1') 'Missing Get-PtSgFlowConfiguration'
    Require ('HoldAction' -in $sg[0].ReturnKeys -and 'HoldMilliseconds' -in $sg[0].ReturnKeys) 'Missing return keys on Get-PtSgFlowConfiguration'

    $tb = @(Get-PtHelperSignatures -ScriptPattern '^pt-shortcut-guide-taskbar\.ps1$' -Pattern '^Invoke-PtTaskbarSlot$')
    Require ($tb.Count -eq 1 -and $tb[0].Signature -match '-Slot\*' -and $tb[0].Signature -match '-TargetIdentity\*') 'Missing mandatory param markers'
    Require ('ForegroundHwnd' -in $tb[0].ReturnKeys -and 'WindowsHeldAfter' -in $tb[0].ReturnKeys) 'Missing Invoke-PtTaskbarSlot return keys'
}

Check 'Test-PtDriverScript accepts valid drivers and ignores local helper functions' {
    $good = Join-Path $Workspace 'good-driver.ps1'
    @'
function Invoke-PtLocalHelper { param([string]$Foo) $Foo }
Invoke-PtLocalHelper -Foo 'ok'
$slots = Get-PtTaskbarSlots
$slot = Find-PtTaskbarSlot -Slots $slots -AppIdPattern 'Notepad'
Invoke-PtTaskbarSlot -Slot $slot.Slot -TargetIdentity $id -WhileWindowsHeld -WindowsKey 0x5B -ErrorAction Stop
Assert-PtShortcutGuideTaskbarRestored -Snapshot $before
'@ | Set-Content -LiteralPath $good
    $r = Test-PtDriverScript -Path $good -ThrowOnError
    Require ($r.Valid -and $r.IssueCount -eq 0 -and $r.CheckedCalls -eq 4) "Unexpected lint result: $($r | ConvertTo-Json -Compress)"
}

Check 'Test-PtDriverScript catches unknown helper, invalid parameter, duplicate parameter, missing mandatory parameter, and syntax errors' {
    $bad = Join-Path $Workspace 'bad-driver.ps1'
    @'
Test-PtUiSnapshot -Tree $t
Assert-PtShortcutGuideTaskbarRestored -Before $snap
Invoke-PtTaskbarSlot -Slot 1 -Slot 2 -TargetIdentity $id
Resolve-PtUiElement -Hwnd $hwnd -AutomationId 'ShortcutGuide_SearchBox'
'@ | Set-Content -LiteralPath $bad
    $r = Test-PtDriverScript -Path $bad
    Require (-not $r.Valid -and $r.IssueCount -eq 5) "Expected 5 issues (incl. missing -Snapshot and -ControlType), got $($r.IssueCount): $($r.Issues | ConvertTo-Json -Compress)"
    Require (@($r.Issues | Where-Object { $_.Kind -eq 'UnknownCommand' -and $_.Command -eq 'Test-PtUiSnapshot' }).Count -eq 1) 'Missed UnknownCommand'
    Require (@($r.Issues | Where-Object { $_.Kind -eq 'UnknownParameter' -and $_.Detail -match '-Snapshot' }).Count -eq 1) 'Missed UnknownParameter with valid param hint'
    Require (@($r.Issues | Where-Object { $_.Kind -eq 'DuplicateParameter' -and $_.Command -eq 'Invoke-PtTaskbarSlot' }).Count -eq 1) 'Missed DuplicateParameter'
    Require (@($r.Issues | Where-Object { $_.Kind -eq 'MissingMandatoryParameter' -and $_.Command -eq 'Resolve-PtUiElement' -and $_.Detail -match '-ControlType' }).Count -eq 1) 'Missed MissingMandatoryParameter for -ControlType'

    $threw = $false
    try { Test-PtDriverScript -Path $bad -ThrowOnError | Out-Null } catch { $threw = $_.Exception.Message -match 'Driver lint failed \(5 issue' }
    Require $threw '-ThrowOnError did not throw formatted summary'

    $syn = Join-Path $Workspace 'syntax-bad.ps1'
    'function Broken { param($x' | Set-Content -LiteralPath $syn
    $rs = Test-PtDriverScript -Path $syn
    Require (-not $rs.Valid -and @($rs.Issues | Where-Object Kind -eq 'SyntaxError').Count -ge 1) 'Missed SyntaxError'
}

Check 'Test-PtDriverScript produces zero false positives on templates\verification-run.ps1 and Test-PtShortcutGuideTaskbarFlow.ps1' {
    $tpl = Test-PtDriverScript -Path (Join-Path (Split-Path $helpers -Parent) 'templates\verification-run.ps1') -ThrowOnError
    Require ($tpl.Valid -and $tpl.CheckedCalls -gt 0) 'False positive on templates\verification-run.ps1'
    $flow = Test-PtDriverScript -Path (Join-Path $PSScriptRoot 'Test-PtShortcutGuideTaskbarFlow.ps1') -ThrowOnError
    Require ($flow.Valid -and $flow.CheckedCalls -gt 0) 'False positive on Test-PtShortcutGuideTaskbarFlow.ps1'
}

"PASS: $($results.Count) driver-lint offline groups. Results: $Workspace\results.json"
