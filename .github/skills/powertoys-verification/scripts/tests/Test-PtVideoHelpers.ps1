#requires -Version 7.2
param([string]$Workspace = (Join-Path $env:TEMP "pt-video-helpers-$([guid]::NewGuid().ToString('N'))"))
$ErrorActionPreference = 'Stop'
$skill = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. "$skill\scripts\pt-video-capture.ps1"
. "$skill\scripts\pt-video-presentation.ps1"

[IO.Directory]::CreateDirectory($Workspace) | Out-Null
function Require([bool]$Condition, [string]$Message) { if (-not $Condition) { throw $Message } }

try {
    # 1. Drawtext escaping (Windows drive colon + literal text colons/percent)
    $fontEsc = Format-PtDrawtextValue -Value 'C:\Windows\Fonts\segoeui.ttf' -FontPath
    Require ($fontEsc -ceq "'C\:/Windows/Fonts/segoeui.ttf'") "Unexpected font escaping: $fontEsc"
    $textEsc = Format-PtDrawtextValue -Value 'Bug #46032: 100% fixed'
    Require ($textEsc -ceq "'Bug #46032\: 100% fixed'") "Unexpected text escaping: $textEsc"

    # 2. Generate two tiny synthetic 1s MP4 clips and test New-PtVideoSegment + Join-PtVideoPresentation
    $raw1 = Join-Path $Workspace 'raw1.mp4'
    $raw2 = Join-Path $Workspace 'raw2.mp4'
    & ffmpeg -y -v error -f lavfi -i 'color=c=#202020:s=640x480:d=1:r=10' -c:v libx264 -pix_fmt yuv420p $raw1
    Require ($LASTEXITCODE -eq 0) 'Failed generating raw1.mp4'
    & ffmpeg -y -v error -f lavfi -i 'color=c=#103010:s=800x600:d=1:r=10' -c:v libx264 -pix_fmt yuv420p $raw2
    Require ($LASTEXITCODE -eq 0) 'Failed generating raw2.mp4'

    $deliv = Join-Path $Workspace 'delivery'
    $seg1 = New-PtVideoSegment -InputPath $raw1 -OutputPath (Join-Path $deliv 's1.mp4') `
        -Title 'BEFORE | Baseline: 0.103' -Subtitle 'OS: zh-CN | Config: en-US' -Caption 'Note: test clip' `
        -AccentColor '#d13438' -TitleColor '#ff8a8a' -Width 640 -Height 480
    $seg2 = New-PtVideoSegment -InputPath $raw2 -OutputPath (Join-Path $deliv 's2.mp4') `
        -Title 'AFTER | PR #52837: en-US' -Subtitle 'OS: zh-CN | Config: en-US' -Caption 'Cropped region (100%)' `
        -Crop '400:300:100:100' -Width 640 -Height 480

    $finalMp4 = Join-Path $deliv 'demo.mp4'
    $joined = Join-PtVideoPresentation -Segments @($seg1, $seg2) -OutputPath $finalMp4 `
        -CanonicalArchive $Workspace -ReviewTimestamps @(0.3, 1.3)
    Require ([IO.File]::Exists($joined.OutputPath)) 'Final concatenated MP4 missing'
    Require ($joined.ReviewFrames.Count -eq 2 -and [IO.File]::Exists($joined.ReviewFrames[0])) 'Review PNG extraction failed'
    Require ([IO.File]::Exists($joined.ManifestPath)) 'delivery-manifest.json missing'
    $man = Get-Content -LiteralPath $joined.ManifestPath -Raw | ConvertFrom-Json
    Require ($man.Output.Sha256 -ceq (Get-FileHash $finalMp4 -Algorithm SHA256).Hash) 'Manifest output hash mismatch'
    Require ($man.Sources.Count -eq 2 -and $man.Sources[1].Crop -ceq '400:300:100:100') 'Manifest source metadata mismatch'
    Require (-not [IO.File]::Exists($seg1.OutputPath)) 'Intermediate segments should be cleaned up unless -KeepSegments'

    # 3. Start-PtWindowRecording / Complete-PtWindowRecording with mock winapp stub (stderr noise + workflow env restore + register)
    $runWs = Join-Path $Workspace 'run'
    $checkFile = Join-Path $Workspace 'check.md'
    [IO.File]::WriteAllText($checkFile, '# check')
    $items = @([pscustomobject]@{
        Id='T1'; Description='Video capture test'; Admin='NO'; Clarity='CLEAR'; UserVisible=$true
        Assertions=@([pscustomobject]@{Id='T1.a'; Description='Captures and registers MP4'})
    })
    $inputs = @(Get-PtVerificationInputs -Skill $skill -Inputs @(@{Name='check.md'; Role='Checklist'; Path=$checkFile}))
    $run = New-PtVerificationRun -Workspace $runWs -Module 'VideoHelperTest' -Bits 'offline test' -Scenario B `
        -Items $items -Inputs $inputs -VideoPlan @(@{Id='f1'; Description='Test flow'; Requirement='Required'; Assertions=@('T1/T1.a')})
    $attempt = Start-PtVerificationAttempt -Run $run -ItemId 'T1' -Kind Normal -Name 'Mock capture' -Activate

    # Create mock winapp.cmd that writes stderr noise, copies raw1.mp4 to -o, creates .frames bundle, and prints JSON to stdout
    $mockCmd = Join-Path $Workspace 'mock-winapp.cmd'
    $mockPs1 = Join-Path $Workspace 'mock-winapp.ps1'
    @"
if (`$args -contains 'yield') { exit 0 }
`$outIdx = [Array]::IndexOf(`$args, '-o')
`$outPath = `$args[`$outIdx + 1]
Copy-Item -LiteralPath '$raw1' -Destination `$outPath -Force
`$fr = Join-Path ([IO.Path]::GetDirectoryName(`$outPath)) ([IO.Path]::GetFileNameWithoutExtension(`$outPath) + '.frames')
`$fdir = Join-Path `$fr 'frames'
New-Item -ItemType Directory -Path `$fdir -Force | Out-Null
[IO.File]::WriteAllBytes((Join-Path `$fdir 'f0.jpg'), [byte[]]@(0xFF,0xD8,0xFF,0xD9))
'{"file":"frames/f0.jpg","elapsedMs":50}' | Set-Content -LiteralPath (Join-Path `$fr 'frames.ndjson') -Encoding utf8
[Console]::Error.WriteLine('non-json stderr diagnostic line: {not-valid-merged}')
[Console]::Out.WriteLine((@{ workflowId = `$env:WINAPP_UI_WORKFLOW_ID; codec = 'h264' } | ConvertTo-Json -Compress))
"@ | Set-Content -LiteralPath $mockPs1 -Encoding utf8
    "@pwsh -NoProfile -File `"$mockPs1`" %*" | Set-Content -LiteralPath $mockCmd -Encoding ascii

    $env:WINAPP_UI_WORKFLOW_ID = 'orig-wf-id'
    $rec = Invoke-PtVerificationStep -Attempt $attempt -Name 'Record clip' -Command 'Start+Complete-PtWindowRecording' -Action {
        $r = Start-PtWindowRecording -Attempt $attempt -Hwnd 12345 -FileName 'clip.mp4' -DurationSec 2 -WinAppExecutable $mockCmd
        Require ($env:WINAPP_UI_WORKFLOW_ID -ceq $r.WorkflowId -and $r.WorkflowId -cne 'orig-wf-id') 'Workflow ID was not set on parent env'
        Complete-PtWindowRecording -Recording $r -Register -Description 'Mock clip' -BundleName 'clip.frames'
    }
    Require ($env:WINAPP_UI_WORKFLOW_ID -ceq 'orig-wf-id') "WINAPP_UI_WORKFLOW_ID was not restored: $($env:WINAPP_UI_WORKFLOW_ID)"
    Require ($rec.Metadata.workflowId -cne 'orig-wf-id' -and $rec.Metadata.codec -ceq 'h264') 'Mock JSON stdout or workflow propagation failed'
    Require ($rec.DurationSec -gt 0.5 -and $rec.DurationSec -lt 1.5) "Unexpected measured duration: $($rec.DurationSec)"
    Require ($null -ne $rec.Video -and $null -ne $rec.Bundle) 'Video or frame bundle was not registered'
    Stop-PtVerificationAttempt $attempt -Reason 'Done'
    Remove-Item Env:\WINAPP_UI_WORKFLOW_ID -ErrorAction SilentlyContinue

    "PASS: pt-video-capture.ps1 and pt-video-presentation.ps1 verified ($Workspace)"
} finally {
    Remove-Item Env:\WINAPP_UI_WORKFLOW_ID -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $Workspace) { Remove-Item -LiteralPath $Workspace -Recurse -Force -ErrorAction SilentlyContinue }
}
