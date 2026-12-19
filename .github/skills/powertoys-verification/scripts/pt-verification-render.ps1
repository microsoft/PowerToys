<#
.SYNOPSIS
Defines an offline, dependency-free compact verification report renderer.
.DESCRIPTION
Importing this file only defines functions. Rendering reads the supplied state, never the
machine or artifacts, and returns one Markdown or HTML string without writing files or changing gates.
.EXAMPLE
ConvertTo-PtVerificationSummary -State $state -DetailsName details.md -ResultsName results.json -ManifestName artifact-manifest.json
#>
function ConvertTo-PtMediaRangeLinks {
    param([object[]]$MediaRanges=@())
    function MediaTime([double]$Value) {
        if($Value -eq 0){return '0'}
        $text=$Value.ToString('R',[Globalization.CultureInfo]::InvariantCulture)
        if($text -notmatch '^(\d+)(?:\.(\d+))?[Ee]([+-]?\d+)$'){return $text}
        $digits=$Matches[1]+$Matches[2]
        $point=$Matches[1].Length+[int]$Matches[3]
        if($point -le 0){return '0.'+('0'*(-$point))+$digits}
        if($point -ge $digits.Length){return $digits+('0'*($point-$digits.Length))}
        $digits.Insert($point,'.')
    }
    $links=@(foreach($range in $MediaRanges){
        $start=[double]$range.StartSeconds;$end=[double]$range.EndSeconds
        if([double]::IsNaN($start) -or [double]::IsInfinity($start) -or [double]::IsNaN($end) -or
            [double]::IsInfinity($end) -or $start -lt 0 -or $end -le $start){throw 'Invalid media range bounds.'}
        $from=MediaTime $start
        $to=MediaTime $end
        $label=[Net.WebUtility]::HtmlEncode([string]$range.Label)
        $label=[regex]::Replace($label,'[\\|`*_\[\]!~#\r\n]',{param($m)'&#'+[int][char]$m.Value+';'})
        $path=(([string]$range.Path).Replace('\','/') -split '/'|ForEach-Object {[Uri]::EscapeDataString($_)}) -join '/'
        "[$label ($from-$to s)]($path#t=$from,$to)"
    })
    $links -join '; '
}

function ConvertTo-PtVideoCoverageReport {
    param([Parameter(Mandatory)]$Coverage)
    function VideoText([string]$Text){
        $escaped=[Net.WebUtility]::HtmlEncode($Text)
        $escaped=[regex]::Replace($escaped,'[\\|`*_\[\]!~]|(?<!&)#',{param($m)'&#'+[int][char]$m.Value+';'})
        $escaped.Replace("`r`n",'<br>').Replace("`n",'<br>').Replace("`r",'<br>')
    }
    $lines=[Collections.Generic.List[string]]::new()
    $lines.Add('## PR video coverage')
    $lines.Add('')
    $lines.Add("**Video policy v$($Coverage.PolicyVersion)**: $(if($Coverage.Complete){'complete'}else{'incomplete'}). Separate from product verdicts; capture limitations do not assign product FAIL.")
    $lines.Add('')
    $lines.Add('| Flow | Video status | Covered assertions | Evidence / reason |')
    $lines.Add('|---|---|---|---|')
    foreach($flow in $Coverage.Flows){
        $count=if($flow.Status -eq 'Exempt'){'Not applicable'}else{"$(@($flow.CoveredAssertions).Count)/$(@($flow.Assertions).Count)"}
        $detail=VideoText $flow.Reason
        if(@($flow.MediaRanges).Count){$detail+=' '+(ConvertTo-PtMediaRangeLinks $flow.MediaRanges)}
        if($flow.Status -ne 'Exempt' -and @($flow.MissingAssertions).Count){$detail+='<br>Missing: '+(VideoText ($flow.MissingAssertions -join ', '))}
        foreach($file in $flow.Evidence){
            $path=($file.Path.Replace('\','/') -split '/'|ForEach-Object {[Uri]::EscapeDataString($_)}) -join '/'
            $detail+=" [Blocker evidence]($path)"
        }
        $lines.Add("| $(VideoText $flow.Id): $(VideoText $flow.Description) | **$(VideoText $flow.Status)** | $count | $detail |")
    }
    $lines.Add('')
    $lines -join "`n"
}

function ConvertTo-PtVerificationSummary {
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][ValidateNotNull()]$State,
        [Parameter(Mandatory)][string]$DetailsName,
        [Parameter(Mandatory)][string]$ResultsName,
        [Parameter(Mandatory)][string]$ManifestName,
        [ValidateSet('Markdown','Html')][string]$Format = 'Markdown'
    )

    function Get-Field($Object, [string]$Name) {
        if ($null -eq $Object) { return $null }
        if ($Object -is [Collections.IDictionary]) { return $Object[$Name] }
        $property = $Object.PSObject.Properties[$Name]
        if ($null -ne $property) { return $property.Value }
        return $null
    }
    function Escape-Text([AllowNull()][AllowEmptyString()][string]$Text) {
        $encoded = [Net.WebUtility]::HtmlEncode($Text)
        $encoded = [regex]::Replace($encoded, '[\\|`*_\[\]!~]|(?<!&)#', { param($match) '&#' + [int][char]$match.Value + ';' })
        $encoded.Replace("`r`n", '<br>').Replace("`n", '<br>').Replace("`r", '<br>')
    }
    function Link([string]$Label, [string]$Path, [string]$Anchor = '') {
        if ($Format -eq 'Html') { Assert-LocalPath $Path }
        $url = (($Path.Replace('\', '/') -split '/') | ForEach-Object { [Uri]::EscapeDataString($_) }) -join '/'
        if ($Anchor) { $url += '#' + [Uri]::EscapeDataString($Anchor) }
        "[$(Escape-Text $Label)]($url)"
    }
    function Evidence-Links($Evidence,$MediaRanges=@()) {
        $files = @($Evidence | Where-Object { $null -ne $_ })
        $ranges=@($MediaRanges|Where-Object {$null -ne $_})
        if ($Format -eq 'Html') {
            foreach ($reference in @($files) + @($ranges)) { Assert-LocalPath $reference.Path }
        }
        if($ranges.Count){
            $links=ConvertTo-PtMediaRangeLinks $ranges
            $other=@($files|Where-Object {$_.Path -cnotin $ranges.Path})
            if($other.Count){$links+='; '+(Evidence-Links $other)}
            return $links
        }
        $ordered = @($files | Where-Object Kind -eq 'Video') + @($files | Where-Object Kind -eq 'Screenshot') +
            @($files | Where-Object Kind -notin 'Screenshot','Video')
        if ($ordered.Count -gt 1 -and $ordered[0].Kind -in 'Screenshot','Video') {
            $other = @($files | Where-Object Kind -notin 'Screenshot','Video' | Select-Object -First 1)
            if ($other.Count) { $ordered = @($ordered[0], $other[0]) }
        }
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $links = @(
            foreach ($file in $ordered) {
                if (-not $file.Path) { throw 'Evidence reference is missing its Path.' }
                if (-not $seen.Add($file.Path)) { continue }
                $label = switch ($file.Kind) {
                    'Screenshot' { 'Screenshot' }
                    'Video' { 'Video' }
                    'Restoration' { 'Restoration receipt' }
                    'Source' { 'Source' }
                    default { 'Evidence' }
                }
                if (Get-Field $file 'Synthetic') { $label += ' (synthetic)' }
                if (Get-Field $file 'ReferenceOnly') { $label += ' (history only)' }
                Link $label $file.Path
                if ($seen.Count -eq 2) { break }
            }
        )
        if ($links.Count) { $links -join '; ' } else { 'No evidence recorded.' }
    }
    function Verdict-Counts($Rows) {
        $rowsArray = @($Rows | Where-Object { $null -ne $_ })
        $parts = @(
            foreach ($verdict in 'PASS', 'FAIL', 'BLOCKED', 'NOT-OBSERVED') {
                "**${verdict}**: $(@($rowsArray | Where-Object Verdict -eq $verdict).Count)"
            }
            foreach ($group in @($rowsArray | Where-Object { $_.Verdict -notin 'PASS', 'FAIL', 'BLOCKED', 'NOT-OBSERVED' } | Group-Object Verdict)) {
                "**$(Escape-Text $group.Name)**: $($group.Count)"
            }
        )
        "**Total**: $($rowsArray.Count); " + ($parts -join '; ')
    }
    function Assert-LocalPath([string]$Path) {
        if ([string]::IsNullOrWhiteSpace($Path) -or $Path -match '^[\\/]|[:\x00-\x1f]' -or
            @($Path.Replace('\','/').Split('/') | Where-Object { $_ -in '', '.', '..' }).Count) {
            throw 'HTML report links must be relative archive paths without traversal or a URL scheme.'
        }
    }
    function Format-Statistic($Value, [switch]$Count) {
        if ($null -eq $Value) { return 'unavailable' }
        $numeric = [Type]::GetTypeCode($Value.GetType()).ToString() -in
            'Byte','SByte','Int16','UInt16','Int32','UInt32','Int64','UInt64','Single','Double','Decimal'
        if (-not $numeric -or [double]::IsNaN([double]$Value) -or [double]::IsInfinity([double]$Value) -or
            $Value -lt 0 -or ($Count -and [Math]::Truncate([double]$Value) -ne [double]$Value)) {
            throw 'Statistics values must be finite nonnegative numbers; counts must be integers.'
        }
        $Value.ToString($(if ($Count) { '0' } else { '0.###' }), [Globalization.CultureInfo]::InvariantCulture)
    }
    function Get-ChecklistPresentation($Item) {
        $source = [string]$Item.Description
        $header = [regex]::Match($source, '\A- \[ \] \*\*(?<title>[^\r\n]+?)\*\* \[ID: ' +
            [regex]::Escape([string]$Item.Id) + '\] \[ADMIN: ' + [regex]::Escape([string]$Item.Admin) +
            '\]' + $(if ($Item.Clarity -ceq 'CLEAR') { '(?: \[CLARITY: CLEAR\])?' }
                else { ' \[CLARITY: ' + [regex]::Escape([string]$Item.Clarity) + '\]' }) + '(?:\r?\n|\z)')
        if (-not $header.Success) { return $null }
        $blocks = [regex]::Matches($source, '(?ms)^  - \*\*(?<id>[^*\r\n]+)\*\*: (?<body>.*?)(?=^  - \*\*|\n\s*\n|\z)')
        if (-not $blocks.Count) {
            $descriptions = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
            foreach ($child in $Item.Assertions) { $descriptions.Add($child.Id,[string]$child.Description) }
            return [pscustomobject]@{Title=$header.Groups['title'].Value
                Context=$source.Substring($header.Length).Trim();Assertions=$descriptions}
        }
        if ($blocks.Count -ne @($Item.Assertions).Count) { return $null }
        $descriptions = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
        foreach ($block in $blocks) {
            $id = $block.Groups['id'].Value
            $children = @($Item.Assertions | Where-Object Id -CEQ $id)
            # Remove only exact duplicates of the independently rendered child descriptions.
            $bodyText = ([regex]::Replace($block.Groups['body'].Value.Trim(), '\s*\n\s*', ' ')).Trim()
            $childText = ([string]$children[0].Description).Trim()
            if ($children.Count -ne 1 -or ($block.Value.Trim() -cne $childText -and $bodyText -cne $childText) -or
                $descriptions.ContainsKey($id) -or [string]::IsNullOrWhiteSpace($bodyText)) { return $null }
            $descriptions.Add($id, $block.Groups['body'].Value.TrimEnd())
        }
        $context = $source
        for ($index = $blocks.Count - 1; $index -ge 0; $index--) {
            $context = $context.Remove($blocks[$index].Index, $blocks[$index].Length)
        }
        $context = $context.Substring($header.Length).Trim()
        [pscustomobject]@{ Title = $header.Groups['title'].Value; Context = $context; Assertions = $descriptions }
    }

    foreach ($name in $DetailsName, $ResultsName, $ManifestName) {
        if ([string]::IsNullOrWhiteSpace($name) -or $name -in '.', '..' -or $name -match '[\\/:*?"<>|\x00-\x1f]') {
            throw 'Report targets must be nonempty basenames, not paths.'
        }
    }
    $metadata = Get-Field $State 'Metadata'
    if ($null -eq $metadata -or $null -eq (Get-Field $State 'Items') -or -not (Get-Field $State 'Signoff')) {
        throw 'State must supply Metadata, Items and Signoff from Get-PtReportState or results.json.'
    }
    $items = @($State.Items)
    $attempts = @(Get-Field $State 'Attempts' | Where-Object { $null -ne $_ })
    $events = @(Get-Field $State 'Events' | Where-Object { $null -ne $_ })
    $corrections = @($events | Where-Object Type -eq 'AssertionInvalidated')
    if (-not $events.Count) {
        $corrections = @($items | ForEach-Object { Get-Field $_ 'Corrections' } | Where-Object { $null -ne $_ })
    }
    $latestCleanup = @($attempts | Where-Object { $_.Phase -eq 'Cleanup' -and $_.Kind -eq 'Normal' } | Select-Object -Last 1)
    $restoration = @(Get-Field $State 'Restoration' | Where-Object { $null -ne $_ })
    $hasCurrent = if ($State -is [Collections.IDictionary]) { $State.Contains('CurrentRestoration') } else { $null -ne $State.PSObject.Properties['CurrentRestoration'] }
    $hasHistory = if ($State -is [Collections.IDictionary]) { $State.Contains('HistoricalRestorationFailures') } else { $null -ne $State.PSObject.Properties['HistoricalRestorationFailures'] }
    $current = @(
        if ($latestCleanup.Count) {
            $receipts = if ($hasCurrent) { @(Get-Field $State 'CurrentRestoration') } else { $restoration }
            $receipts | Where-Object { $null -ne $_ -and $_.AttemptId -ceq $latestCleanup[0].Id }
        }
    )
    $historicalFailures = @(
        if ($hasHistory) { Get-Field $State 'HistoricalRestorationFailures' }
        else {
            $restoration | Where-Object {
                $_.Data.Verdict -ne 'PASS' -and (-not $latestCleanup.Count -or $_.AttemptId -cne $latestCleanup[0].Id)
            }
        }
    )
    $historicalFailures = @($historicalFailures | Where-Object { $null -ne $_ })
    $restorationStatus = if (-not $current.Count) { 'MISSING' }
        elseif (@($current | Where-Object { $_.Data.Verdict -ne 'PASS' }).Count -or -not $latestCleanup[0].Complete) { 'BLOCKED' }
        else { 'PASS' }

    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add("# $(Escape-Text $metadata.Module) verification report")
    $lines.Add('')
    $lines.Add('## Summary')
    $lines.Add("**Signoff**: **$(Escape-Text $State.Signoff)** (as recorded).")
    $lines.Add('')
    $lines.Add("**BITS**: $(Escape-Text $metadata.Bits)")
    $lines.Add('')
    $lines.Add("**Scenario**: $(Escape-Text $metadata.Scenario)")
    if ($metadata.Scenario -eq 'InfrastructureAcceptance') {
        $lines.Add('**SYNTHETIC INFRASTRUCTURE ACCEPTANCE ONLY. Not a product signoff.**')
    }
    $created = Get-Field $metadata 'Created'
    if ($created) {
        if ($created -is [DateTimeOffset]) {
            $created = $created.ToString('o', [Globalization.CultureInfo]::InvariantCulture)
        } elseif ($created -is [DateTime]) {
            # Do not derive a local UTC offset from the rendering machine.
            $suffix = if ($created.Kind -eq [DateTimeKind]::Utc) { 'Z' } else { '' }
            $created = $created.ToString('yyyy-MM-ddTHH:mm:ss.fffffff', [Globalization.CultureInfo]::InvariantCulture) + $suffix
        }
        $lines.Add("**Recorded at**: $(Escape-Text $created)")
    }
    $lines.Add('')
    $lines.Add("**Items** - $(Verdict-Counts $items)")
    $product = @($items | Where-Object { $_.Verdict -eq 'FAIL' -and $_.Category -eq 'product' }).Count
    $checklist = @($items | Where-Object { $_.Verdict -eq 'FAIL' -and $_.Category -like 'checklist*' }).Count
    $other = @($items | Where-Object { $_.Verdict -eq 'FAIL' -and $_.Category -ne 'product' -and $_.Category -notlike 'checklist*' }).Count
    $lines.Add("FAIL categories: product $product; checklist $checklist; other $other.")
    $lines.Add('')
    $lines.Add("**Subassertions** - $(Verdict-Counts @($items | ForEach-Object Assertions))")
    $blockers = @($items | Where-Object Verdict -eq 'BLOCKED' | Group-Object Category | Sort-Object Name)
    if ($blockers.Count) {
        $lines.Add('')
        $lines.Add('**Blockers**: ' + (($blockers | ForEach-Object { "$(Escape-Text $_.Name): $($_.Count)" }) -join '; '))
    }
    $lines.Add('')
    $lines.Add("**Current restoration**: **$restorationStatus**; historical unsuccessful receipts: $(@($historicalFailures).Count). $(Link 'Cleanup receipts and history' $DetailsName 'cleanup-performed').")
    $lines.Add('')
    $lines.Add('**Recorded signoff reasons (unchanged)**')
    $reasons = @(Get-Field $State 'SignoffReasons' | Where-Object { $null -ne $_ })
    if ($reasons.Count) { foreach ($reason in $reasons) { $lines.Add("- $(Escape-Text $reason)") } }
    else { $lines.Add('None supplied.') }
    $lines.Add('')
    $lines.Add("**History**: $($attempts.Count) attempts; $(@($attempts | Where-Object Kind -eq 'Diagnostic').Count) diagnostic; $($corrections.Count) correction/invalidation events. $(Link 'Complete trace and history' $DetailsName). Diagnostic success does not replace Normal coverage.")
    $rejected=@(Get-Field $State 'RejectedArtifacts'|Where-Object {$null -ne $_})
    if($rejected.Count){$lines.Add("**Rejected outputs**: $($rejected.Count) explicitly closed reservations; rejection history remains in $(Link 'details' $DetailsName 'rejected-artifact-reservations').")}
    $lines.Add('')
    $lines.Add("Review the $(Link 'pre-flight trace' $DetailsName 'pre-flight'), $(Link 'structured results' $ResultsName) and $(Link 'integrity manifest' $ManifestName). Exact commands, raw observations and remaining artifacts are in the full traces, not repeated here.")
    $lines.Add('')
    $videoCoverage=Get-Field $State 'VideoCoverage'
    if($null -ne $videoCoverage){
        if ($Format -eq 'Html') {
            foreach ($flow in $videoCoverage.Flows) {
                foreach ($reference in @($flow.Evidence) + @($flow.MediaRanges)) {
                    if ($null -ne $reference) { Assert-LocalPath $reference.Path }
                }
            }
        }
        $lines.Add((ConvertTo-PtVideoCoverageReport $videoCoverage))
        if(@($videoCoverage.BlockerHistory).Count){
            $lines.Add("**Video blocker history**: $(@($videoCoverage.BlockerHistory).Count) recorded dispositions. $(Link 'Complete history' $DetailsName 'video-capture-blocker-history'). Produced coverage supersedes a blocker without erasing it.")
            $lines.Add('')
        }
    }
    $loadedStatistics = Get-Field $State 'ExecutionStatistics'
    $statistics = Get-Field $loadedStatistics 'Data'
    $statisticsReference = Get-Field $loadedStatistics 'Artifact'
    $legacyStatistics = @(Get-Field $State 'References' | Where-Object {
        (Get-Field $_ 'Kind') -eq 'Evidence' -and -not (Get-Field $_ 'ReferenceOnly') -and
        (Get-Field $_ 'Path') -match '(^|[\\/])(?:[a-f0-9]{32}-)?statistics\.(md|json)$'
    })
    if ($null -ne $statistics -or $legacyStatistics.Count) {
        $lines.Add('## Execution statistics')
        $lines.Add('')
        if ($null -eq $statistics) {
            $lines.Add('**Unavailable:** the supplied state contains statistics references but no loaded statistics data. Reload the run with the current recorder; this renderer does not read artifacts or infer missing counts.')
        } else {
            $coverage = Get-Field $statistics 'Coverage'
            $lines.Add("**Statistics coverage**: $(if ($coverage) { Escape-Text $coverage } else { 'unavailable' }). Agent workload counts tool requests; case metrics describe recorded execution, not script-internal function calls.")
            $lines.Add('')
            foreach ($segment in @(Get-Field $statistics 'ExecutionSegments' | Where-Object { $null -ne $_ })) {
                $lines.Add("- **Execution window**: $(Escape-Text (Get-Field $segment 'StartUtc')) to $(Escape-Text (Get-Field $segment 'EndUtc')) (end exclusive).")
            }
            $totals = Get-Field $statistics 'ModuleTotals'
            if ($null -eq $totals) { $totals = Get-Field $statistics 'Module' }
            $wall = Get-Field $totals 'ExecutionLifecycleWallSeconds'
            if ($null -eq $wall) { $wall = Get-Field $totals 'WallSeconds' }
            $lines.Add('')
            $lines.Add('| Module metric | Value |')
            $lines.Add('|---|---:|')
            $lines.Add("| Execution wall time (s) | $(Format-Statistic $wall) |")
            $lines.Add("| Agent tool requests | $(Format-Statistic (Get-Field $totals 'AgentToolRequests') -Count) |")
            $lines.Add("| Tool-response wait union (s) | $(Format-Statistic (Get-Field $totals 'ToolResponseWaitUnionSeconds')) |")
            if ($null -ne (Get-Field $totals 'ReportingSeconds')) {
                $lines.Add("| Reporting time (s; excluded from execution) | $(Format-Statistic (Get-Field $totals 'ReportingSeconds')) |")
            }

            $toolCalls = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
            foreach ($record in @(Get-Field $statistics 'AttributionRecords' | Where-Object { $null -ne $_ })) {
                $sessionId = Get-Field $record 'SessionId'
                $callId = Get-Field $record 'ToolCallId'
                $toolName = Get-Field $record 'ToolName'
                if ([string]::IsNullOrWhiteSpace($sessionId) -or [string]::IsNullOrWhiteSpace($callId) -or
                    [string]::IsNullOrWhiteSpace($toolName)) { throw 'Statistics attribution requires session ID, tool-call ID and tool name.' }
                $key = "$sessionId`0$callId"
                if ($toolCalls.ContainsKey($key) -and $toolCalls[$key] -cne $toolName) {
                    throw 'Statistics contains conflicting tool names for one request.'
                }
                $toolCalls[$key] = $toolName
            }
            $totalRequests = Get-Field $totals 'AgentToolRequests'
            if ($toolCalls.Count -and $null -ne $totalRequests -and $toolCalls.Count -ne $totalRequests) {
                throw 'Statistics tool attribution does not reconcile with the supplied request total.'
            }
            $lines.Add('')
            $lines.Add('**Agent workload**')
            $lines.Add('')
            $lines.Add('| Agent tool | Requests |')
            $lines.Add('|---|---:|')
            if ($toolCalls.Count) {
                foreach ($group in @($toolCalls.Values | Group-Object -CaseSensitive | Sort-Object @{Expression='Count';Descending=$true},Name)) {
                    $lines.Add("| $(Escape-Text $group.Name) | $(Format-Statistic $group.Count -Count) |")
                }
                $lines.Add("| **Total** | **$(Format-Statistic $toolCalls.Count -Count)** |")
            } else {
                $lines.Add('| Per-tool distribution unavailable | unavailable |')
            }
            $lines.Add('')
            $lines.Add('PowerShell requests are not a count of .ps1 launches. File/image reads, edits, searches and polling remain separate tool types; nested winapp/helper calls and loops are not counted.')

            $caseRows = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
            foreach ($row in @(Get-Field $statistics 'Cases' | Where-Object { $null -ne $_ })) {
                $id = Get-Field $row 'CaseId'
                if (-not $id) { $id = Get-Field $row 'Id' }
                if (-not $id -or $caseRows.ContainsKey($id) -or $id -cnotin $items.Id) {
                    throw 'Statistics case rows require unique IDs from the run inventory.'
                }
                $caseRows.Add($id,$row)
            }
            $lines.Add('')
            $lines.Add('**Case execution**')
            $lines.Add('')
            $lines.Add('| Case | Verdict | Normal / Diagnostic attempts | Driver time (s) | Span (s) | Driver errors |')
            $lines.Add('|---|---|---:|---:|---:|---:|')
            foreach ($item in $items) {
                $row = if ($caseRows.ContainsKey($item.Id)) { $caseRows[$item.Id] } else { $null }
                $span = Get-Field $row 'CaseSpanSeconds'
                if ($null -eq $span) { $span = Get-Field $row 'SpanSeconds' }
                $lines.Add("| $(Escape-Text $item.Id) | $(Escape-Text $item.Verdict) | $(Format-Statistic (Get-Field $row 'NormalAttempts') -Count) / $(Format-Statistic (Get-Field $row 'DiagnosticAttempts') -Count) | $(Format-Statistic (Get-Field $row 'RecordedDriverSeconds')) | $(Format-Statistic $span) | $(Format-Statistic (Get-Field $row 'FailedDriverSteps') -Count) |")
            }
            $lines.Add('')
            $lines.Add('Driver time covers outer recorded case steps, including waits; it is not CPU time. Spans include gaps, can overlap and must not be summed. Driver errors are execution history, not additional product failures. Missing or unexecuted metrics remain unavailable, not zero.')
            $nonCaseRows = @(Get-Field $statistics 'NonCaseRows' | Where-Object { $null -ne $_ })
            if ($nonCaseRows.Count) {
                $lines.Add('')
                $lines.Add('| Non-case attribution | Agent requests |')
                $lines.Add('|---|---:|')
                foreach ($row in $nonCaseRows) {
                    $lines.Add("| $(Escape-Text (Get-Field $row 'Phase')) | $(Format-Statistic (Get-Field $row 'AgentToolRequests') -Count) |")
                }
            }
            foreach ($limitation in @(Get-Field $statistics 'Limitations')) {
                if ($limitation) { $lines.Add("- **Limitation**: $(Escape-Text $limitation)") }
            }
            if ($statisticsReference) {
                $lines.Add('')
                $lines.Add((Link 'Machine-readable statistics and source attribution' $statisticsReference.Path))
            }
        }
        $lines.Add('')
    }
    $lines.Add('## Items')
    foreach ($item in $items) {
        $lines.Add('')
        $lines.Add("### $(Escape-Text $item.Id) - **$(Escape-Text $item.Verdict)**")
        $lines.Add('')
        $presentation = Get-ChecklistPresentation $item
        if ($null -ne $presentation) {
            $lines.Add("**$(Escape-Text $presentation.Title)**")
            if ($presentation.Context) {
                $lines.Add('')
                $lines.Add((Escape-Text $presentation.Context))
            }
        } else {
            $lines.Add((Escape-Text $item.Description))
        }
        $lines.Add('')
        $lines.Add("**Category**: $(Escape-Text $item.Category); **Admin**: $(Escape-Text $item.Admin); **Clarity**: $(Escape-Text $item.Clarity).")
        if (Get-Field $item 'Reason') { $lines.Add("**Reason**: $(Escape-Text $item.Reason)") }
        foreach ($issue in @(Get-Field $item 'Issues')) {
            if ($null -ne $issue) { $lines.Add("- **Coverage note**: $(Escape-Text $issue)") }
        }
        $itemAttempts = @($attempts | Where-Object ItemId -CEQ $item.Id)
        $itemCorrections = @($corrections | Where-Object ItemId -CEQ $item.Id)
        $lines.Add('')
        $lines.Add("$(Link 'Full trace and remaining evidence' $DetailsName "item-$($item.Id)") - $($itemAttempts.Count) attempts; $(@($itemAttempts | Where-Object Kind -eq 'Diagnostic').Count) diagnostic; $($itemCorrections.Count) correction/invalidation events.")
        foreach ($child in $item.Assertions) {
            $lines.Add('')
            $required = Get-Field $child 'Required'
            $legacy = if ($required -is [bool] -and -not $required) { '**Legacy metadata: Required=false.** ' } else { '' }
            $sequence = Get-Field $child 'Sequence'
            $observationSequence = Get-Field $child 'ObservationSequence'
            $origin = if ($sequence) { '<br>**Origin**: ' + (Link "Normal judgment $sequence" $DetailsName "item-$($item.Id)") }
                elseif ($observationSequence) { '<br>**Origin**: ' + (Link "Normal observation $observationSequence (awaiting review)" $DetailsName "item-$($item.Id)") }
                else { '' }
            $expected = if ($null -ne $presentation) { $presentation.Assertions[$child.Id] } else { $child.Description }
            $lines.Add("- **$(Escape-Text "$($item.Id)/$($child.Id)") - $(Escape-Text $child.Verdict)**. $legacy**Expected**: $(Escape-Text $expected)<br>**Actual / reason**: $(Escape-Text $child.Reason)<br>**Category**: $(Escape-Text $child.Category). $(Evidence-Links (Get-Field $child 'Evidence') (Get-Field $child 'MediaRanges'))$origin")
        }
        if (Get-Field $item 'Caveats') {
            $lines.Add('')
            $lines.Add("**Caveats**: $(Escape-Text $item.Caveats)")
        }
    }
    $lines.Add('')
    $lines.Add('## Cleanup performed')
    $lines.Add('')
    $lines.Add("**Current restoration**: **$restorationStatus**. Only receipts from the latest Normal Cleanup attempt are current.")
    if ($latestCleanup.Count) {
        $lines.Add("Latest Normal Cleanup: $(Escape-Text $latestCleanup[0].Name); completed: $(Escape-Text ([string]$latestCleanup[0].Complete)).")
    }
    if (-not $current.Count) { $lines.Add('No restoration receipt was recorded for that attempt (or no Normal Cleanup attempt exists). Earlier PASS receipts do not fill this gap.') }
    foreach ($receipt in $current) {
        $lines.Add("- **$(Escape-Text $receipt.Data.Verdict)**: $(Escape-Text $receipt.Data.Reason) $(Evidence-Links $receipt.Data.Evidence)")
    }
    $lines.Add('')
    $lines.Add("**Historical unsuccessful receipts**: $(@($historicalFailures).Count). These are history, not a claim that current restoration failed. $(Link 'All cleanup attempts and receipts' $DetailsName 'cleanup-performed').")
    $lines.Add('Current PASS covers only the comparisons stated in its receipts; no broader state equality is inferred. The supplied signoff and reasons above remain unchanged.')
    $lines.Add('')
    $lines.Add('## Retrospective')
    $lines.Add('')
    $completion = Get-Field $State 'Completion'
    if (Get-Field $completion 'NoFriction') {
        $lines.Add("Everything was smooth $([char]0x2014) no friction encountered.")
    } else {
        $rows = @(Get-Field $completion 'Retrospective' | Where-Object { $null -ne $_ })
        if (-not $rows.Count) { $lines.Add('**NOT-OBSERVED**: no retrospective was supplied.') }
        foreach ($row in $rows) {
            $lines.Add("- **$(Escape-Text $row.Source) / $(Escape-Text $row.Severity)** - $(Escape-Text $row.Friction)<br>**Cost**: $(Escape-Text $row.Cost)<br>**Suggested fix**: $(Escape-Text $row.SuggestedFix)")
        }
    }
    $lines.Add('')
    $lines.Add("$(Link 'Full retrospective' $DetailsName 'retrospective'). Both this review and the exhaustive details are integrity-covered exports; this renderer does not validate files or change recorded judgments.")
    $lines.Add('')
    $markdown = $lines -join "`n"
    if ($Format -eq 'Markdown') { return $markdown }

    function Encode-Html([AllowNull()][string]$Text) { [Net.WebUtility]::HtmlEncode($Text) }
    function Fragment([string]$Text) {
        if (-not $Text) { return '' }
        # Only our generated, escaped Markdown is converted, never raw recorded text.
        (ConvertFrom-Markdown -InputObject $Text -ErrorAction Stop).Html
    }
    function Badge([string]$Verdict) {
        $class = switch ($Verdict) { 'PASS' {'pass'} 'FAIL' {'fail'} 'BLOCKED' {'blocked'} 'SKIPPED' {'skipped'} default {'other'} }
        "<span class=`"badge $class`">$(Encode-Html $Verdict)</span>"
    }
    function Anchor([string]$Prefix, [string]$Id) {
        # UTF-8 hex is injective and safe as both an HTML ID and URL fragment.
        $Prefix + ([BitConverter]::ToString([Text.Encoding]::UTF8.GetBytes($Id)).Replace('-','').ToLowerInvariant())
    }
    $sections = @{}
    $headings = [regex]::Matches($markdown, '(?m)^## ([^\r\n]+)\r?$')
    for ($i = 0; $i -lt $headings.Count; $i++) {
        $start = $headings[$i].Index + $headings[$i].Length
        $end = if ($i + 1 -lt $headings.Count) { $headings[$i + 1].Index } else { $markdown.Length }
        $sections[$headings[$i].Groups[1].Value] = $markdown.Substring($start, $end - $start).Trim()
    }
    $html = [Collections.Generic.List[string]]::new()
    $html.Add(@'
<!doctype html>
<html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="referrer" content="no-referrer">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'none'; base-uri 'none'; form-action 'none'">
'@)
    $html.Add("<title>$(Encode-Html $metadata.Module) - Verification report</title>")
    $html.Add(@'
<style>
:root { font-family:"Segoe UI",Arial,sans-serif; color:#203047; background:#f3f6fa; --line:#d7e1ed; --muted:#596c83; --blue:#005eb8; }
* { box-sizing:border-box; } body { margin:0; } [hidden] { display:none!important; }
a { color:var(--blue); text-underline-offset:3px; } button,input,select { font:inherit; }
button,summary { cursor:pointer; } :focus-visible { outline:3px solid #0074d9; outline-offset:3px; }
h1,h2,h3,p { margin:0; } h1 { font-size:clamp(32px,4vw,52px); line-height:1.15; letter-spacing:-.035em; }
h2 { font-size:28px; margin-bottom:16px; } h3 { font-size:19px; } p { line-height:1.5; }
code { font-family:Consolas,monospace; overflow-wrap:anywhere; font-size:.9em; }
.topbar { background:#0e233e; color:white; padding:14px 24px; font-size:14px; }
main { max-width:1280px; margin:auto; padding:30px; } section { margin-bottom:30px; scroll-margin-top:75px; }
.lead { margin:12px 0 20px; color:var(--muted); overflow-wrap:anywhere; }
.metrics { display:grid; grid-template-columns:repeat(4,1fr); gap:14px; margin:20px 0; }
.metric,.decision,.panel,details.case { background:white; border:1px solid var(--line); border-radius:12px; }
.metric { padding:16px 20px; border-top:3px solid #7890aa; } .metric strong { display:block; font-size:36px; }
.metric span,.muted { color:var(--muted); } .decision { padding:20px; border-left:5px solid var(--blue); }
.decision h2 { margin-bottom:10px; font-size:24px; } .decision li { margin-top:7px; overflow-wrap:anywhere; }
.badge { display:inline-block; border:1px solid; border-radius:5px; padding:4px 8px; font-size:12px; font-weight:700; white-space:nowrap; }
.pass { color:#146c4c; background:#eaf7ef; border-color:#b8ddc8; }
.fail { color:#a32637; background:#fcebf0; border-color:#e8b6c1; }
.blocked { color:#82540b; background:#fff3d8; border-color:#e5ca8a; }
.skipped { color:#4a5a70; background:#edf2f7; border-color:#c5d2e0; }
.other { color:#536179; background:#edf2f7; border-color:#ccd7e4; }
.warning { padding:14px; margin:12px 0; border-left:4px solid #b87b19; background:#fff3d8; }
nav { position:sticky; top:0; z-index:1; display:flex; flex-wrap:wrap; gap:12px 24px; padding:15px 0; margin:20px 0 30px; background:#f3f6fa; border-bottom:1px solid var(--line); }
nav a { text-decoration:none; font-weight:600; } .panel { padding:20px; overflow-wrap:anywhere; }
.table-wrap { overflow:auto; border:1px solid var(--line); border-radius:10px; background:white; }
table { width:100%; border-collapse:collapse; } th { background:#eaf0f7; text-align:left; }
th,td { padding:12px 14px; border-bottom:1px solid var(--line); vertical-align:top; line-height:1.45; font-size:14px; }
td { overflow-wrap:anywhere; } .coverage th:first-child { width:42%; } .coverage small { display:block; color:var(--muted); margin-top:5px; }
.controls { display:flex; flex-wrap:wrap; gap:12px; align-items:center; margin:16px 0; }
.controls input,.controls select,.controls button { border:1px solid #aebfd3; border-radius:6px; padding:8px 10px; background:white; color:#203047; }
.controls input { min-width:180px; flex:1; } .controls label { font-size:14px; }
#filter-status { color:var(--muted); margin:12px 0; } details.case { margin:12px 0; scroll-margin-top:80px; }
details.case>summary { display:flex; align-items:center; flex-wrap:wrap; gap:12px; padding:18px; list-style:none; }
details.case>summary::before { content:"+"; font-size:22px; color:var(--blue); } details.case[open]>summary::before { content:"-"; }
.case-title { flex:1; min-width:180px; font-weight:650; } .case-count { color:var(--muted); font-size:13px; }
.case-body { padding:20px; border-top:1px solid var(--line); } .case-body>p { margin:10px 0; }
.claim { white-space:pre-wrap; padding:14px; background:#f4f7fb; border-radius:8px; font-size:14px; overflow-wrap:anywhere; }
.assertion { border-top:1px solid var(--line); margin-top:18px; padding-top:18px; scroll-margin-top:80px; }
.assertion header { display:flex; align-items:center; flex-wrap:wrap; gap:12px; margin-bottom:12px; }
.assertion dl { display:grid; grid-template-columns:110px minmax(0,1fr); gap:8px 14px; font-size:14px; line-height:1.5; }
dt { color:var(--muted); font-weight:600; } dd { margin:0; white-space:pre-wrap; overflow-wrap:anywhere; }
.evidence { font-size:14px; line-height:1.6; overflow-wrap:anywhere; } .evidence p { margin:8px 0; }
.origin { color:var(--muted); font-size:12px; margin-top:10px; } .supplement { margin-bottom:18px; }
.supplement>summary { font-size:20px; font-weight:650; padding:16px 0; }
.panel p,.panel ul { margin-bottom:12px; } .panel table { margin:14px 0; }
footer { padding-top:20px; border-top:1px solid var(--line); color:var(--muted); font-size:13px; }
@media(max-width:760px) {
main { padding:22px 16px; } .metrics { grid-template-columns:repeat(2,1fr); } .metric { padding:14px; }
.metric strong { font-size:30px; } nav { position:static; } .coverage { min-width:600px; }
.assertion dl { grid-template-columns:1fr; } .case-body { padding:16px; } .panel { overflow:auto; }
}
@media print {
nav,.controls,#filter-status { display:none!important; } body { background:white; } main { max-width:none; padding:0; }
.assertion { break-inside:avoid; } details.case,.supplement { overflow:visible; }
}
</style></head><body>
<header class="topbar">PowerToys / Verification report</header><main>
<section id="overview">
'@)
    $html.Add("<h1>$(Encode-Html $metadata.Module)</h1><p class=`"lead`">Scenario $(Encode-Html $metadata.Scenario) &middot; $(Encode-Html $metadata.Bits)</p>")
    if ($created) { $html.Add("<p class=`"muted`">Recorded at $(Encode-Html $created)</p>") }
    if ($metadata.Scenario -eq 'InfrastructureAcceptance') {
        $html.Add('<p class="warning"><strong>SYNTHETIC INFRASTRUCTURE ACCEPTANCE ONLY. Not a product signoff.</strong></p>')
    }
    if (-not (Get-Field $State 'Completion')) { $html.Add('<p class="warning">Partial run: execution or closeout is unfinished.</p>') }
    $children = @($items | ForEach-Object Assertions)
    $html.Add('<div class="metrics" aria-label="Checklist item totals">')
    foreach ($verdict in 'PASS','FAIL','BLOCKED','SKIPPED') {
        $count = @($items | Where-Object Verdict -eq $verdict).Count
        $html.Add("<div class=`"metric`"><strong data-count=`"$verdict`">$count</strong><span>checklist items $(Encode-Html $verdict)</span></div>")
    }
    $childSummary = @(
        foreach ($verdict in 'PASS','FAIL','BLOCKED','SKIPPED','NOT-OBSERVED') {
            $childCount = @($children | Where-Object Verdict -eq $verdict).Count
            if ($childCount -or $verdict -in 'PASS','FAIL') { "$childCount $($verdict.ToLowerInvariant())" }
        }
    ) -join ', '
    $html.Add('</div><div class="decision">')
    $html.Add("<h2>Sign-off: $(Encode-Html $State.Signoff)</h2><p>$($items.Count) checklist items &middot; $($children.Count) assertions ($(Encode-Html $childSummary)) &middot; Current restoration: $(Badge $restorationStatus)</p>")
    $html.Add("<p>Failing items: product $product; checklist $checklist; other $other.</p>")
    if ($reasons.Count) {
        $html.Add('<ul aria-label="Recorded signoff reasons">')
        foreach ($reason in $reasons) { $html.Add("<li>$(Encode-Html $reason)</li>") }
        $html.Add('</ul>')
    } else { $html.Add('<p>No sign-off reasons supplied.</p>') }
    $html.Add('<p><a href="#coverage">Review coverage</a> &middot; <a href="#assertions" data-show-attention>Inspect failures and gaps</a></p></div></section>')
    $html.Add('<nav aria-label="Report sections"><a href="#overview">Overview</a><a href="#coverage">Coverage</a><a href="#assertions">Assertions</a><a href="#restoration">Restoration</a><a href="#run-details">Run details</a></nav>')
    $html.Add('<section id="coverage"><h2>Coverage</h2><div class="table-wrap"><table class="coverage"><thead><tr><th scope="col">Checklist item</th><th scope="col">Verdict</th><th scope="col">Assertions passed</th><th scope="col">Category</th></tr></thead><tbody>')
    foreach ($item in $items) {
        $presentation = Get-ChecklistPresentation $item
        $title = if ($presentation) { $presentation.Title } else { $item.Description }
        $anchor = Anchor 'case-' $item.Id
        $count = @($item.Assertions | Where-Object Verdict -eq 'PASS').Count
        $html.Add("<tr><td><a href=`"#$anchor`">$(Encode-Html $title)</a><small>$(Encode-Html $item.Id)</small></td><td>$(Badge $item.Verdict)</td><td>$count / $(@($item.Assertions).Count)</td><td>$(Encode-Html $item.Category)</td></tr>")
    }
    $html.Add('</tbody></table></div></section><section id="assertions"><h2>Assertions</h2>')
    $html.Add(@'
<div class="controls" hidden>
<label for="search">Search</label><input id="search" type="search" placeholder="Item, assertion or observation">
<label for="verdict">Verdict</label><select id="verdict"><option value="all">All</option><option value="attention">Failures and gaps</option><option>PASS</option><option>FAIL</option><option>BLOCKED</option><option>SKIPPED</option><option>NOT-OBSERVED</option></select>
<button type="button" id="expand-all">Expand visible</button><button type="button" id="collapse-all">Collapse all</button>
</div><p id="filter-status" role="status" hidden></p>
'@)
    foreach ($item in $items) {
        $presentation = Get-ChecklistPresentation $item
        $title = if ($presentation) { $presentation.Title } else { $item.Description }
        $description = if ($presentation) { $presentation.Context } else { $item.Description }
        $anchor = Anchor 'case-' $item.Id
        $statuses = (@($item.Verdict) + @($item.Assertions | ForEach-Object Verdict) | Select-Object -Unique) -join ' '
        $html.Add("<details class=`"case`" id=`"$anchor`" data-statuses=`"$(Encode-Html $statuses)`" data-item-id=`"$(Encode-Html $item.Id)`"><summary>$(Badge $item.Verdict)<span class=`"case-title`">$(Encode-Html $title)</span><span class=`"case-count`">$(@($item.Assertions | Where-Object Verdict -eq 'PASS').Count) / $(@($item.Assertions).Count) passed</span></summary><div class=`"case-body`">")
        if ($description) { $html.Add("<div class=`"claim`">$(Encode-Html $description)</div>") }
        $html.Add("<p><strong>$(Encode-Html $item.Id)</strong> &middot; Category: $(Encode-Html $item.Category); Admin: $(Encode-Html $item.Admin); Clarity: $(Encode-Html $item.Clarity)</p>")
        if (Get-Field $item 'Reason') { $html.Add("<p>$(Encode-Html $item.Reason)</p>") }
        foreach ($issue in @(Get-Field $item 'Issues')) { if ($issue) { $html.Add("<p>Coverage note: $(Encode-Html $issue)</p>") } }
        $html.Add((Fragment (Link 'Full trace and all evidence' $DetailsName "item-$($item.Id)")))
        foreach ($child in $item.Assertions) {
            $childAnchor = Anchor 'assertion-' "$($item.Id)/$($child.Id)"
            $expected = if ($presentation) { $presentation.Assertions[$child.Id] } else { $child.Description }
            $html.Add("<article class=`"assertion`" id=`"$childAnchor`" data-assertion-id=`"$(Encode-Html $child.Id)`" data-verdict=`"$(Encode-Html $child.Verdict)`"><header>$(Badge $child.Verdict)<a href=`"#$childAnchor`"><code>$(Encode-Html $child.Id)</code></a></header>")
            $html.Add("<dl><dt>Expected</dt><dd class=`"expected`">$(Encode-Html $expected)</dd><dt>Actual / reason</dt><dd class=`"actual`">$(Encode-Html $child.Reason)</dd><dt>Category</dt><dd>$(Encode-Html $child.Category)</dd></dl>")
            if ((Get-Field $child 'Required') -ceq $false) { $html.Add('<p>Legacy metadata: Required=false.</p>') }
            $html.Add('<div class="evidence">' + (Fragment (Evidence-Links (Get-Field $child 'Evidence') (Get-Field $child 'MediaRanges'))) + '</div>')
            $sequence = Get-Field $child 'Sequence'
            $observed = Get-Field $child 'ObservationSequence'
            if ($sequence) { $html.Add("<p class=`"origin`">Normal judgment $(Encode-Html $sequence); see the item trace for its original attempt.</p>") }
            elseif ($observed) { $html.Add("<p class=`"origin`">Normal observation $(Encode-Html $observed) (awaiting review).</p>") }
            $html.Add('</article>')
        }
        if (Get-Field $item 'Caveats') { $html.Add("<p>Caveats: $(Encode-Html $item.Caveats)</p>") }
        $html.Add('</div></details>')
    }
    $html.Add('</section>')
    if ($sections.ContainsKey('PR video coverage')) {
        $html.Add('<section id="video-coverage"><h2>PR video coverage</h2><div class="panel">' + (Fragment $sections['PR video coverage']) + '</div></section>')
    }
    $html.Add('<section id="restoration"><h2>Restoration</h2><div class="panel">' + (Fragment $sections['Cleanup performed']) + '</div></section>')
    $html.Add('<section id="run-details"><h2>Run details</h2>')
    foreach ($section in @(
        @{ Key='Summary'; Title='Run context and history'; Id='run-context' },
        @{ Key='Execution statistics'; Title='Execution statistics'; Id='statistics' },
        @{ Key='Retrospective'; Title='Retrospective'; Id='retrospective' }
    )) {
        $body = if ($sections.ContainsKey($section.Key)) { Fragment $sections[$section.Key] } else { '<p>Unavailable in the supplied state; no counts were inferred.</p>' }
        $html.Add("<details class=`"supplement`" id=`"$($section.Id)`"><summary>$($section.Title)</summary><div class=`"panel`">$body</div></details>")
    }
    $html.Add('</section><footer>' + (Fragment ((Link 'Full execution trace' $DetailsName) + ' | ' + (Link 'Structured results' $ResultsName) + ' | ' + (Link 'Integrity manifest' $ManifestName))) + '</footer></main>')
    $html.Add(@'
<script>
(() => {
  "use strict";
  const cases = [...document.querySelectorAll("details.case")];
  const search = document.getElementById("search");
  const verdict = document.getElementById("verdict");
  const status = document.getElementById("filter-status");
  const text = new Map(cases.map(item => [item, item.textContent.toLowerCase()]));
  document.querySelector(".controls").hidden = false;
  status.hidden = false;
  function filter() {
    const query = search.value.trim().toLowerCase();
    let visible = 0;
    cases.forEach(item => {
      const statuses = item.dataset.statuses.split(" ");
      const match = verdict.value === "all" || (verdict.value === "attention"
        ? statuses.some(value => value !== "PASS") : statuses.includes(verdict.value));
      item.hidden = !match || !text.get(item).includes(query);
      if (!item.hidden) visible++;
    });
    status.textContent = `${visible} of ${cases.length} checklist items shown. Filters match item and child verdicts; each expanded item retains all its assertions.`;
  }
  function reveal() {
    let id;
    try { id = decodeURIComponent(location.hash.slice(1)); } catch { return; }
    const target = document.getElementById(id);
    if (!target) return;
    const item = target.closest("details.case");
    if (item) { search.value = ""; verdict.value = "all"; filter(); item.open = true; }
    if (target.matches("details")) target.open = true;
    target.scrollIntoView({block:"start"});
  }
  search.addEventListener("input", filter);
  verdict.addEventListener("change", filter);
  document.getElementById("expand-all").addEventListener("click", () => cases.forEach(item => { if (!item.hidden) item.open = true; }));
  document.getElementById("collapse-all").addEventListener("click", () => cases.forEach(item => { item.open = false; }));
  document.querySelector("[data-show-attention]").addEventListener("click", () => { search.value = ""; verdict.value = "attention"; filter(); });
  document.addEventListener("click", event => {
    const link = event.target.closest("a[href^='#']");
    if (link && link.hash === location.hash) reveal();
  });
  window.addEventListener("hashchange", reveal);
  let printState;
  window.addEventListener("beforeprint", () => {
    printState = [...document.querySelectorAll("details")].map(item => ({item, open:item.open, hidden:item.hidden}));
    printState.forEach(({item}) => { item.open = true; item.hidden = false; });
  });
  window.addEventListener("afterprint", () => {
    if (printState) printState.forEach(({item,open,hidden}) => { item.open = open; item.hidden = hidden; });
  });
  filter();
  if (location.hash) reveal();
})();
</script></body></html>
'@)
    return $html -join "`n"
}

function ConvertTo-PtVerificationHtml {
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)]$State,
        [Parameter(Mandatory)][string]$DetailsName,
        [Parameter(Mandatory)][string]$ResultsName,
        [Parameter(Mandatory)][string]$ManifestName
    )
    ConvertTo-PtVerificationSummary @PSBoundParameters -Format Html
}
