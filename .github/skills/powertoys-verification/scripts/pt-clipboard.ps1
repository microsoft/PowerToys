#requires -Version 7.2
# Clipboard-only port of the Color Picker primitive; no alternate recorder/identity/lifecycle.
. "$PSScriptRoot\pt-session-safety.ps1"

function Initialize-PtClipboardGuard {
    if (-not ('PtClipboard.ClipboardGuard' -as [type])) {
        Add-Type -Path "$PSScriptRoot\pt-clipboard-guard.cs" -ErrorAction Stop
    }
}

function New-PtClipboardGuard {
    <#.SYNOPSIS
    Snapshot supported formats in memory, using a window owned by this STA process.
    #>
    param([Parameter(Mandatory)][long]$OwnerHwnd)
    $ErrorActionPreference = 'Stop'
    if ([Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') { throw 'Clipboard guards require pwsh -STA.' }
    Initialize-PtClipboardGuard
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $sequence = [PtClipboard.ClipboardGuard]::GetClipboardSequenceNumber()
    $bitmapHandle = [IntPtr]::Zero
    $data = [Windows.Forms.Clipboard]::GetDataObject()
    try {
        if ($data -and $data.GetDataPresent('PNG', $false)) {
            $png = $data.GetData('PNG', $false)
            if ($png -isnot [IO.MemoryStream]) { throw 'PNG clipboard data is not a supported byte stream.' }
            $copy = [IO.MemoryStream]::new($png.ToArray())
            try {
                $bitmap = [Drawing.Bitmap]::new($copy)
                try { $bitmapHandle = $bitmap.GetHbitmap() }
                finally { $bitmap.Dispose() }
            } finally { $copy.Dispose() }
        }
        $guard=[PtClipboard.ClipboardGuard]::new($OwnerHwnd, $bitmapHandle, $sequence)
        if(Get-PtActiveResourceSession){
            try{
                Add-PtClipboardObligation -Guard $guard -OwnerProcessId $PID
                if($guard.OriginalWriterProcessId -gt 0){Protect-PtClipboardWriter $guard $guard.OriginalWriterProcessId}
                $guard.RequireRestorationBeforeDispose=$true
            }catch{$guard.Dispose();throw}
        }
        $guard
    } finally { [PtClipboard.ClipboardGuard]::ReleaseBitmap($bitmapHandle) }
}

function Register-PtClipboardWrite {
    <#.SYNOPSIS
    Acknowledge a just-observed copy using the actual writer PID/start time and prior sequence.
    #>
    param([Parameter(Mandatory)]$Guard, [Parameter(Mandatory)][uint32]$BeforeSequence,
        [Parameter(Mandatory)][int]$WriterProcessId, [Parameter(Mandatory)][long]$WriterStartTicks)
    $process = Get-Process -Id $WriterProcessId -ErrorAction Stop
    if ($process.StartTime.ToUniversalTime().Ticks -ne $WriterStartTicks) { throw 'Clipboard writer identity changed.' }
    Protect-PtClipboardWriter -Guard $Guard -ProcessId $WriterProcessId
    $Guard.AcceptWrite($BeforeSequence, $WriterProcessId)
}

function Assert-PtClipboardRestored {
    <#.SYNOPSIS
    Refuse subsequent writer/owner shutdown while the caller still owes clipboard restoration.
    #>
    param([Parameter(Mandatory)]$Guard)
    if ($Guard.Restored -isnot [bool] -or -not $Guard.Restored) {
        throw 'Clipboard restoration is not complete; preserve the guard/owner/provider before shutdown.'
    }

    Assert-PtProcessRelease -ProcessId @()
}

function Assert-PtClipboardResolved {
    <#.SYNOPSIS
    Check the declared policy without treating cleared or discarded data as restored.
    #>
    param([Parameter(Mandatory)]$Guard)
    if(-not (Test-PtClipboardResolved $Guard)){
        throw 'Clipboard obligation is not resolved; complete the declared clipboard policy.'
    }
    Assert-PtProcessRelease -ProcessId @()
}

function Complete-PtClipboardSession {
    <#.SYNOPSIS
    Complete the declared policy. Only ClearOnExit may clear the last confirmed test write.
    #>
    param([Parameter(Mandatory)]$Guard,[switch]$DiscardOriginal,[string]$Reason)
    $ErrorActionPreference='Stop'
    if($DiscardOriginal -and [string]::IsNullOrWhiteSpace($Reason)){throw 'DiscardOriginal requires an explicit policy reason.'}
    if(-not $DiscardOriginal -and $PSBoundParameters.ContainsKey('Reason')){throw 'Reason requires DiscardOriginal.'}
    if($Guard.Policy -eq 'ClearOnExit'){
        if($DiscardOriginal){throw 'ClearOnExit has no original to discard.'}
        $attempt=Get-PtActiveVerificationAttempt
        $resources=Get-PtActiveResourceSession
        if(($attempt -or $resources) -and ($attempt.Phase -ne 'Cleanup' -or $attempt.Kind -ne 'Normal' -or
            ($resources -and $attempt.Run.Id -ne $resources.RunId))){
            throw 'Complete ClearOnExit only in final Normal Cleanup, not between cases.'
        }
        if($resources){
            Assert-PtResourceSession $resources
            $owned=@($resources.Obligations|Where-Object {
                $_.Policy -ceq 'ClearOnExit' -and [object]::ReferenceEquals($global:PtLiveResourceGuards[$_.Id],$Guard)
            })
            if($owned.Count -ne 1){throw 'ClearOnExit requires the original guard for this run.'}
        }
        $Guard.ClearOnExit()
        Assert-PtClipboardResolved $Guard
        $Guard.Dispose()
        return
    }
    $keeper=$null
    try{
        if($Guard.PSObject.Properties['PipeName']){
            $keeper=Get-Process -Id $Guard.ProcessId -ErrorAction SilentlyContinue
            if($Guard.Disposed -is [bool] -and $Guard.Disposed){
                Assert-PtClipboardResolved $Guard
                if($keeper -and $keeper.StartTime.ToUniversalTime().Ticks -eq $Guard.ProcessStartTicks -and
                    -not $keeper.WaitForExit(5000)){throw 'Clipboard keeper did not exit after disposal; no forced termination attempted.'}
                return
            }
            if(-not $keeper){throw 'Clipboard keeper is unavailable; its unresolved original cannot be recovered from the receipt.'}
            if($keeper.StartTime.ToUniversalTime().Ticks -ne $Guard.ProcessStartTicks){throw 'Clipboard keeper identity changed; no cleanup was requested.'}
        }
        if($DiscardOriginal){
            if(-not (Test-PtClipboardResolved $Guard)){$Guard.Discard($Reason)}
        }
        elseif(-not (Test-PtClipboardResolved $Guard)){$Guard.Restore()}
        Assert-PtClipboardResolved $Guard
        $Guard.Dispose()
        if($keeper -and -not $keeper.WaitForExit(5000)){throw 'Clipboard keeper did not exit after disposal; no forced termination attempted.'}
    }finally{if($keeper){$keeper.Dispose()}}
}

function Invoke-PtClipboardWrite {
    <#.SYNOPSIS
    Execute publication once, seal and confirm, then run optional observation outside the write transaction.
    .PARAMETER ExpectedFlushedTextSha256
    Optional 64-char hex SHA-256 of the UTF-8 encoded CF_UNICODETEXT payload expected from a declared
    writer that flushes the clipboard (e.g. WinRT Clipboard.Flush() leaving GetClipboardOwner()==0).
    Ownerless writes fail closed unless the locked clipboard's CF_UNICODETEXT matches this exact digest.
    .PARAMETER ExpectedFlushedTextSubstring
    Optional non-empty literal substring expected inside the locked CF_UNICODETEXT payload for flushed
    ownerless writes whose dynamic/localized framing cannot be pre-hashed (e.g. adapter Markdown details
    or formatted OCR/measurement text). Mutually exclusive with ExpectedFlushedTextSha256; still fails closed.
    #>
    param([Parameter(Mandatory)]$Guard,[Parameter(Mandatory)][int]$WriterProcessId,
        [Parameter(Mandatory)][long]$WriterStartTicks,[Parameter(Mandatory)][scriptblock]$Action,
        [object[]]$ArgumentList=@(),[scriptblock]$Observe,[object[]]$ObservationArgumentList=@(),
        [ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$ExpectedFlushedTextSha256,
        [ValidatePattern('\S')][string]$ExpectedFlushedTextSubstring)
    $ErrorActionPreference='Stop'
    if($ExpectedFlushedTextSha256 -and $ExpectedFlushedTextSubstring){
        throw 'Specify either -ExpectedFlushedTextSha256 or -ExpectedFlushedTextSubstring, not both.'
    }
    Initialize-PtClipboardGuard
    $process=Get-Process -Id $WriterProcessId -ErrorAction Stop
    if($process.StartTime.ToUniversalTime().Ticks -ne $WriterStartTicks){throw 'Clipboard writer identity changed.'}
    Protect-PtClipboardWriter -Guard $Guard -ProcessId $WriterProcessId
    if($ExpectedFlushedTextSubstring){$Guard.BeginWrite($WriterProcessId,$WriterStartTicks,$null,$ExpectedFlushedTextSubstring)}
    elseif($ExpectedFlushedTextSha256){$Guard.BeginWrite($WriterProcessId,$WriterStartTicks,$ExpectedFlushedTextSha256,$null)}
    else{$Guard.BeginWrite($WriterProcessId,$WriterStartTicks)}
    try{$output=@(& $Action @ArgumentList)}
    catch{
        $original=$_
        try{$Guard.FailWrite()}catch{$original.Exception.Data['ClipboardPendingFailure']=$_.Exception.Message}
        throw $original
    }
    $sequence=[PtClipboard.ClipboardGuard]::GetClipboardSequenceNumber()
    $Guard.SealWrite($sequence)
    $null=$Guard.ConfirmWrite()
    $output
    if($Observe){& $Observe @ObservationArgumentList}
}

# A separate STA keeper retains only in-memory clipboard data across ordinary controller exit.
. "$PSScriptRoot\pt-file-io.ps1"
. "$PSScriptRoot\pt-verification-report.ps1"

function Get-PtClipboardKeeperState {
    param($Guard)
    if(-not $Guard){return $null}
    [pscustomobject]@{Restored=$Guard.Restored;ExpectedSequence=$Guard.ExpectedSequence
        Policy=$Guard.Policy;PolicyReason=$Guard.PolicyReason;Disposition=$Guard.Disposition;DiscardReason=$Guard.DiscardReason
        PendingWriteState=$Guard.PendingWriteState;PendingSequence=$Guard.PendingSequence
        FormatCount=$Guard.FormatCount;BitmapFromPng=$Guard.BitmapFromPng;OriginalWriterProcessId=$Guard.OriginalWriterProcessId}
}

function Get-PtClipboardFailureDetail {
    param([Parameter(Mandatory)][Exception]$Exception)
    $base=$Exception.GetBaseException()
    [pscustomobject]@{Type=$base.GetType().FullName
        NativeErrorCode=$(if($base -is [ComponentModel.Win32Exception]){$base.NativeErrorCode}else{$null})
        LockHwnd=$base.Data['ClipboardLockHwnd'];LockProcessId=$base.Data['ClipboardLockProcessId']}
}

function Wait-PtClipboardPipeTask {
    param([Parameter(Mandatory)]$Task,[Parameter(Mandatory)][int]$TimeoutMilliseconds,[scriptblock]$Pump)
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while(-not $Task.IsCompleted){
        if($Pump){& $Pump}
        if($clock.ElapsedMilliseconds -ge $TimeoutMilliseconds){throw [TimeoutException]::new('Clipboard keeper pipe timed out. The keeper may still retain the backup.')}
        Start-Sleep -Milliseconds 20
    }
    $Task.GetAwaiter().GetResult()
}

function Start-PtClipboardKeeperLoop {
    <#.SYNOPSIS
    Serve metadata-only commands; disconnection does not dispose a captured original.
    #>
    param([Parameter(Mandatory)][string]$Id,[Parameter(Mandatory)][string]$ReceiptPath,
        [Parameter(Mandatory)][scriptblock]$Capture,[scriptblock]$Pump)
    $ErrorActionPreference='Stop'
    if($Id -cnotmatch '^[a-f0-9]{32}$'){throw 'Invalid clipboard keeper ID.'}
    Assert-PtReportNoLink $ReceiptPath
    if([IO.Path]::GetFileName($ReceiptPath) -cne "clipboard-session-$Id.json" -or (Test-Path -LiteralPath $ReceiptPath)){
        throw 'Keeper requires its new unique receipt path; never replace a previous baseline.'
    }
    $pipeName="PowerToys.Verification.Clipboard.$Id"
    $process=Get-Process -Id $PID
    $guard=$null;$finished=$false;$lastError=$null
    $receipt=[pscustomobject]@{Schema='PtClipboardSession.v1';Id=$Id;PipeName=$pipeName;Path=$ReceiptPath
        ProcessId=$PID;ProcessStartTicks=$process.StartTime.ToUniversalTime().Ticks;State=$null;Phase='Waiting';LastError=$null;LastFailure=$null;Errors=@()}
    function NoteFailure([string]$Message){
        # Never depend on the departed controller's stdout/stderr handles to retain the backup.
        $receipt.Errors=@(@($receipt.Errors)+$Message|Select-Object -Last 8)
    }
    function SaveReceipt {
        Assert-PtReportNoLink $ReceiptPath
        $receipt.State=Get-PtClipboardKeeperState $guard;$receipt.LastError=$lastError
        Write-PtAtomicText -Path $ReceiptPath -Content (ConvertTo-Json $receipt -Depth 8)
    }
    SaveReceipt
    while(-not $finished){
        $pipe=$null;$reader=$null;$writer=$null
        try{
            $pipe=[IO.Pipes.NamedPipeServerStream]::new($pipeName,[IO.Pipes.PipeDirection]::InOut,1,
                [IO.Pipes.PipeTransmissionMode]::Byte,([IO.Pipes.PipeOptions]::Asynchronous -bor [IO.Pipes.PipeOptions]::CurrentUserOnly))
            $wait=$pipe.WaitForConnectionAsync()
            if($guard){
                while(-not $wait.IsCompleted){if($Pump){& $Pump};Start-Sleep -Milliseconds 25}
                $wait.GetAwaiter().GetResult()
            }else{Wait-PtClipboardPipeTask $wait 15000 $Pump}
            $reader=[IO.StreamReader]::new($pipe,[Text.UTF8Encoding]::new($false),$false,1024,$true)
            $writer=[IO.StreamWriter]::new($pipe,[Text.UTF8Encoding]::new($false),1024,$true)
            $writer.AutoFlush=$true
            $line=Wait-PtClipboardPipeTask ($reader.ReadLineAsync()) 10000 $Pump
            if($null -eq $line){throw [IO.EndOfStreamException]::new('Controller disconnected; captured clipboard backup retained.')}
            if($line.Length -gt 16384){throw 'Clipboard keeper request is too large.'}
            $request=ConvertFrom-PtReportJson $line
            $result=$null;$commandError=$null;$failureDetail=$null
            try{
                if($request.Id -cne $Id){throw 'Clipboard keeper ID mismatch.'}
                if($request.Command -notin 'Capture','Status' -and -not $guard){throw 'No clipboard snapshot has been captured.'}
                switch -CaseSensitive ($request.Command){
                    Capture {
                        if($guard){throw 'Clipboard baseline already captured; cannot replace it.'}
                        $guard=& $Capture
                        $guard.RequireRestorationBeforeDispose=$true
                        $receipt.Phase='Captured'
                    }
                    Status {}
                    BeginWrite {
                        $sha = if($request.PSObject.Properties['ExpectedFlushedTextSha256'] -and $null -ne $request.ExpectedFlushedTextSha256){[string]$request.ExpectedFlushedTextSha256}else{$null}
                        $sub = if($request.PSObject.Properties['ExpectedFlushedTextSubstring'] -and $null -ne $request.ExpectedFlushedTextSubstring){[string]$request.ExpectedFlushedTextSubstring}else{$null}
                        $guard.BeginWrite([int]$request.WriterProcessId,[long]$request.WriterStartTicks,$sha,$sub)
                    }
                    SealWrite {$guard.SealWrite([uint32]$request.Sequence)}
                    FailWrite {$guard.FailWrite()}
                    ConfirmWrite {$result=$guard.ConfirmWrite()}
                    AssertUnchanged {$guard.AssertUnchanged()}
                    AcceptWrite {$result=$guard.AcceptWrite([uint32]$request.Sequence,[int]$request.WriterProcessId)}
                    Restore {$guard.Restore();$receipt.Phase='Restored'}
                    Discard {
                        if($request.DiscardOriginal -isnot [bool] -or -not $request.DiscardOriginal -or
                            [string]::IsNullOrWhiteSpace($request.Reason)){throw 'Discard requires explicit original-discard authority and a reason.'}
                        $guard.Discard([string]$request.Reason)
                        $receipt.Phase=if($guard.Restored){'Restored'}else{'DiscardedByPolicy'}
                    }
                    Dispose {$guard.Dispose();$receipt.Phase='Disposed';$finished=$true}
                    default {throw 'Unsupported clipboard keeper command.'}
                }
            }catch{$commandError=$_.Exception.Message;$failureDetail=Get-PtClipboardFailureDetail $_.Exception}
            if($commandError){NoteFailure $commandError}
            $receipt.LastFailure=$failureDetail
            $lastError=$commandError;SaveReceipt
            $response=@{Id=$Id;ProcessId=$PID;ProcessStartTicks=$receipt.ProcessStartTicks;State=$receipt.State
                Success=($null -eq $commandError);Error=$commandError;Failure=$failureDetail;Result=$result;KeeperErrors=$receipt.Errors}
            Wait-PtClipboardPipeTask ($writer.WriteLineAsync((ConvertTo-Json $response -Depth 8 -Compress))) 10000 $Pump
        }catch{
            $lastError=$_.Exception.Message
            NoteFailure $lastError
            try{SaveReceipt}catch{NoteFailure "Receipt update failed; backup retained in process ${PID}: $($_.Exception.Message)"}
            if(-not $guard){$finished=$true}
            else{Start-Sleep -Milliseconds 200}
        }finally{
            foreach($resource in @($reader,$writer,$pipe)){
                if($resource){try{$resource.Dispose()}catch{NoteFailure "Transport cleanup failed: $($_.Exception.Message)"}}
            }
        }
    }
}

function Invoke-PtClipboardSessionRequest {
    param([Parameter(Mandatory)]$Session,[Parameter(Mandatory)][string]$Command,[hashtable]$Arguments=@{})
    $ErrorActionPreference='Stop'
    $process=Get-Process -Id $Session.ProcessId -ErrorAction Stop
    if($process.StartTime.ToUniversalTime().Ticks -ne $Session.ProcessStartTicks){throw 'Clipboard keeper process identity changed; its original backup is unavailable.'}
    $pipe=[IO.Pipes.NamedPipeClientStream]::new('.',$Session.PipeName,[IO.Pipes.PipeDirection]::InOut,[IO.Pipes.PipeOptions]::Asynchronous)
    $reader=$null;$writer=$null
    try{
        Wait-PtClipboardPipeTask ($pipe.ConnectAsync(3000)) 4000
        $reader=[IO.StreamReader]::new($pipe,[Text.UTF8Encoding]::new($false),$false,1024,$true)
        $writer=[IO.StreamWriter]::new($pipe,[Text.UTF8Encoding]::new($false),1024,$true);$writer.AutoFlush=$true
        $request=@{Id=$Session.Id;Command=$Command}
        foreach($key in $Arguments.Keys){
            if($key -in 'Id','Command'){throw 'Cannot override clipboard session identity/command.'}
            $request[$key]=$Arguments[$key]
        }
        Wait-PtClipboardPipeTask ($writer.WriteLineAsync((ConvertTo-Json $request -Compress))) 5000
        $line=Wait-PtClipboardPipeTask ($reader.ReadLineAsync()) 10000
        if(-not $line){throw 'Clipboard keeper disconnected; reconnect for status without replaying the action.'}
        $response=ConvertFrom-PtReportJson $line
        if($response.Id -cne $Session.Id -or $response.ProcessId -ne $Session.ProcessId -or
            $response.ProcessStartTicks -ne $Session.ProcessStartTicks){throw 'Clipboard keeper response identity mismatch.'}
        if($response.State){
            foreach($property in $response.State.PSObject.Properties){$Session.($property.Name)=$property.Value}
        }
        $Session.KeeperErrors=@($response.KeeperErrors)
        if($response.Success -isnot [bool] -or -not $response.Success){
            $error=[InvalidOperationException]::new("Clipboard keeper $Command failed: $($response.Error)")
            $error.Data['ClipboardFailure']=$response.Failure
            throw $error
        }
        $response.Result
    }catch{
        $_.Exception.Data['ClipboardRecoveryReceipt']=$Session.Path
        throw
    }finally{
        if($reader){$reader.Dispose()};if($writer){$writer.Dispose()};$pipe.Dispose()
    }
}

function Connect-PtClipboardSession {
    <#.SYNOPSIS
    Reattach to a still-live keeper; a receipt never reconstructs lost clipboard payload.
    #>
    param([Parameter(Mandatory)][string]$ReceiptPath)
    Assert-PtReportNoLink $ReceiptPath
    $record=ConvertFrom-PtReportJson (Read-PtSharedFileText $ReceiptPath)
    if($record.Schema -cne 'PtClipboardSession.v1' -or $record.Id -cnotmatch '^[a-f0-9]{32}$' -or
        $record.PipeName -cne "PowerToys.Verification.Clipboard.$($record.Id)" -or
        [IO.Path]::GetFullPath($ReceiptPath) -ine $record.Path -or $record.Phase -eq 'Disposed'){
        throw 'Invalid or disposed clipboard recovery receipt.'
    }
    $session=[pscustomobject]@{Id=$record.Id;Path=$record.Path;PipeName=$record.PipeName
        ProcessId=$record.ProcessId;ProcessStartTicks=$record.ProcessStartTicks
        Restored=$false;ExpectedSequence=0;PendingWriteState='None';PendingSequence=0;FormatCount=0;BitmapFromPng=$false
        Policy='Preserve';PolicyReason=$null;Disposition='Pending';DiscardReason=$null
        OriginalWriterProcessId=0;Disposed=$false;KeeperErrors=@()}
    $session|Add-Member ScriptMethod Refresh {Invoke-PtClipboardSessionRequest $this Status|Out-Null}
    $session|Add-Member ScriptMethod AssertUnchanged {Invoke-PtClipboardSessionRequest $this AssertUnchanged|Out-Null}
    $session|Add-Member ScriptMethod BeginWrite {param($writer,$ticks,$expectedFlushedTextSha256=$null,$expectedFlushedTextSubstring=$null) Invoke-PtClipboardSessionRequest $this BeginWrite @{WriterProcessId=$writer;WriterStartTicks=$ticks;ExpectedFlushedTextSha256=$expectedFlushedTextSha256;ExpectedFlushedTextSubstring=$expectedFlushedTextSubstring}|Out-Null}
    $session|Add-Member ScriptMethod SealWrite {param($sequence) Invoke-PtClipboardSessionRequest $this SealWrite @{Sequence=$sequence}|Out-Null}
    $session|Add-Member ScriptMethod FailWrite {Invoke-PtClipboardSessionRequest $this FailWrite|Out-Null}
    $session|Add-Member ScriptMethod ConfirmWrite {Invoke-PtClipboardSessionRequest $this ConfirmWrite}
    $session|Add-Member ScriptMethod AcceptWrite {param($sequence,$writer) Invoke-PtClipboardSessionRequest $this AcceptWrite @{Sequence=$sequence;WriterProcessId=$writer}}
    $session|Add-Member ScriptMethod Restore {Invoke-PtClipboardSessionRequest $this Restore|Out-Null}
    $session|Add-Member ScriptMethod Discard {param($reason) Invoke-PtClipboardSessionRequest $this Discard @{DiscardOriginal=$true;Reason=$reason}|Out-Null}
    $session|Add-Member ScriptMethod Dispose {if(-not $this.Disposed){Invoke-PtClipboardSessionRequest $this Dispose|Out-Null;$this.Disposed=$true}}
    $session.Refresh()
    $resources=Get-PtActiveResourceSession
    if($resources){
        Assert-PtResourceSession $resources
        foreach($obligation in @($resources.Obligations|Where-Object {$_.RecoveryReceipt -ceq $record.Path})){
            if($obligation.OwnerProcessId -ne $record.ProcessId -or $obligation.KeeperStartTicks -ne $record.ProcessStartTicks){
                throw 'Clipboard recovery receipt does not match the original release obligation.'
            }
            $global:PtLiveResourceGuards[$obligation.Id]=$session
        }
    }
    $session
}

function New-PtClipboardSession {
    <#.SYNOPSIS
    Preserve by default. Disposable and ClearOnExit use in-process guards without a backup.
    #>
    param([Parameter(Mandatory)][string]$Workspace,
        [ValidateSet('Preserve','Disposable','ClearOnExit')][string]$Policy='Preserve',[string]$Reason)
    $ErrorActionPreference='Stop'
    $resources=Get-PtActiveResourceSession
    if($resources -and $resources.ResourcePlan -and -not @($resources.ResourcePlan.Resources|Where-Object Kind -EQ 'Clipboard').Count){
        throw 'Clipboard access is not declared in the run resource plan.'
    }
    if($resources -and $resources.ResourcePlan){
        $declarations=@($resources.ResourcePlan.Resources|Where-Object Kind -EQ 'Clipboard')
        if($declarations.Count -ne 1){throw 'Declare exactly one clipboard policy for this session.'}
        $declaredPolicy=if($declarations[0].Policy){$declarations[0].Policy}else{'Preserve'}
        if($PSBoundParameters.ContainsKey('Policy') -and $Policy -ine $declaredPolicy){throw 'Clipboard policy differs from the original resource plan.'}
        if($PSBoundParameters.ContainsKey('Reason') -and $Reason -cne $declarations[0].Reason){throw 'Clipboard policy reason differs from the original resource plan.'}
        $Policy=$declaredPolicy;$Reason=$declarations[0].Reason
    }
    if($Policy -notin 'Preserve','Disposable','ClearOnExit'){throw 'Unknown clipboard policy.'}
    if($Policy -ne 'Preserve' -and [string]::IsNullOrWhiteSpace($Reason)){throw "$Policy clipboard requires an explicit policy reason."}
    Initialize-PtClipboardGuard
    $directory=(Get-Item -LiteralPath $Workspace -ErrorAction Stop).FullName
    Assert-PtReportNoLink $directory
    if($Policy -ne 'Preserve'){
        if($Policy -eq 'ClearOnExit'){
            if($resources -and @($resources.Obligations|Where-Object Kind -eq 'Clipboard').Count){
                throw 'Reuse the original run-wide ClearOnExit guard; do not establish a new sequence baseline.'
            }
            $guard=[PtClipboard.ClipboardGuard]::CreateClearOnExit($Reason)
        }else{
            $guard=[PtClipboard.ClipboardGuard]::CreateDisposable($Reason)
        }
        if($resources){Add-PtClipboardObligation -Guard $guard -OwnerProcessId $PID}
        return $guard
    }
    $id=[guid]::NewGuid().ToString('N')
    $receipt=Join-Path $directory "clipboard-session-$id.json"
    $start=[Diagnostics.ProcessStartInfo]::new((Get-Command pwsh -ErrorAction Stop).Source)
    $start.UseShellExecute=$false;$start.CreateNoWindow=$true
    foreach($argument in @('-NoProfile','-STA','-File',"$PSScriptRoot\hosts\clipboard-keeper.ps1",'-Id',$id,'-ReceiptPath',$receipt)){
        $start.ArgumentList.Add($argument)
    }
    $process=[Diagnostics.Process]::Start($start)
    try{
        $clock=[Diagnostics.Stopwatch]::StartNew()
        while(-not [IO.File]::Exists($receipt)){
            if($process.HasExited){throw 'Clipboard keeper exited before readiness.'}
            if($clock.ElapsedMilliseconds -gt 10000){throw 'Clipboard keeper startup timed out.'}
            Start-Sleep -Milliseconds 25
        }
        $session=Connect-PtClipboardSession $receipt
        if($session.ProcessId -ne $process.Id -or $session.ProcessStartTicks -ne $process.StartTime.ToUniversalTime().Ticks){
            throw 'Clipboard keeper is not the launched process.'
        }
        Invoke-PtClipboardSessionRequest $session Capture|Out-Null
        if(Get-PtActiveResourceSession){
            Add-PtClipboardObligation -Guard $session -OwnerProcessId $session.ProcessId
            if($session.OriginalWriterProcessId -gt 0){Protect-PtClipboardWriter $session $session.OriginalWriterProcessId}
        }
        $session
    }catch{
        $_.Exception.Data['ClipboardRecoveryReceipt']=$receipt
        throw
    }finally{$process.Dispose()}
}

#region Multi-format clipboard inspection (Advanced Paste)
# Multi-format clipboard inspection. Used to assert that AdvancedPaste plain-paste actually strips
# rich formats while preserving UnicodeText (and similar before/after assertions).

function Get-PtClipboardFormats {
    <#
    .SYNOPSIS
    Return the list of format names currently on the clipboard (e.g. UnicodeText, HTML Format,
    Rich Text Format, FileDrop, DeviceIndependentBitmap, etc.).
    #>
    Add-Type -AssemblyName System.Windows.Forms
    $obj = [System.Windows.Forms.Clipboard]::GetDataObject()
    if (-not $obj) { return @() }
    return $obj.GetFormats()
}

function Compare-PtClipboardFormatDiff {
    <#
    .SYNOPSIS
    Diff helper. Given a 'before' formats list (from Get-PtClipboardFormats), return:
      - Added:   formats present in current clipboard but not in before
      - Removed: formats present in before but not in current
      - Common:  formats present in both
    .EXAMPLE
    $before = Get-PtClipboardFormats   # e.g. UnicodeText + HTML Format + RTF
    # ... user/script triggers AP plain-paste ...
    $diff = Compare-PtClipboardFormatDiff -Before $before
    # $diff.Removed should contain 'HTML Format' and 'Rich Text Format'
    # $diff.Common should still contain 'UnicodeText'
    #>
    param([Parameter(Mandatory)][string[]]$Before)
    $current = Get-PtClipboardFormats
    [pscustomobject]@{
        Before  = $Before
        Current = $current
        Added   = @($current | Where-Object { $_ -notin $Before })
        Removed = @($Before | Where-Object { $_ -notin $current })
        Common  = @($current | Where-Object { $_ -in $Before })
    }
}

function Set-PtClipboardRich {
    <#
    .SYNOPSIS
    Put HTML + UnicodeText on the clipboard so plain-paste detection has something to strip.
    Useful as test fixture before invoking AdvancedPaste.PasteAsPlainText.
    #>
    param(
        [string]$Text = 'Hello world',
        [string]$Html = '<html><body><b>Hello</b> <i>world</i></body></html>'
    )
    Add-Type -AssemblyName System.Windows.Forms
    $obj = New-Object System.Windows.Forms.DataObject
    $obj.SetText($Text, [System.Windows.Forms.TextDataFormat]::UnicodeText)
    $obj.SetText($Html, [System.Windows.Forms.TextDataFormat]::Html)
    [System.Windows.Forms.Clipboard]::SetDataObject($obj, $true)
}
#endregion
