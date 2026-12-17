#requires -Version 7.2
. "$PSScriptRoot\pt-verification-report.ps1"

function Start-PtWindowRecording {
    <#
    .SYNOPSIS
    Starts a bounded background `winapp ui record` take without stealing window focus or polluting JSON stdout.
    .DESCRIPTION
    Reserves the output artifact path on the active attempt, sets a shared WINAPP_UI_WORKFLOW_ID for
    cooperating UI commands, and spawns `winapp ui record` with CreateNoWindow=$true and separate
    stdout/stderr streams so transient popups (such as DesktopFlyout) do not lose focus and `--json`
    output parses cleanly. Pair with `Complete-PtWindowRecording` in a try/finally block.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Attempt,
        [Parameter(Mandatory)][long]$Hwnd,
        [Parameter(Mandatory)][string]$FileName,
        [ValidateRange(1, 90)][int]$DurationSec = 6,
        [ValidateRange(1, 30)][int]$Fps = 10,
        [ValidateRange(64, 4096)][int]$MaxEdge = 1280,
        [switch]$CaptureScreen,
        [switch]$NoFrames,
        [switch]$NoCursor,
        [string]$WorkflowId,
        [string]$WinAppExecutable = 'winapp'
    )
    if ($Hwnd -le 0) { throw 'A positive native HWND is required to start window recording.' }
    $videoPath = New-PtVerificationArtifactPath -Attempt $Attempt -Name $FileName
    $frameRoot = if ($NoFrames) { $null } else {
        Join-Path ([IO.Path]::GetDirectoryName($videoPath)) (
            [IO.Path]::GetFileNameWithoutExtension($videoPath) + '.frames'
        )
    }

    $wfId = if ([string]::IsNullOrWhiteSpace($WorkflowId)) { [guid]::NewGuid().ToString() } else { $WorkflowId }
    $previousWf = $env:WINAPP_UI_WORKFLOW_ID
    $env:WINAPP_UI_WORKFLOW_ID = $wfId

    $argsList = [Collections.Generic.List[string]]::new()
    foreach ($a in @('ui', 'record', '-w', "$Hwnd", '--duration-sec', "$DurationSec", '--fps', "$Fps", '--max-edge', "$MaxEdge")) {
        $argsList.Add($a)
    }
    if (-not $NoFrames) { $argsList.Add('--frames') }
    if (-not $NoCursor) { $argsList.Add('--cursor') }
    if ($CaptureScreen) { $argsList.Add('--capture-screen') }
    $argsList.Add('-o'); $argsList.Add($videoPath)
    $argsList.Add('--json')

    $job = $null
    try {
        $job = Start-ThreadJob -ScriptBlock {
            param($exePath, $recordArgs, $workflowArg)
            $psi = [Diagnostics.ProcessStartInfo]::new($exePath)
            foreach ($arg in $recordArgs) { $psi.ArgumentList.Add($arg) }
            $psi.RedirectStandardOutput = $true
            $psi.RedirectStandardError = $true
            $psi.UseShellExecute = $false
            $psi.CreateNoWindow = $true
            $psi.Environment['WINAPP_UI_WORKFLOW_ID'] = $workflowArg
            $proc = [Diagnostics.Process]::Start($psi)
            if (-not $proc) { throw "Failed to start '$exePath'." }
            $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
            $stderrTask = $proc.StandardError.ReadToEndAsync()
            $proc.WaitForExit()
            [pscustomobject]@{
                ExitCode = $proc.ExitCode
                Stdout   = $stdoutTask.GetAwaiter().GetResult()
                Stderr   = $stderrTask.GetAwaiter().GetResult()
            }
        } -ArgumentList $WinAppExecutable, @($argsList), $wfId
    } catch {
        if ($null -eq $previousWf) { Remove-Item Env:\WINAPP_UI_WORKFLOW_ID -ErrorAction SilentlyContinue } else { $env:WINAPP_UI_WORKFLOW_ID = $previousWf }
        throw
    }

    [pscustomobject]@{
        Attempt            = $Attempt
        Hwnd               = $Hwnd
        VideoPath          = $videoPath
        FrameRoot          = $frameRoot
        DurationSec        = $DurationSec
        WorkflowId         = $wfId
        PreviousWorkflowId = $previousWf
        WinAppExecutable   = $WinAppExecutable
        CaptureArgs        = @($argsList)
        Job                = $job
        Completed          = $false
    }
}

