#requires -Version 7.0
<#
.SYNOPSIS
Offline HTML report, export and archive acceptance; no product or desktop operations.
.EXAMPLE
.\Test-PtHtmlReport.ps1 -Workspace C:\temp\html-report-new
#>
param([Parameter(Mandatory)][string]$Workspace, [string]$ArchivedResults)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot\..\pt-verification-report.ps1"
. "$PSScriptRoot\..\pt-verification-render.ps1"
$Workspace = [IO.Path]::GetFullPath($Workspace)
if (Test-Path -LiteralPath $Workspace) { throw 'Use a new test workspace.' }
[IO.Directory]::CreateDirectory($Workspace) | Out-Null
$checks = [Collections.Generic.List[object]]::new()
function Require([bool]$Value, [string]$Message) { if (-not $Value) { throw $Message } }
function Reject([scriptblock]$Action) {
    $failed = $false
    try { & $Action | Out-Null } catch { $failed = $true }
    Require $failed 'Expected rejection.'
}
function Check([string]$Name, [scriptblock]$Action) {
    & $Action | Out-Null
    $checks.Add(@{Name=$Name;Status='PASS'})
}
function Render($State) {
    $before = ConvertTo-Json $State -Depth 60 -Compress
    $output = @(ConvertTo-PtVerificationHtml $State 'details.md' 'results.json' 'artifact-manifest.json')
    Require ($output.Count -eq 1 -and $output[0] -is [string]) 'Renderer must return one string.'
    Require ($before -ceq (ConvertTo-Json $State -Depth 60 -Compress)) 'Rendering mutated source state.'
    $output[0]
}
$text = "Unicode $([char]0x4e2d) | & `"quoted`" <script>alert('bad')</script> [link](javascript:bad)`nSecond line"
$state = @{
    Metadata=@{Module='HTML fixture';Scenario='InfrastructureAcceptance';Bits='Synthetic only';Created='2026-01-02T03:04:05Z'}
    Signoff='WITHHELD';SignoffReasons=@($text,'Unobserved condition remains.')
    Items=@(
        @{Id='case a';Description=$text;Verdict='FAIL';Category='product';Admin='NO';Clarity='CLEAR';Reason=$text
            Assertions=@(
                @{Id='same';Description=$text;Reason=$text;Verdict='FAIL';Category='product';Sequence=8
                    Evidence=@(@{Path='evidence\screen (1) #.png';Kind='Screenshot';Synthetic=$true})}
                @{Id='unseen';Description='Pending expectation';Reason='Not observed';Verdict='NOT-OBSERVED';Category='not-observed';Evidence=@()}
            )}
        @{Id='case-a';Description='Independent passing case';Verdict='PASS';Category='synthetic';Admin='NO';Clarity='CLEAR'
            Assertions=@(@{Id='same';Description='Passing expectation';Reason='Observed';Verdict='PASS';Category='synthetic';Evidence=@()})}
        @{Id='blocked';Description='Conditional case';Verdict='BLOCKED';Category='BLK-HARDWARE';Admin='NO';Clarity='CLEAR'
            Assertions=@(@{Id='condition';Description='Needs unavailable fixture';Reason='Hardware absent';Verdict='BLOCKED';Category='BLK-HARDWARE';Evidence=@()})}
        @{Id='admin-only';Description='Elevated case';Verdict='SKIPPED';Category='SKIP-ADMIN';Admin='YES';Clarity='CLEAR'
            Assertions=@(@{Id='elevated';Description='Requires admin';Reason='Current session is not elevated';Verdict='SKIPPED';Category='SKIP-ADMIN';Evidence=@()})}
    )
    Attempts=@(
        @{Id='cleanup-old';ItemId='';Kind='Normal';Phase='Cleanup';Complete=$true;Name='Old'}
        @{Id='cleanup-current';ItemId='';Kind='Normal';Phase='Cleanup';Complete=$true;Name='Current'}
    )
    Restoration=@(
        @{AttemptId='cleanup-old';Data=@{Verdict='FAIL';Reason='Earlier failure';Evidence=@()}}
        @{AttemptId='cleanup-current';Data=@{Verdict='PASS';Reason='Named fixture only';Evidence=@()}}
    )
    Completion=@{NoFriction=$true}
}
Check 'HTML covers all assertions safely, without mutating or reinterpreting state' {
    $report = Render $state
    Require ($report.StartsWith('<!doctype html>')) 'Not an HTML document.'
    Require ([regex]::Matches($report,'<article class="assertion"').Count -eq 5) 'Dropped assertions.'
    Require ($report.Contains('aria-label="Checklist item totals"') -and
        $report.Contains('<strong data-count="PASS">1</strong><span>checklist items PASS</span>') -and
        $report.Contains('<strong data-count="FAIL">1</strong><span>checklist items FAIL</span>') -and
        $report.Contains('<strong data-count="BLOCKED">1</strong><span>checklist items BLOCKED</span>') -and
        $report.Contains('<strong data-count="SKIPPED">1</strong><span>checklist items SKIPPED</span>')) 'Overview metrics must report checklist-item totals including SKIPPED.'
    Require ($report.Contains('<option>SKIPPED</option>') -and $report.Contains('badge skipped')) 'SKIPPED filter/badge missing.'
    Require ($report.Contains('data-verdict="NOT-OBSERVED"') -and $report.Contains('data-statuses="FAIL NOT-OBSERVED"')) 'Unobserved child hidden under FAIL.'
    $ids = @([regex]::Matches($report,'(?<![-\w])id="([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    Require (@($ids | Group-Object | Where-Object Count -gt 1).Count -eq 0) 'Duplicate HTML IDs.'
    Require (-not $report.Contains("<script>alert('bad')</script>")) 'Unescaped input markup.'
    Require ($report.Contains('&lt;script&gt;') -and $report.Contains('screen%20%281%29%20%23.png')) 'HTML/URL encoding missing.'
    Require ($report.Contains('Sign-off: WITHHELD') -and $report.Contains('Not a product signoff.')) 'Signoff/synthetic boundary lost.'
    Require ($report.Contains('<strong>Current restoration</strong>: <strong>PASS</strong>')) 'Latest restoration projection not reused.'
    Require ($report.Contains('<strong>Historical unsuccessful receipts</strong>: 1.')) 'Restoration history lost.'
    foreach ($section in 'overview','coverage','assertions','restoration','statistics','retrospective') {
        Require ($report.Contains("id=`"$section`"")) "Missing report section: $section"
    }
    [IO.File]::WriteAllText("$Workspace\fixture.html",$report)
    [IO.File]::WriteAllText("$Workspace\fixture-state.json",(ConvertTo-Json $state -Depth 40))
}
Check 'Unsafe evidence paths rejected before links are emitted' {
    foreach ($path in 'https://example.com/a','javascript:alert(1)','..\escape.txt','\absolute.txt','C:\outside.txt','a/../../b') {
        $copy = ConvertFrom-PtReportJson (ConvertTo-Json $state -Depth 40)
        $copy.Items[0].Assertions[0].Evidence[0].Path = $path
        Reject { Render $copy }
    }
    Reject { ConvertTo-PtVerificationHtml $state '..\details.md' results.json artifact-manifest.json }
}
Check 'Legacy and partial states keep missing restoration and unobserved coverage explicit' {
    $copy = ConvertFrom-PtReportJson (ConvertTo-Json $state -Depth 40)
    $copy.Completion = $null
    $copy.Attempts += [pscustomobject]@{Id='empty-latest';ItemId='';Kind='Normal';Phase='Cleanup';Complete=$true;Name='No receipt'}
    $report = Render $copy
    Require ($report.Contains('Partial run:') -and $report.Contains('<strong>Current restoration</strong>: <strong>MISSING</strong>')) 'Partial/latest-missing state hidden.'
    Require ($report.Contains('Unavailable in the supplied state')) 'Unavailable statistics inferred.'
}
Check 'Export returns HTML and archive hashes protect it after relocation; legacy Markdown still validates' {
    Set-StrictMode -Off
    $inputs = @('Skill','Profile','Checklist','Helper' | ForEach-Object { @{Name="$_.ps1";Role=$_;Path=$PSCommandPath} })
    $run = New-PtVerificationRun -Workspace "$Workspace\run" -Module 'Synthetic HTML export' -Bits 'No product execution' `
        -Scenario InfrastructureAcceptance -Items @(@{Id='I1';Description='Missing observation';Admin='NO';Clarity='CLEAR';UserVisible=$false
            Assertions=@(@{Id='value';Description='Required condition'})}) -Inputs $inputs
    $partial = Export-PtVerificationReport $run
    Require ($partial.Report -like '*report.html') 'Partial export did not return HTML.'
    Require (Test-PtVerificationArchive $run.Workspace -ManifestName (Split-Path $partial.Manifest -Leaf)).Valid 'Partial HTML archive failed.'
    $final = Complete-PtVerificationRun $run -NoFriction
    Require ($final.Report -eq "$($run.Workspace)\report.html" -and -not (Test-Path "$($run.Workspace)\report.md")) 'HTML is not the primary report.'
    $manifest = ConvertFrom-PtReportJson ([IO.File]::ReadAllText($final.Manifest))
    Require ($manifest.ReportPath -eq 'report.html' -and $manifest.DetailsPath -eq 'details.md') 'Manifest paths wrong.'
    Move-Item -LiteralPath $run.Workspace -Destination "$Workspace\moved"
    Require (Test-PtVerificationArchive "$Workspace\moved").Valid 'Moved HTML archive failed.'
    $path = "$Workspace\moved\report.html"
    $bytes = [IO.File]::ReadAllBytes($path)
    [IO.File]::AppendAllText($path,'tamper')
    Reject { Test-PtVerificationArchive "$Workspace\moved" }
    [IO.File]::WriteAllBytes($path,$bytes)
    $manifest.Files = @($manifest.Files | Where-Object Path -ne 'report.html')
    [IO.File]::WriteAllText("$Workspace\moved\omitted.json",(ConvertTo-Json $manifest -Depth 20))
    Reject { Test-PtVerificationArchive "$Workspace\moved" -ManifestName omitted.json }
    $oldRun = Open-PtVerificationRun "$Workspace\moved"
    $old = ConvertTo-PtVerificationSummary (Get-PtReportState $oldRun) details.md results.json artifact-manifest.json
    [IO.File]::WriteAllText("$Workspace\moved\report.md",$old)
    $manifest.ReportPath='report.md'
    $manifest.Files += Get-PtReportFileReference $oldRun report.md Report 'Legacy Markdown review'
    [IO.File]::WriteAllText("$Workspace\moved\legacy.json",(ConvertTo-Json $manifest -Depth 20))
    Require (Test-PtVerificationArchive "$Workspace\moved" -ManifestName legacy.json).Valid 'Legacy Markdown archive stopped validating.'
}
if ($ArchivedResults) {
    Check 'Authentic archived state renders read-only with identical verdicts and counts' {
        $before = (Get-FileHash -LiteralPath $ArchivedResults).Hash
        $archived = ConvertFrom-PtReportJson ([IO.File]::ReadAllText($ArchivedResults))
        $report = Render $archived
        Require ([regex]::Matches($report,'<article class="assertion"').Count -eq @($archived.Items.Assertions).Count) 'Archive assertion count changed.'
        Require ([regex]::Matches($report,'<details class="case"').Count -eq $archived.Items.Count) 'Archive item count changed.'
        [IO.File]::WriteAllText("$Workspace\archived-report.html",$report)
        Require ((Get-FileHash -LiteralPath $ArchivedResults).Hash -ceq $before) 'Archive was changed.'
    }
}
[IO.File]::WriteAllText("$Workspace\acceptance-results.json",(ConvertTo-Json $checks.ToArray() -Depth 5))
"PASS: $($checks.Count) HTML report checks. $Workspace"
