#requires -Version 7.2
param([string]$Workspace=(Join-Path $env:TEMP "pt-inventory-$([guid]::NewGuid().ToString('N'))"))
$ErrorActionPreference='Stop'
. "$PSScriptRoot\..\pt-verification-report.ps1"
$skill=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
[IO.Directory]::CreateDirectory($Workspace)|Out-Null
$results=@()
function Require([bool]$Value,[string]$Message){if(-not $Value){throw $Message}}
function Reject([scriptblock]$Body,[string]$Pattern){
    try{& $Body|Out-Null}catch{if($_.Exception.Message -notmatch $Pattern){throw};return}
    throw "Expected rejection: $Pattern"
}
$expectedInventories=[ordered]@{
    'awake'=@(15,43)
    'always-on-top'=@(16,56)
    'advanced-paste'=@(29,32); 'color-picker'=@(13,20); 'crop-and-lock'=@(9,10)
    'environment-variables'=@(3,8); 'file-locksmith'=@(10,10); 'image-resizer'=@(12,18)
    'keyboard-manager'=@(24,123)
    'fancyzones'=@(31,138)
    'text-extractor'=@(15,41)
    'registry-preview'=@(13,28)
    'hosts-file-editor'=@(18,45)
    'new-plus'=@(9,9); 'peek'=@(18,18); 'power-display'=@(34,137); 'power-rename'=@(16,17); 'settings'=@(25,50)
    'shortcut-guide'=@(17,90); 'workspaces'=@(34,65); 'zoomit'=@(36,36); 'quick-accent'=@(18,56)
}
$checklists=@(Get-ChildItem "$skill\references\release-checklist" -Filter '*.md' |
    Where-Object Name -NE 'index.md' | ForEach-Object BaseName)
Require (@(Compare-Object @($expectedInventories.Keys) $checklists).Count -eq 0) 'A supplied checklist lacks reviewed inventory coverage'
foreach($name in $expectedInventories.Keys){
    $source="$skill\references\release-checklist\$name.md"
    $inventory=Import-PtAssertionInventory -ChecklistPath $source
    $again=Import-PtAssertionInventory -ChecklistPath $source
    Require ((ConvertTo-Json $inventory -Depth 20 -Compress) -ceq (ConvertTo-Json $again -Depth 20 -Compress)) 'Inventory is nondeterministic'
    $expected=$expectedInventories[$name]
    Require ($inventory.Items.Count -eq $expected[0] -and @($inventory.Items.Assertions).Count -eq $expected[1]) "Inventory count mismatch for ${name}: got $($inventory.Items.Count)/$(@($inventory.Items.Assertions).Count)"
    $text=[IO.File]::ReadAllText($source).Replace("`r`n","`n")
    Require ($text -match '(?s)## Legend.*## Fixtures & conventions.*## [^\n]+ \(\d+ items\).*### ') "Functional layout missing: $name"
    Require ($text -notmatch '(?m)^## (Scope and provenance|Provenance and applicability|Original baseline|PR disposition|Coverage accounting|Scenario IDs and assertion coverage)' -and
        $text -notmatch '(?m)^### .*PR-derived|^\s+\*\*(Covers|Arrange|Act|Assert|Restore):\*\*') "Checklist mixes operating/history sections: $name"
    foreach($item in $inventory.Items){
        Require ($item.Description -match ('\A- \[ \] \*\*[^\r\n]+\*\* \[ID: '+[regex]::Escape($item.Id)+'\] \[ADMIN: ')) "Explicit case header missing: $name/$($item.Id)"
    }
    $crlfCopy=Join-Path $Workspace "$name-crlf.md"
    [IO.File]::WriteAllText($crlfCopy,$text.Replace("`n","`r`n"))
    Require ((Import-PtAssertionInventory -ChecklistPath $crlfCopy).SourceSha256 -ceq $inventory.SourceSha256) 'Line endings changed source identity'
    $results+=@(@{Module=$name;Scenarios=$expected[0];Assertions=$expected[1];Status='PASS'})
}
$aot=Import-PtAssertionInventory -ChecklistPath "$skill\references\release-checklist\always-on-top.md"
$aotDefaults=@($aot.Items|Where-Object Id -CEQ 'AOT-DEFAULTS')
Require ($aotDefaults.Count -eq 1 -and $aotDefaults[0].Assertions.Count -eq 1 -and
    $aotDefaults[0].Assertions[0].Id -ceq 'AOT-DEFAULTS.existing') 'Always On Top must retain persistence without the retired fresh-default assertion'
Require (@($aot.Items|Where-Object Id -CEQ 'AOT-TELEMETRY').Count -eq 0 -and
    @($aot.Items|Where-Object Id -CEQ 'AOT-CMDPAL').Count -eq 0) 'Always On Top must exclude retired telemetry/CmdPal items'
