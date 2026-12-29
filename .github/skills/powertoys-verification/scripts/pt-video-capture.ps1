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
    $startupLog = [Text.StringBuilder]::new()
    try {
        $psi = New-PtCommandProcessStartInfo -Executable $WinAppExecutable -Arguments @($argsList) -CreateNoWindow
        $psi.Environment['WINAPP_UI_WORKFLOW_ID'] = $wfId
        $proc = [Diagnostics.Process]::Start($psi)
        if (-not $proc) { throw "Failed to start '$WinAppExecutable'." }
        $stdoutTask = $proc.StandardOutput.ReadToEndAsync()

        # winapp --json signals the first committed frame on stderr, even without --frames.
        $clock = [Diagnostics.Stopwatch]::StartNew()
        while ($true) {
            $remaining = $ReadyTimeoutSeconds * 1000 - $clock.ElapsedMilliseconds
            $read = $proc.StandardError.ReadLineAsync()
            if ($remaining -le 0 -or -not $read.Wait([int]$remaining)) {
                throw "Timed out waiting for recording-started for '$videoPath': $startupLog"
            }
            $line = $read.GetAwaiter().GetResult()
            if ($null -eq $line) { throw "winapp ui record ended before recording-started: $startupLog" }
            [void]$startupLog.AppendLine($line)
            try { $message = ConvertFrom-PtReportJson $line } catch { continue }
            $evtProp = if ($null -ne $message) { $message.PSObject.Properties['event'] } else { $null }
            $pathProp = if ($null -ne $message) { $message.PSObject.Properties['path'] } else { $null }
            if ($evtProp -and $pathProp -and $evtProp.Value -ceq 'recording-started' -and $pathProp.Value -ieq $videoPath) { break }
        }
        $stderrTask = $proc.StandardError.ReadToEndAsync()
        if ($proc.HasExited) { throw "winapp ui record exited during startup ($($proc.ExitCode)): $startupLog" }
    } catch {
        $startupError = $_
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
        $startupError.Exception.Data['VideoPath'] = $videoPath
        $startupError.Exception.Data['FrameRoot'] = $frameRoot
        throw $startupError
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
        StartupLog         = $startupLog.ToString()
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
                Stderr   = $Recording.StartupLog + $Recording.StderrTask.GetAwaiter().GetResult()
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

#region FFmpeg presentation assembly and delivery manifest
function Format-PtDrawtextValue {
    <#
    .SYNOPSIS
    Escapes text or a Windows font path across both FFmpeg filter-option and filtergraph parsing layers.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Value,
        [switch]$FontPath
    )
    $raw = if ($FontPath) { $Value.Replace('\', '/') } else { $Value }
    # Layer 1: filter option value (av_get_token): escape \, :, '
    $layer1 = $raw.Replace('\', '\\').Replace(':', '\:').Replace("'", "\'")
    # Layer 2: filtergraph description: escape \, ', [, ], ,, ; (no surrounding single quotes)
    return $layer1.Replace('\', '\\').Replace("'", "\'").Replace('[', '\[').Replace(']', '\]').Replace(',', '\,').Replace(';', '\;')
}

function New-PtVideoSegment {
    <#
    .SYNOPSIS
    Encodes one labeled, uniform-dimension H.264/yuv420p presentation segment from an authentic raw MP4.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$InputPath,
        [Parameter(Mandatory)][string]$OutputPath,
        [Parameter(Mandatory)][string]$Title,
        [string]$Subtitle = '',
        [string]$Caption = '',
        [string]$AccentColor = '#107c10',
        [string]$TitleColor = '#7ce38b',
        [int]$Width = 960,
        [int]$Height = 880,
        [int]$HeaderHeight = 136,
        [int]$Fps = 10,
        [string]$Crop,
        [double]$StartSeconds = 0,
        [double]$DurationSeconds = 0,
        [string]$BoldFontPath = 'C:\Windows\Fonts\segoeuib.ttf',
        [string]$RegularFontPath = 'C:\Windows\Fonts\segoeui.ttf',
        [string]$FFmpegPath = 'ffmpeg'
    )
    if (-not [IO.File]::Exists($InputPath)) { throw "Source MP4 not found: $InputPath" }
    if (($Width % 2) -ne 0 -or ($Height % 2) -ne 0) { throw 'Output Width and Height must be even for yuv420p.' }

    $bodyTop = $HeaderHeight + 14
    $bodyH = $Height - $bodyTop
    $fitW = $Width - 40
    $fitH = $bodyH - 20
    $filters = [Collections.Generic.List[string]]::new()
    if (-not [string]::IsNullOrWhiteSpace($Crop)) {
        if ($Crop -notmatch '^\d+:\d+:\d+:\d+$') { throw "Crop must use FFmpeg 'w:h:x:y' syntax: $Crop" }
        $filters.Add("crop=$Crop")
    }
    $filters.Add("scale=w=${fitW}:h=${fitH}:force_original_aspect_ratio=decrease:flags=lanczos")
    $filters.Add("pad=${Width}:${Height}:(${Width}-iw)/2:${bodyTop}+(${bodyH}-ih)/2:color=#141414")
    $filters.Add("drawbox=x=0:y=0:w=${Width}:h=${HeaderHeight}:color=#1e1e1e:t=fill")
    $filters.Add("drawbox=x=0:y=${HeaderHeight}:w=${Width}:h=4:color=${AccentColor}:t=fill")

    $fBold = Format-PtDrawtextValue -Value $BoldFontPath -FontPath
    $fReg  = Format-PtDrawtextValue -Value $RegularFontPath -FontPath
    $filters.Add("drawtext=fontfile=${fBold}:expansion=none:text=$(Format-PtDrawtextValue $Title):fontcolor=${TitleColor}:fontsize=28:x=32:y=22")
    if (-not [string]::IsNullOrWhiteSpace($Subtitle)) {
        $filters.Add("drawtext=fontfile=${fReg}:expansion=none:text=$(Format-PtDrawtextValue $Subtitle):fontcolor=#e6e6e6:fontsize=21:x=32:y=64")
    }
    if (-not [string]::IsNullOrWhiteSpace($Caption)) {
        $filters.Add("drawtext=fontfile=${fReg}:expansion=none:text=$(Format-PtDrawtextValue $Caption):fontcolor=#cccccc:fontsize=18:x=32:y=96")
    }

    $ffArgs = [Collections.Generic.List[string]]::new()
    $ffArgs.Add('-y'); $ffArgs.Add('-v'); $ffArgs.Add('error')
    if ($StartSeconds -gt 0) { $ffArgs.Add('-ss'); $ffArgs.Add(([string]$StartSeconds)) }
    $ffArgs.Add('-i'); $ffArgs.Add($InputPath)
    if ($DurationSeconds -gt 0) { $ffArgs.Add('-t'); $ffArgs.Add(([string]$DurationSeconds)) }
    foreach ($a in @('-vf', ($filters -join ','), '-r', "$Fps", '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-crf', '18', '-preset', 'medium', '-video_track_timescale', '10000', $OutputPath)) {
        $ffArgs.Add($a)
    }

    $outDir = Split-Path -Parent ([IO.Path]::GetFullPath($OutputPath))
    if ($outDir -and -not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

    $stderr = & $FFmpegPath @ffArgs 2>&1
    if ($LASTEXITCODE -ne 0) { throw "New-PtVideoSegment failed ($LASTEXITCODE): $($stderr -join "`n")" }

    [pscustomobject]@{
        OutputPath = [IO.Path]::GetFullPath($OutputPath)
        SourcePath = [IO.Path]::GetFullPath($InputPath)
        SourceSha256 = (Get-FileHash -LiteralPath $InputPath -Algorithm SHA256).Hash
        Crop = $Crop
        StartSeconds = $StartSeconds
        DurationSeconds = $DurationSeconds
        Title = $Title
    }
}

function Join-PtVideoPresentation {
    <#
    .SYNOPSIS
    Concatenates compatible presentation segments, validates metadata + full decode, extracts review PNGs, and writes a delivery manifest.
    .PARAMETER RemoveDerivedSegments
    Delete only disposable New-PtVideoSegment outputs after successful delivery. Raw inputs are never removed.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object[]]$Segments,
        [Parameter(Mandatory)][string]$OutputPath,
        [string]$CanonicalArchive = '',
        [double[]]$ReviewTimestamps = @(),
        [string]$ManifestPath,
        [string]$FFmpegPath = 'ffmpeg',
        [string]$FFprobePath = 'ffprobe',
        [switch]$KeepSegments,
        [switch]$RemoveDerivedSegments
    )
    if (-not $Segments.Count) { throw 'At least one segment is required.' }
    if ($KeepSegments -and $RemoveDerivedSegments) { throw 'Choose only one segment retention option.' }
    $fullOut = [IO.Path]::GetFullPath($OutputPath)
    $outDir = Split-Path -Parent $fullOut
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null

    $playlistPath = Join-Path $outDir ("playlist-$([guid]::NewGuid().ToString('N').Substring(0,8)).txt")
    $segmentFiles = @($Segments | ForEach-Object { if ($_ -is [string]) { [IO.Path]::GetFullPath($_) } else { [IO.Path]::GetFullPath($_.OutputPath) } })
    $sourcesToKeep = @($Segments | ForEach-Object { if ($_ -is [string]) { [IO.Path]::GetFullPath($_) } else { [IO.Path]::GetFullPath($_.SourcePath) } })
    $manifestTarget = if ($ManifestPath) { [IO.Path]::GetFullPath($ManifestPath) } else { Join-Path $outDir 'delivery-manifest.json' }
    if ($fullOut -in $segmentFiles + $sourcesToKeep -or $manifestTarget -in $segmentFiles + $sourcesToKeep -or $manifestTarget -eq $fullOut) {
        throw 'Presentation outputs must be distinct from inputs and each other.'
    }
    $succeeded = $false
    try {
        # Always use `-safe 0` with escaped paths so filenames with spaces or non-ASCII characters work reliably.
        $lines = foreach ($sf in $segmentFiles) {
            "file '$($sf.Replace("'", "'\''"))'"
        }
        [IO.File]::WriteAllLines($playlistPath, $lines, [Text.UTF8Encoding]::new($false))

        $concatErr = & $FFmpegPath -y -v error -f concat -safe 0 -i $playlistPath -c copy -map_metadata -1 -movflags +faststart $fullOut 2>&1
        if ($LASTEXITCODE -ne 0) { throw "Presentation concatenation failed ($LASTEXITCODE): $($concatErr -join "`n")" }

        $probeJson = (& $FFprobePath -v error -show_entries 'format=duration,size:stream=codec_name,width,height,r_frame_rate,nb_frames' -of json $fullOut 2>&1) -join "`n"
        if ($LASTEXITCODE -ne 0) { throw "Media metadata inspection failed ($LASTEXITCODE): $probeJson" }
        $metadata = $probeJson | ConvertFrom-Json

        $decodeErr = & $FFmpegPath -v error -i $fullOut -f null - 2>&1
        if ($LASTEXITCODE -ne 0) { throw "Presentation full-decode validation failed ($LASTEXITCODE): $($decodeErr -join "`n")" }

        $reviewPngs = @()
        $idx = 0
        foreach ($ts in $ReviewTimestamps) {
            $idx++
            $png = Join-Path $outDir ("review-$('{0:D2}' -f $idx)-t$($ts.ToString('0.##', [Globalization.CultureInfo]::InvariantCulture).Replace('.','_'))s.png")
            $exErr = & $FFmpegPath -y -v error -ss $ts -i $fullOut -frames:v 1 $png 2>&1
            if ($LASTEXITCODE -ne 0 -or -not [IO.File]::Exists($png)) {
                throw "Failed extracting review frame at ${ts}s: $($exErr -join "`n")"
            }
            $reviewPngs += $png
        }

        $encoderVer = ((& $FFmpegPath -version) | Select-Object -First 1)
        $sources = @(foreach ($seg in $Segments) {
            if ($seg -is [string]) {
                [ordered]@{ Segment = (Split-Path -Leaf $seg); Path = $seg; Sha256 = (Get-FileHash -LiteralPath $seg -Algorithm SHA256).Hash }
            } else {
                [ordered]@{
                    Segment         = $seg.Title
                    SourcePath      = $seg.SourcePath
                    SourceSha256    = $seg.SourceSha256
                    Crop            = $seg.Crop
                    StartSeconds    = $seg.StartSeconds
                    DurationSeconds = $seg.DurationSeconds
                }
            }
        })
        $manifest = [ordered]@{
            CanonicalArchive = $CanonicalArchive
            Output = [ordered]@{
                File      = (Split-Path -Leaf $fullOut)
                Sha256    = (Get-FileHash -LiteralPath $fullOut -Algorithm SHA256).Hash
                SizeBytes = (Get-Item -LiteralPath $fullOut).Length
                Duration  = $metadata.format.duration
                Encoder   = $encoderVer
            }
            Sources = $sources
        }
        $manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $manifestTarget -Encoding utf8 -ErrorAction Stop
        $succeeded = $true

        [pscustomobject]@{
            OutputPath   = $fullOut
            Metadata     = $metadata
            ReviewFrames = $reviewPngs
            ManifestPath = $manifestTarget
        }
    } finally {
        Remove-Item -LiteralPath $playlistPath -Force -ErrorAction SilentlyContinue
        if ($succeeded -and $RemoveDerivedSegments) {
            foreach ($sf in ($segmentFiles | Sort-Object -Unique)) {
                if ($sf -notin $sourcesToKeep) { Remove-Item -LiteralPath $sf -Force -ErrorAction Stop }
            }
        }
    }
}
#endregion