function Complete-PtWindowRecording {
    <#
    .SYNOPSIS
    Awaits a `Start-PtWindowRecording` handle, yields the UI workflow, validates outputs, and optionally registers evidence.
    .DESCRIPTION
    Always restores WINAPP_UI_WORKFLOW_ID and calls `winapp ui yield` in finally. When `-Register` is
    specified, seals the finalized MP4 (`Kind=Video`) and `.frames` bundle on the parent attempt, verifies
    every `frames.ndjson` reference exists in the canonical bundle, and returns the exact MP4 duration
    via `Get-PtReportVideoDuration`.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Recording,
        [ValidateRange(5, 180)][int]$TimeoutSeconds = 0,
        [switch]$Register,
        [string]$Description = 'Recorded UI verification clip',
        [string]$BundleName,
        [string]$StepId,
        [switch]$SkipYield
    )
    if ($Recording.Completed) { throw 'This recording handle was already completed.' }
    $waitSec = if ($TimeoutSeconds -gt 0) { $TimeoutSeconds } else { [Math]::Min(120, [Math]::Max(30, $Recording.DurationSec + 30)) }

    $jobResult = $null
    try {
        if ($Recording.Job) {
            $finished = Wait-Job -Job $Recording.Job -Timeout $waitSec
            if (-not $finished) {
                Stop-Job -Job $Recording.Job -ErrorAction SilentlyContinue
                throw "Timed out waiting ${waitSec}s for winapp ui record to finalize '$($Recording.VideoPath)'."
            }
            $jobResult = Receive-Job -Job $Recording.Job -ErrorAction Stop
        }
    } finally {
        $Recording.Completed = $true
        if ($Recording.Job) { Remove-Job -Job $Recording.Job -Force -ErrorAction SilentlyContinue }
        if (-not $SkipYield) {
            try {
                $yieldPsi = [Diagnostics.ProcessStartInfo]::new($Recording.WinAppExecutable)
                $yieldPsi.ArgumentList.Add('ui'); $yieldPsi.ArgumentList.Add('yield')
                $yieldPsi.RedirectStandardOutput = $true
                $yieldPsi.RedirectStandardError = $true
                $yieldPsi.UseShellExecute = $false
                $yieldPsi.CreateNoWindow = $true
                $yieldPsi.Environment['WINAPP_UI_WORKFLOW_ID'] = $Recording.WorkflowId
                $yp = [Diagnostics.Process]::Start($yieldPsi)
                if ($yp) { $yp.WaitForExit(5000) | Out-Null }
            } catch {}
        }
        if ($null -eq $Recording.PreviousWorkflowId) {
            Remove-Item Env:\WINAPP_UI_WORKFLOW_ID -ErrorAction SilentlyContinue
        } else {
            $env:WINAPP_UI_WORKFLOW_ID = $Recording.PreviousWorkflowId
        }
    }

    if (-not $jobResult -or $jobResult.ExitCode -ne 0) {
        $code = if ($jobResult) { $jobResult.ExitCode } else { -1 }
        throw "winapp ui record failed ($code): stdout=$($jobResult.Stdout) stderr=$($jobResult.Stderr)"
    }
    $meta = ConvertFrom-PtReportJson $jobResult.Stdout
    if (-not [IO.File]::Exists($Recording.VideoPath)) {
        throw "Recorder exited 0 but output MP4 is missing: $($Recording.VideoPath)"
    }
    $measuredDuration = Get-PtReportVideoDuration -Path $Recording.VideoPath

    $videoArtifact = $null
    $bundleArtifact = $null
    if ($Register) {
        $producerStep = if ($StepId) { $StepId } else { $Recording.Attempt.LastStepId }
        $videoArtifact = Add-PtVerificationArtifact -Attempt $Recording.Attempt -Path $Recording.VideoPath `
            -Kind Video -Description $Description -StepId $producerStep
        if ($Recording.FrameRoot -and (Test-Path -LiteralPath $Recording.FrameRoot -PathType Container)) {
            $bName = if ($BundleName) { $BundleName } else { [IO.Path]::GetFileName($Recording.FrameRoot) }
            $bundleArtifact = Add-PtVerificationArtifactBundle -Attempt $Recording.Attempt -Path $Recording.FrameRoot `
                -Name $bName -Description "$Description frame bundle" -StepId $producerStep
            $canonRoot = Resolve-PtReportPath $Recording.Attempt.Run $bundleArtifact.Path
            $indexPath = Join-Path $canonRoot 'frames.ndjson'
            if (-not [IO.File]::Exists($indexPath)) { throw "Missing frames.ndjson in registered bundle: $($bundleArtifact.Path)" }
            foreach ($line in [IO.File]::ReadAllLines($indexPath)) {
                if ([string]::IsNullOrWhiteSpace($line)) { continue }
                $sample = ConvertFrom-PtReportJson $line
                $rel = "$($bundleArtifact.Path)\$($sample.file.Replace('/', '\'))"
                $fp = Resolve-PtReportPath $Recording.Attempt.Run $rel
                if ($rel -cnotin $bundleArtifact.Files.Path -or -not [IO.File]::Exists($fp)) {
                    throw "Frame index references unregistered or missing evidence: $rel"
                }
            }
        }
    }

    [pscustomobject]@{
        VideoPath   = $Recording.VideoPath
        FrameRoot   = $Recording.FrameRoot
        DurationSec = $measuredDuration
        Metadata    = $meta
        Video       = $videoArtifact
        Bundle      = $bundleArtifact
    }
}