$sg=Import-PtAssertionInventory -ChecklistPath "$skill\references\release-checklist\shortcut-guide.md"
Require (@($sg.Items|Where-Object Id -CEQ 'SG-COMMAND-PALETTE').Count -eq 0 -and
    @($sg.Items|Where-Object Id -CEQ 'L46').Count -eq 0) 'Shortcut Guide must exclude retired CmdPal/L46 items'
foreach($name in $expectedInventories.Keys){
    $checklistText=[IO.File]::ReadAllText("$skill\references\release-checklist\$name.md")
    Require ($checklistText -notmatch '(?i)command palette|cmdpal|powertoys extension') "Retired Command Palette integration remains in checklist: $name"
    Require ($checklistText -notmatch '\[ADMIN: COND\]') "Retired [ADMIN: COND] tag remains in checklist: $name"
    Require ($checklistText -notmatch '(?i)\bCJK\b') "Retired CJK startup check remains in checklist: $name"
    Require ($checklistText -notmatch '\[(ID: )?(HFE-FIRST-RUN|RP-FIRST-RUN|EV-CLEAN-INSTALL|CAL-CLEAN-DEFAULT|WS06)\]') "Retired clean-install check remains in checklist: $name"
    Require ($checklistText -notmatch '\[ID: ((AOT|EV|HFE|KM|RP|TE)-TELEMETRY|AWAKE-DIAGNOSTICS)\]') "Retired telemetry scenario remains in checklist: $name"
    Require ($checklistText -notmatch '\[ID: (EV|HFE|RP)-LOCALIZATION\]') "Retired localization scenario remains in checklist: $name"
    Require ($checklistText -notmatch '\[ID: EV-UTF8-STARTUP(-ADMIN)?\]') "Retired UTF-8 startup scenario remains in checklist: $name"
}
$condSource=Join-Path $Workspace 'retired-cond-source.md'
Write-PtReportText $condSource "- [ ] **Retired conditional case** [ID: cond-case] [ADMIN: COND]`n  Should be rejected.`n"
Reject {Import-PtAssertionInventory -ChecklistPath $condSource} 'Missing admin metadata'
$dupScenario=Join-Path $Workspace 'dup-scenario.md'
Write-PtReportText $dupScenario "- [ ] **First** [ID: S1] [ADMIN: NO]`n  One.`n`n- [ ] **Second** [ID: S1] [ADMIN: NO]`n  Two.`n"
Reject {Import-PtAssertionInventory -ChecklistPath $dupScenario} 'unique IDs'
$dupChild=Join-Path $Workspace 'dup-child.md'
Write-PtReportText $dupChild "- [ ] **First** [ID: S1] [ADMIN: NO]`n  Setup.`n  - **A1**: First.`n  - **A1**: Duplicate.`n"
Reject {Import-PtAssertionInventory -ChecklistPath $dupChild} 'globally unique'
$emptyBody=Join-Path $Workspace 'empty-body.md'
Write-PtReportText $emptyBody "- [ ] **Empty** [ID: S1] [ADMIN: NO]`n"
Reject {Import-PtAssertionInventory -ChecklistPath $emptyBody} 'nonempty descriptions'
$results+=@(@{Name='Single-source Markdown checklist schema, uniqueness, and retirement contracts';Status='PASS'})

