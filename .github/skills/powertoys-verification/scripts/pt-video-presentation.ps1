#requires -Version 7.2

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
