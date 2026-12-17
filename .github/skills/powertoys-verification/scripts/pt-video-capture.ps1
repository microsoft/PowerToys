#requires -Version 7.2
. "$PSScriptRoot\pt-verification-report.ps1"
. "$PSScriptRoot\pt-desktop.ps1"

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
        [ValidateRange(1, 30)][int]$ReadyTimeoutSeconds = 5,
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

    $proc = $null
    $stdoutTask = $null
    $stderrTask = $null
    $videoDir = [IO.Path]::GetDirectoryName($videoPath)
    $frameLeaf = if ($frameRoot) { [IO.Path]::GetFileName($frameRoot) } else { $null }
    $preExisting = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    if ([IO.Directory]::Exists($videoDir)) {
        foreach ($entry in [IO.Directory]::EnumerateFileSystemEntries($videoDir)) { [void]$preExisting.Add($entry) }
    }
    try {
        $psi = New-PtCommandProcessStartInfo -Executable $WinAppExecutable -Arguments @($argsList) -CreateNoWindow
        $psi.Environment['WINAPP_UI_WORKFLOW_ID'] = $wfId
        $proc = [Diagnostics.Process]::Start($psi)
        if (-not $proc) { throw "Failed to start '$WinAppExecutable'." }
        $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
        $stderrTask = $proc.StandardError.ReadToEndAsync()

        # Bounded capture-readiness handshake: detect winapp's staged frame bundle (.<leaf>.<guid>.staging)
        # or staged MP4 temp sibling (<guid>.mp4) written during active capture, or final output files,
        # and surface early startup exits immediately before the caller drives UI.
        $deadline = [DateTimeOffset]::UtcNow.AddSeconds($ReadyTimeoutSeconds)
        $ready = $false
        $stagingPattern = if ($frameLeaf) { '^\.' + [regex]::Escape($frameLeaf) + '\.[0-9a-fA-F]{32}\.staging$' } else { $null }
        while ([DateTimeOffset]::UtcNow -lt $deadline) {
            if ($proc.HasExited) {
                $outText = $stdoutTask.GetAwaiter().GetResult()
                $errText = $stderrTask.GetAwaiter().GetResult()
                throw "winapp ui record exited during startup ($($proc.ExitCode)): stdout=$outText stderr=$errText"
            }
            $hasFinalFrames = $frameRoot -and [IO.Directory]::Exists($frameRoot) -and @([IO.Directory]::EnumerateFileSystemEntries($frameRoot)).Count -gt 0
            $hasFinalVideo = [IO.File]::Exists($videoPath) -and ([IO.FileInfo]$videoPath).Length -gt 0
            if ($hasFinalFrames -or $hasFinalVideo) {
                $ready = $true
                break
            }
            if ([IO.Directory]::Exists($videoDir)) {
                foreach ($entry in [IO.Directory]::EnumerateFileSystemEntries($videoDir)) {
                    if ($preExisting.Contains($entry)) { continue }
                    $leaf = [IO.Path]::GetFileName($entry)
                    if ($stagingPattern -and $leaf -match $stagingPattern -and [IO.Directory]::Exists($entry)) {
                        $stagedFrames = Join-Path $entry 'frames'
                        $stagedIndex = Join-Path $entry 'frames.ndjson'
                        if (([IO.Directory]::Exists($stagedFrames) -and @([IO.Directory]::EnumerateFileSystemEntries($stagedFrames)).Count -gt 0) -or
                            ([IO.File]::Exists($stagedIndex) -and ([IO.FileInfo]$stagedIndex).Length -gt 0)) {
                            $ready = $true
                            break
                        }
                    } elseif ($leaf -match '^[0-9a-fA-F]{32}\.mp4$' -and [IO.File]::Exists($entry)) {
                        # Mp4SinkWriterEncoder creates <guid>.mp4 in the output directory as soon as Media Foundation encoding initializes.
                        $ready = $true
                        break
                    }
                }
                if ($ready) { break }
            }
            Start-Sleep -Milliseconds 50
        }
        if (-not $ready) {
            throw "Timed out after ${ReadyTimeoutSeconds}s waiting for winapp ui record to begin capturing '$videoPath'."
        }
    } catch {
        if ($proc) {
            try {
                if (-not $proc.HasExited) {
                    $proc.Kill($true)
                    $proc.WaitForExit(5000) | Out-Null
                }
            } catch {}
            $proc.Dispose()
        }
        $yp = $null
        try {
            $yieldPsi = New-PtCommandProcessStartInfo -Executable $WinAppExecutable -Arguments @('ui','yield') -CreateNoWindow
            $yieldPsi.Environment['WINAPP_UI_WORKFLOW_ID'] = $wfId
            $yp = [Diagnostics.Process]::Start($yieldPsi)
            if ($yp) { $yp.WaitForExit(5000) | Out-Null }
        } catch {}
        finally {
            if ($yp) { $yp.Dispose() }
        }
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
        Process            = $proc
        ProcessId          = $proc.Id
        StdoutTask         = $stdoutTask
        StderrTask         = $stderrTask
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
    $proc = $Recording.Process
    try {
        if ($proc) {
            if (-not $proc.WaitForExit($waitSec * 1000)) {
                throw "Timed out waiting ${waitSec}s for winapp ui record (PID $($Recording.ProcessId)) to finalize '$($Recording.VideoPath)'."
            }
            $jobResult = [pscustomobject]@{
                ExitCode = $proc.ExitCode
                Stdout   = $Recording.StdoutTask.GetAwaiter().GetResult()
                Stderr   = $Recording.StderrTask.GetAwaiter().GetResult()
            }
        }
    } finally {
        if ($proc) {
            try {
                if (-not $proc.HasExited) {
                    $proc.Kill($true)
                    $proc.WaitForExit(5000) | Out-Null
                }
            } catch {}
            $proc.Dispose()
            $Recording.Process = $null
        }
        $Recording.Completed = $true
        if (-not $SkipYield) {
            $yp = $null
            try {
                $yieldPsi = New-PtCommandProcessStartInfo -Executable $Recording.WinAppExecutable -Arguments @('ui','yield') -CreateNoWindow
                $yieldPsi.Environment['WINAPP_UI_WORKFLOW_ID'] = $Recording.WorkflowId
                $yp = [Diagnostics.Process]::Start($yieldPsi)
                if ($yp) { $yp.WaitForExit(5000) | Out-Null }
            } catch {}
            finally {
                if ($yp) { $yp.Dispose() }
            }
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