$mergeCases=@(
    @{Module='workspaces';Case='WS17';Children=@('WS17.remove-app','WS18.add-back')},
    @{Module='image-resizer';Case='IR-FIT-MODES';Children=@('IR-FILL.behavior','IR-FIT.behavior','IR-STRETCH.behavior')},
    @{Module='image-resizer';Case='IR-UNITS';Children=@('IR-CENTIMETERS.behavior','IR-INCHES.behavior','IR-PERCENT.behavior','IR-PIXELS.behavior')},
    @{Module='power-rename';Case='PR-REGEX';Children=@('PR-REGEX-MATCH.behavior','PR-REGEX-BACKREFERENCE.behavior')},
    @{Module='settings';Case='SET-DASHBOARD-SORT';Children=@('SET-DASHBOARD-SORT.behavior','SET-QUICK-ACCESS-SORT.behavior')},
    @{Module='settings';Case='SET-WHATS-NEW-ENTRY';Children=@('SET-WHATS-NEW-ENTRY.behavior','SET-SECONDARY-LIFETIME.behavior')},
    @{Module='quick-accent';Case='QA-ARROWS';Children=@('QA-ARROWS-LEFT','QA-ARROWS-RIGHT','QA-SPACE-FORWARD','QA-SPACE-BACKWARD')},
    @{Module='quick-accent';Case='QA-DESCRIPTIONS';Children=@('QA-DESCRIPTIONS-OFF','QA-DESCRIPTIONS-ON','QA-OVERFLOW-OFF','QA-OVERFLOW-ON')}
)
foreach($case in $mergeCases){
    $inventory=Import-PtAssertionInventory -ChecklistPath "$skill\references\release-checklist\$($case.Module).md"
    $item=@($inventory.Items|Where-Object Id -CEQ $case.Case)
    Require ($item.Count -eq 1 -and @(Compare-Object $case.Children @($item[0].Assertions.Id)).Count -eq 0) "Merged case lost an independent observation: $($case.Case)"
}
$fancyzones=Import-PtAssertionInventory -ChecklistPath "$skill\references\release-checklist\fancyzones.md"
foreach($mapping in @(
    @{Id='FZ-CREATE';Previous=@('FZ-CREATE','FZ-CANVAS','FZ-GRID','FZ-COMMIT');Children=14},
    @{Id='FZ-DRAG';Previous=@('FZ-DRAG','FZ-DRAG-DISPLAY');Children=7},
    @{Id='FZ-HISTORY';Previous=@('FZ-HISTORY','FZ-UNSNAP');Children=8},
    @{Id='FZ-WHEEL';Previous=@('FZ-WHEEL','FZ-INDICATOR');Children=11}
)){
    $item=@($fancyzones.Items|Where-Object Id -CEQ $mapping.Id)[0]
    Require ($item.Assertions.Count -eq $mapping.Children) "Incomplete FancyZones merge: $($mapping.Id)"
    foreach($child in $item.Assertions){
        Require ($child.Id.Split('.')[0] -cin $mapping.Previous) "Wrong assertion membership: $($child.Id)"
    }
}
$mmIds=@('FZ-MM-LAYOUTS','FZ-MM-NAVIGATION','FZ-ROTATION')
$mmItems=@($fancyzones.Items|Where-Object {$_.Id -cin $mmIds})
Require ($mmItems.Count -eq 3 -and @($mmItems.Assertions).Count -eq 10) 'FancyZones multi-monitor consolidation expected 3 scenarios / 10 assertions'
$settings=Import-PtAssertionInventory -ChecklistPath "$skill\references\release-checklist\settings.md"
$localization=@($settings.Items|Where-Object Id -CEQ 'SET-LOCALIZATION')
Require (@($settings.Items|Where-Object Id -CEQ 'SET-RESTART-MEDIUM').Count -eq 0 -and $localization.Count -eq 1 -and
    @($localization[0].Assertions|Where-Object Id -CEQ 'SET-RESTART-MEDIUM.behavior').Count -eq 1 -and
    @($localization[0].Assertions|Where-Object Id -CEQ 'SET-LOCALIZATION.behavior').Count -eq 1) 'Language workflow lost its independent restart or localization observation'
$results+=@(@{Name='Merged workflows preserve independent inline assertions';Status='PASS'})

$fixture=ConvertFrom-PtReportJson ([IO.File]::ReadAllText("$skill\scripts\tests\fixtures\color-picker-cielab-fixture.json"))
$linear=@(foreach($component in $fixture.Rgb){
    $v=$component/255.0
    if($v -le 0.04045){$v/12.92}else{[Math]::Pow(($v+0.055)/1.055,2.4)}
})
# Independent sRGB -> XYZ D65 -> Lab reference, not the product's conversion output.
$x=(0.4124564*$linear[0]+0.3575761*$linear[1]+0.1804375*$linear[2])/0.95047
$y=0.2126729*$linear[0]+0.7151522*$linear[1]+0.0721750*$linear[2]
function F([double]$Value){if($Value -gt [Math]::Pow(6.0/29,3)){[Math]::Pow($Value,1.0/3)}else{$Value/(3*[Math]::Pow(6.0/29,2))+4.0/29}}
$a=500*((F $x)-(F $y))
Require ($a -ge $fixture.ExpectedARange[0] -and $a -le $fixture.ExpectedARange[1] -and $a -gt -0.5 -and $a -lt 0) 'CP16 fixture does not reach negative-fraction rounding-to-zero'
Require ([Math]::Round($a) -eq 0 -and $fixture.ExpectedIntegerA -ceq '0' -and $fixture.RejectedIntegerA -ceq '-0') 'CP16 oracle lost signed-zero distinction'
$results+=@(@{Name='Independent CP16 negative-zero fixture';ActualA=$a;Status='PASS'})
Write-PtReportText "$Workspace\results.json" (ConvertTo-Json $results -Depth 10)
"PASS: checklist assertion coverage and independent CP16 oracle. $Workspace"
