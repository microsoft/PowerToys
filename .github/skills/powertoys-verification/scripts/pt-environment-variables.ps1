#requires -Version 7.2
# Copyright (c) Microsoft Corporation.
# Licensed under the MIT license. See LICENSE in the project root.

<#
.SYNOPSIS
Environment Variables private recovery journal, row/draft adapters and private UI observations.
.NOTES
Call live functions inside an outer recorded step. Trees and text stay private; publish only
Compare-PtEnvUiValue receipts. No product verdict, retry of a write, registry change or
implicit product restart. Resolve targets afresh with the common window identity APIs.
#>
foreach ($dependency in 'pt-file-io','pt-verification-report','pt-ui-observation','pt-session-safety','pt-foreground-guard') {
    . "$PSScriptRoot\$dependency.ps1"
}

#region Private recovery journal and state preservation
function Get-PtEnvResourceState {
    param([Parameter(Mandatory)]$Resource)

    if ($Resource.Type -eq 'File') {
        try {
            $bytes = Read-PtSharedFileBytes -Path $Resource.Path
            return @{ Exists = $true; Bytes = [Convert]::ToBase64String($bytes) }
        }
        catch [IO.FileNotFoundException] { return @{ Exists = $false } }
        catch [IO.DirectoryNotFoundException] { return @{ Exists = $false } }
    }

    if ($Resource.Type -ne 'UserVariable') { throw 'Unsupported resource type.' }
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($Resource.SubKey, $false)
    if ($null -eq $key) { throw 'The tracked registry key no longer exists.' }
    try {
        if ($key.GetValueNames() -notcontains $Resource.Name) { return @{ Exists = $false } }
        $kind = $key.GetValueKind($Resource.Name)
        if ($kind -notin @([Microsoft.Win32.RegistryValueKind]::String, [Microsoft.Win32.RegistryValueKind]::ExpandString)) {
            throw 'Only String and ExpandString environment values can be preserved.'
        }
        return @{
            Exists = $true
            Kind = $kind.ToString()
            Value = $key.GetValue($Resource.Name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        }
    }
    finally { $key.Dispose() }
}

function Get-PtEnvStateFingerprint {
    param([Parameter(Mandatory)]$State)
    $canonical = [ordered]@{}
    foreach ($key in @($State.Keys | Sort-Object)) { $canonical[$key] = $State[$key] }
    Get-PtReportHash ([Text.Encoding]::UTF8.GetBytes(($canonical | ConvertTo-Json -Compress)))
}

function ConvertFrom-PtEnvJsonElement {
    param([System.Text.Json.JsonElement]$Element)
    switch ($Element.ValueKind) {
        ([System.Text.Json.JsonValueKind]::Object) {
            $table = @{}
            foreach ($prop in $Element.EnumerateObject()) {
                $table[$prop.Name] = ConvertFrom-PtEnvJsonElement $prop.Value
            }
            return $table
        }
        ([System.Text.Json.JsonValueKind]::Array) {
            $list = [Collections.Generic.List[object]]::new()
            foreach ($item in $Element.EnumerateArray()) {
                $list.Add((ConvertFrom-PtEnvJsonElement $item))
            }
            return ,$list.ToArray()
        }
        ([System.Text.Json.JsonValueKind]::String) { return $Element.GetString() }
        ([System.Text.Json.JsonValueKind]::Number) {
            [long]$i64 = 0
            if ($Element.TryGetInt64([ref]$i64)) { return $i64 }
            return $Element.GetDouble()
        }
        ([System.Text.Json.JsonValueKind]::True) { return $true }
        ([System.Text.Json.JsonValueKind]::False) { return $false }
        default { return $null }
    }
}

function Read-PtEnvJournal {
    param([Parameter(Mandatory)][string]$JournalPath)
    $secure = Get-Content -LiteralPath $JournalPath -Raw -ErrorAction Stop | ConvertTo-SecureString -ErrorAction Stop
    $plain = [Net.NetworkCredential]::new('', $secure).Password
    $doc = [System.Text.Json.JsonDocument]::Parse($plain)
    try {
        $journal = ConvertFrom-PtEnvJsonElement $doc.RootElement
    }
    finally { $doc.Dispose() }
    if ($journal -isnot [hashtable] -or $journal.Version -ne 1) { throw 'Unsupported recovery journal version.' }
    return $journal
}

function Write-PtEnvJournal {
    param([Parameter(Mandatory)][string]$JournalPath, [Parameter(Mandatory)]$Journal)
    $encrypted = ($Journal | ConvertTo-Json -Depth 20 -Compress) |
        ConvertTo-SecureString -AsPlainText -Force | ConvertFrom-SecureString
    Write-PtAtomicText -Path $JournalPath -Content $encrypted
}

function New-PtEnvJournal {
    <#
    .SYNOPSIS
    Create a current-user DPAPI-encrypted recovery journal outside the evidence archive.
    .NOTES
    Requires PowerShell 7 on Windows. Does not mutate product state or create product files.
    #>
    param([Parameter(Mandatory)][string]$JournalPath)
    if (Test-Path -LiteralPath $JournalPath) { throw 'Recovery journal already exists; do not replace its baseline.' }
    if (-not (Test-Path -LiteralPath (Split-Path -Parent $JournalPath) -PathType Container)) {
        throw 'Create a private recovery directory before creating the journal.'
    }
    Write-PtEnvJournal -JournalPath $JournalPath -Journal @{ Version = 1; Resources = @{} }
}

function Add-PtEnvTrackedResource {
    <#
    .SYNOPSIS
    Register a file or named HKCU value before its first mutation; repeat registration is an error.
    #>
    [CmdletBinding(DefaultParameterSetName = 'File')]
    param(
        [Parameter(Mandatory, Position = 0)][string]$JournalPath,
        [Parameter(Mandatory, Position = 1)][string]$Id,
        [Parameter(Mandatory, ParameterSetName = 'File')][string]$FilePath,
        [Parameter(Mandatory, ParameterSetName = 'Variable')][string]$UserVariableName,
        [Parameter(ParameterSetName = 'Variable')][string]$RegistrySubKey = 'Environment'
    )
    $journal = Read-PtEnvJournal $JournalPath
    if ($journal.Resources.ContainsKey($Id)) { throw 'Resource already tracked; retain the original baseline.' }
    if ($PSCmdlet.ParameterSetName -eq 'File') {
        if (-not [IO.Path]::IsPathFullyQualified($FilePath)) { throw 'FilePath must be absolute.' }
        $resource = @{ Type = 'File'; Path = [IO.Path]::GetFullPath($FilePath) }
    }
    else {
        if ([string]::IsNullOrWhiteSpace($UserVariableName) -or $UserVariableName.Contains('=') -or $UserVariableName.Contains([char]0)) {
            throw 'Invalid tracked variable name.'
        }
        $resource = @{ Type = 'UserVariable'; Name = $UserVariableName; SubKey = $RegistrySubKey }
    }
    foreach ($existing in $journal.Resources.Values) {
        if (($resource.Type -eq 'File' -and $existing.Type -eq 'File' -and $resource.Path -eq $existing.Path) -or
            ($resource.Type -eq 'UserVariable' -and $existing.Type -eq 'UserVariable' -and
                $resource.Name -eq $existing.Name -and $resource.SubKey -eq $existing.SubKey)) {
            throw 'The same resource is already registered under another ID.'
        }
    }
    $resource.Baseline = Get-PtEnvResourceState $resource
    $resource.Expected = $resource.Baseline
    $journal.Resources[$Id] = $resource
    Write-PtEnvJournal $JournalPath $journal
    [pscustomobject]@{ Id = $Id; Exists = $resource.Baseline.Exists; Fingerprint = Get-PtEnvStateFingerprint $resource.Baseline }
}

function Get-PtEnvResourceReceipt {
    param([Parameter(Mandatory)][string]$JournalPath, [Parameter(Mandatory)][string]$Id)
    $journal = Read-PtEnvJournal $JournalPath
    if (-not $journal.Resources.ContainsKey($Id)) { throw 'Resource is not registered.' }
    $current = Get-PtEnvResourceState $journal.Resources[$Id]
    [pscustomobject]@{ Id = $Id; Exists = $current.Exists; Fingerprint = Get-PtEnvStateFingerprint $current }
}

function Set-PtEnvOwnedPostState {
    <#
    .SYNOPSIS
    Seal an independently verified owned UI write, not an arbitrary current state.
    .NOTES
    The caller must validate the action's complete semantic diff before passing its receipt.
    This is not an atomic ownership lock. Unknown or intervening writes must not be sealed.
    #>
    param(
        [Parameter(Mandatory)][string]$JournalPath,
        [Parameter(Mandatory)][string]$Id,
        [Parameter(Mandatory)][string]$Fingerprint,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$ActionEvidence
    )
    $journal = Read-PtEnvJournal $JournalPath
    if (-not $journal.Resources.ContainsKey($Id)) { throw 'Resource is not registered.' }
    $resource = $journal.Resources[$Id]
    $current = Get-PtEnvResourceState $resource
    if ((Get-PtEnvStateFingerprint $current) -ne $Fingerprint) { throw "Post-state conflict for resource '$Id'." }
    $resource.Expected = $current
    $resource.ActionEvidence = $ActionEvidence
    Write-PtEnvJournal $JournalPath $journal
}

function Restore-PtEnvJournal {
    <#
    .SYNOPSIS
    Restore only registered resources whose current state equals baseline or sealed owned post-state.
    .NOTES
    Close owned writers first. Conflicts fail before any writes; concurrent changes can still race.
    Restores raw value kinds and file absence. Does not notify running apps, manage processes,
    restore directories/ACLs/timestamps or delete the journal. Verify after the final product writer.
    #>
    param([Parameter(Mandatory)][string]$JournalPath)
    $journal = Read-PtEnvJournal $JournalPath
    foreach ($id in $journal.Resources.Keys) {
        $resource = $journal.Resources[$id]
        $actual = Get-PtEnvStateFingerprint (Get-PtEnvResourceState $resource)
        if ($actual -ne (Get-PtEnvStateFingerprint $resource.Expected) -and
            $actual -ne (Get-PtEnvStateFingerprint $resource.Baseline)) {
            throw "Restoration conflict for resource '$id'; recovery journal retained."
        }
    }

    foreach ($id in $journal.Resources.Keys) {
        $resource = $journal.Resources[$id]
        $actual = Get-PtEnvStateFingerprint (Get-PtEnvResourceState $resource)
        $baseline = $resource.Baseline
        if ($actual -eq (Get-PtEnvStateFingerprint $baseline)) { continue }
        if ($actual -ne (Get-PtEnvStateFingerprint $resource.Expected)) {
            throw "Concurrent restoration conflict for resource '$id'; recovery journal retained."
        }
        if ($resource.Type -eq 'File') {
            if ($baseline.Exists) { [IO.File]::WriteAllBytes($resource.Path, [Convert]::FromBase64String($baseline.Bytes)) }
            else { [IO.File]::Delete($resource.Path) }
        }
        else {
            $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($resource.SubKey, $true)
            if ($null -eq $key) { throw 'The tracked registry key no longer exists.' }
            try {
                if ($baseline.Exists) {
                    $key.SetValue($resource.Name, $baseline.Value, [Microsoft.Win32.RegistryValueKind]$baseline.Kind)
                }
                else { $key.DeleteValue($resource.Name, $false) }
            }
            finally { $key.Dispose() }
        }
    }
    foreach ($id in $journal.Resources.Keys) {
        $resource = $journal.Resources[$id]
        $actual = Get-PtEnvStateFingerprint (Get-PtEnvResourceState $resource)
        if ($actual -ne (Get-PtEnvStateFingerprint $resource.Baseline)) {
            throw "Final baseline verification failed for resource '$id'; recovery journal retained."
        }
        [pscustomobject]@{ Id = $id; Restored = $true; Fingerprint = $actual }
    }
}

function ConvertTo-PtEnvSafeUiInventory {
    <#
    .SYNOPSIS
    Project a parsed winapp UI tree without disclosing unapproved names or values.
    .NOTES
    Pass only static control names/IDs and exact run-owned synthetic names in the allowlists.
    Slugs are returned only for approved names. Arbitrary value/help/text properties are omitted.
    #>
    param(
        [Parameter(Mandatory)]$Tree,
        [string[]]$AllowedNames = @(),
        [string[]]$AllowedAutomationIds = @()
    )
    function Visit-PtEnvUiNode($Node, [string]$IndexPath) {
        if ($null -eq $Node) { return }
        if ($Node -is [System.Collections.IList]) {
            for ($i = 0; $i -lt $Node.Count; $i++) { Visit-PtEnvUiNode $Node[$i] "$IndexPath[$i]" }
            return
        }
        if ($Node -isnot [pscustomobject]) { return }
        $properties = $Node.PSObject.Properties
        $nameProperty = $properties['name']
        $idProperty = $properties['automationId']
        $allowedName = $null -ne $nameProperty -and $AllowedNames -ccontains [string]$nameProperty.Value
        $allowedId = $null -ne $idProperty -and $AllowedAutomationIds -ccontains [string]$idProperty.Value
        if ($allowedName -or $allowedId) {
            $safe = [ordered]@{ IndexPath = $IndexPath }
            if ($allowedName) { $safe.Name = $nameProperty.Value }
            if ($allowedId) { $safe.AutomationId = $idProperty.Value }
            foreach ($field in @('type', 'controlType', 'isEnabled', 'isOffscreen', 'bounds')) {
                if ($null -ne $properties[$field]) { $safe[$field] = $properties[$field].Value }
            }
            foreach ($field in @('slug', 'selector')) {
                if ($allowedName -and $null -ne $properties[$field]) { $safe[$field] = $properties[$field].Value }
            }
            [pscustomobject]$safe
        }
        foreach ($property in $properties) {
            if ($property.Value -is [pscustomobject] -or $property.Value -is [System.Collections.IList]) {
                Visit-PtEnvUiNode $property.Value "$IndexPath.$($property.Name)"
            }
        }
    }
    Visit-PtEnvUiNode $Tree '$'
}
#endregion

#region Scoped UI, draft and private observation adapters
function Stop-PtEnvUiOperation {
    param([string]$Status, [string]$Operation)
    $error = [InvalidOperationException]::new("Environment UI ${Status}: $Operation. Private provider payload withheld.")
    $error.Data['PtEnvUiStatus'] = $Status
    throw $error
}

function Get-PtEnvUiChildren {
    param($Node)
    if ($Node -is [Collections.IList]) { $Node; return }
    foreach ($field in 'windows','children','elements') {
        if ($Node -and $Node.PSObject.Properties[$field]) { $Node.$field }
    }
}

function Get-PtEnvUiDescendants {
    param($Node)
    if ($null -eq $Node) { return }
    if ($Node -is [Collections.IList]) {
        foreach ($child in $Node) { Get-PtEnvUiDescendants $child }
    } else {
        if ($Node.PSObject.Properties['type']) { $Node }
        foreach ($child in @(Get-PtEnvUiChildren $Node)) { Get-PtEnvUiDescendants $child }
    }
}

function Select-PtEnvUiNode {
    param([AllowEmptyCollection()][object[]]$Nodes, [switch]$Visible)
    $unique = [Collections.Generic.List[object]]::new()
    $references = [Collections.Generic.HashSet[object]]::new([Collections.Generic.ReferenceEqualityComparer]::Instance)
    $runtimeIds = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($node in $Nodes) {
        if ($Visible) {
            if ($node.isOffscreen -isnot [bool]) { Stop-PtEnvUiOperation Incomplete 'Visibility not exposed' }
            if ($node.isOffscreen) { continue }
        }
        if ([string]::IsNullOrWhiteSpace($node.selector)) { Stop-PtEnvUiOperation Incomplete 'Runtime selector missing' }
        if (-not $references.Add($node)) { continue }
        if ($node.PSObject.Properties['runtimeId'] -and @($node.runtimeId).Count) {
            if (-not $runtimeIds.Add((@($node.runtimeId) -join ','))) { continue }
        }
        $unique.Add($node)
    }
    if ($unique.Count -ne 1) {
        Stop-PtEnvUiOperation $(if ($unique.Count) { 'Ambiguous' } else { 'Missing' }) 'Unique scoped control required'
    }
    $unique[0]
}

function Read-PtEnvPrivateTree {
    param([Parameter(Mandatory)]$Target)
    Assert-PtUiObservationTarget $Target
    try {
        $raw = Invoke-PtWinApp -Arguments @('inspect','--depth','20','-w',"$($Target.hwnd)",'--json') -SkipRecording
        $tree = ConvertFrom-PtReportJson $raw
    } catch { Stop-PtEnvUiOperation ReadError 'Inspect target' }
    Assert-PtUiObservationTarget $Target
    if (-not @(Get-PtEnvUiDescendants $tree).Count) { Stop-PtEnvUiOperation Incomplete 'Empty provider tree' }
    $tree
}

function Resolve-PtEnvUiRow {
    <#.SYNOPSIS
    Resolve an exact variable in an explicit group, or an exact profile; no tree output is evidence.
    #>
    param([Parameter(Mandatory)]$Tree,
        [Parameter(Mandatory)][ValidateSet('User','System','Profile','ProfileVariable')][string]$Scope,
        [Parameter(Mandatory)][string]$Name, [string]$ProfileName)
    $nodes = @(Get-PtEnvUiDescendants $Tree)
    if ($Scope -in 'Profile','ProfileVariable') {
        $owner = if ($Scope -eq 'Profile') { $Name } else { $ProfileName }
        if ([string]::IsNullOrWhiteSpace($owner)) { Stop-PtEnvUiOperation InvalidInput 'Profile name required' }
        $container = Select-PtEnvUiNode @($nodes | Where-Object {
            $_.className -ceq 'SettingsExpander' -and $_.name -ceq $owner
        }) -Visible
        if ($Scope -eq 'Profile') { return $container }
    } else {
        $id = switch ($Scope) { User {'UserVariablesExpander'} System {'SystemVariablesExpander'} }
        $container = Select-PtEnvUiNode @($nodes | Where-Object automationId -CEQ $id) -Visible
    }
    $rows = @(Get-PtEnvUiDescendants $container | Where-Object {
        -not [object]::ReferenceEquals($_,$container) -and $_.className -ceq 'SettingsCard' -and
        @(Get-PtEnvUiDescendants $_ | Where-Object {
            $_.type -ceq 'Text' -and [string]::Equals($_.name,$Name,[StringComparison]::OrdinalIgnoreCase)
        }).Count -eq 1
    })
    Select-PtEnvUiNode $rows
}

function Resolve-PtEnvUiMenu {
    <#.SYNOPSIS
    Select the one visible enabled menu item, not a cached hidden peer with the same ID.
    #>
    param([Parameter(Mandatory)]$Tree, [Parameter(Mandatory)][string]$AutomationId)
    $node = Select-PtEnvUiNode @(Get-PtEnvUiDescendants $Tree | Where-Object {
        $_.type -ceq 'MenuItem' -and $_.automationId -ceq $AutomationId
    }) -Visible
    if ($node.isEnabled -cne $true) { Stop-PtEnvUiOperation Disabled 'Menu action unavailable' }
    $node
}

function Invoke-PtEnvPrivateAction {
    param($Target, [ValidateSet('invoke','set-value','get-value','scroll-into-view')][string]$Verb,
        [string]$Selector, [AllowEmptyString()][string]$Text)
    Assert-PtUiObservationTarget $Target
    $arguments = @($Verb,$Selector)
    if ($Verb -eq 'set-value') { $arguments += $Text }
    $arguments += @('-w',"$($Target.hwnd)")
    if ($Verb -eq 'get-value') { $arguments += '--json' }
    try { $result = Invoke-PtWinApp -Arguments $arguments -SkipRecording }
    catch { Stop-PtEnvUiOperation ActionError "Private $Verb operation" }
    Assert-PtUiObservationTarget $Target
    if ($Verb -eq 'get-value') {
        try { $value = ConvertFrom-PtReportJson $result }
        catch { Stop-PtEnvUiOperation ReadError 'Invalid value response' }
        if ($value.text -isnot [string]) { Stop-PtEnvUiOperation Incomplete 'Text property not exposed' }
        return $value.text
    }
}

function Open-PtEnvOwnedMenu {
    <#.SYNOPSIS
    Open one owned row/profile menu. Profile ownership is supplied by the caller's fixture.
    .NOTES
    For a variable, its journal resource is mandatory. Returns no cached control for later actions.
    #>
    [CmdletBinding(DefaultParameterSetName='Variable')]
    param([Parameter(Mandatory)]$Target,
        [Parameter(Mandatory,ParameterSetName='Variable')][string]$JournalPath,
        [Parameter(Mandatory,ParameterSetName='Variable')][string]$ResourceId,
        [Parameter(ParameterSetName='Variable')][string]$ProfileName,
        [Parameter(Mandatory,ParameterSetName='Profile')][string]$OwnedProfileName)
    $tree = Read-PtEnvPrivateTree $Target
    if (@(Get-PtEnvUiDescendants $tree | Where-Object {
        ($_.className -eq 'Popup' -and $_.type -eq 'Window' -or $_.automationId -in
            'ProfileNameTextBox','EditVariableDialogNameTxtBox','DefaultVariableNameTextBox','AddNewVariableName') -and $_.isOffscreen -eq $false
    }).Count) { Stop-PtEnvUiOperation WrongState 'Close the explicit owned modal before opening a row menu' }
    if ($PSCmdlet.ParameterSetName -eq 'Profile') {
        $row = Resolve-PtEnvUiRow $tree Profile $OwnedProfileName
        $buttonId = 'ProfileOptionsButton'
    } else {
        $resource = (Read-PtEnvJournal $JournalPath).Resources[$ResourceId]
        if (-not $resource -or $resource.Type -ne 'UserVariable') { Stop-PtEnvUiOperation InvalidInput 'Registered variable required' }
        $scope = if ($ProfileName) { 'ProfileVariable' } else { 'User' }
        $row = Resolve-PtEnvUiRow $tree $scope $resource.Name -ProfileName $ProfileName
        $buttonId = 'VariableOptionsButton'
    }
    $button = Select-PtEnvUiNode @(Get-PtEnvUiDescendants $row | Where-Object automationId -CEQ $buttonId)
    if ($button.isOffscreen -eq $true) {
        Invoke-PtEnvPrivateAction $Target scroll-into-view $button.selector
        $tree = Read-PtEnvPrivateTree $Target
        $row = if ($PSCmdlet.ParameterSetName -eq 'Profile') { Resolve-PtEnvUiRow $tree Profile $OwnedProfileName }
            else { Resolve-PtEnvUiRow $tree $scope $resource.Name -ProfileName $ProfileName }
    }
    $button = Select-PtEnvUiNode @(Get-PtEnvUiDescendants $row | Where-Object automationId -CEQ $buttonId) -Visible
    if ($button.isEnabled -cne $true) { Stop-PtEnvUiOperation Disabled 'Owned row options unavailable' }
    Invoke-PtEnvPrivateAction $Target invoke $button.selector
    [pscustomobject]@{ Action='OpenOwnedMenu'; Invoked=$true; ProductOutcome='NotObserved' }
}

function Invoke-PtEnvMenuAction {
    param([Parameter(Mandatory)]$Target,
        [Parameter(Mandatory)][ValidateSet('EditVariableMenuItem','RemoveVariableMenuItem','EditProfileMenuItem','RemoveProfileMenuItem')][string]$AutomationId)
    $node = Resolve-PtEnvUiMenu (Read-PtEnvPrivateTree $Target) $AutomationId
    Invoke-PtEnvPrivateAction $Target invoke $node.selector
    [pscustomobject]@{ Action=$AutomationId; Invoked=$true; ProductOutcome='NotObserved' }
}

function Get-PtEnvDraftLayout {
    param([ValidateSet('AddVariable','EditVariable','Profile','ProfileVariable','Confirmation')][string]$Kind)
    switch ($Kind) {
        AddVariable { @{Name='DefaultVariableNameTextBox';Value='DefaultVariableValueTextBox';Commit='PrimaryButton';Cancel='SecondaryButton'} }
        EditVariable { @{Name='EditVariableDialogNameTxtBox';Value='EditVariableDialogValueTxtBox';Commit='PrimaryButton';Cancel='SecondaryButton'} }
        Profile { @{Name='ProfileNameTextBox';Value=$null;Commit='PrimaryButton';Cancel='SecondaryButton'} }
        ProfileVariable { @{Name='AddNewVariableName';Value='AddNewVariableValue';Commit='ConfirmAddVariableBtn';Cancel='CancelAddVariableBtn'} }
        Confirmation { @{Name=$null;Value=$null;Commit='PrimaryButton';Cancel='CloseButton'} }
    }
}

function Resolve-PtEnvDraft {
    param([Parameter(Mandatory)]$Tree,
        [Parameter(Mandatory)][ValidateSet('AddVariable','EditVariable','Profile','ProfileVariable','Confirmation')][string]$Kind,
        [Parameter(Mandatory)][AllowEmptyString()][string]$ExpectedName)
    $layout = Get-PtEnvDraftLayout $Kind
    $nodes = @(Get-PtEnvUiDescendants $Tree)
    if ($Kind -ne 'ProfileVariable' -and @($nodes | Where-Object {
        $_.automationId -ceq 'ConfirmAddVariableBtn' -and $_.isOffscreen -eq $false
    }).Count) { Stop-PtEnvUiOperation WrongState 'An inner profile-variable flyout is still open' }
    if ($Kind -eq 'Confirmation') {
        $root = Select-PtEnvUiNode @($nodes | Where-Object {
            $_.type -ceq 'Window' -and $_.className -ceq 'Popup' -and $_.name -ceq $ExpectedName
        }) -Visible
    } else {
        $field = Select-PtEnvUiNode @($nodes | Where-Object automationId -CEQ $layout.Name) -Visible
        # Smallest ancestor exposing both the draft name and its own commit control.
        $candidates = @(foreach ($node in $nodes) {
            $desc = @(Get-PtEnvUiDescendants $node)
            if (@($desc | Where-Object {[object]::ReferenceEquals($_,$field)}).Count -and @($desc | Where-Object {
                $_.automationId -ceq $layout.Commit -and $_.isOffscreen -eq $false
            }).Count) { [pscustomobject]@{Node=$node;Count=$desc.Count} }
        })
        if (-not $candidates.Count) { Stop-PtEnvUiOperation Incomplete 'Draft container not exposed' }
        $size = ($candidates | Measure-Object Count -Minimum).Minimum
        $roots = @($candidates | Where-Object Count -EQ $size | ForEach-Object Node)
        if ($roots.Count -ne 1) { Stop-PtEnvUiOperation Ambiguous 'Draft structural ancestry differs' }
        $root = $roots[0]
    }
    $desc = @(Get-PtEnvUiDescendants $root)
    $commit = Select-PtEnvUiNode @($desc | Where-Object automationId -CEQ $layout.Commit) -Visible
    $cancel = Select-PtEnvUiNode @($desc | Where-Object automationId -CEQ $layout.Cancel) -Visible
    [pscustomobject]@{Kind=$Kind;Root=$root;Name=$(if ($layout.Name) {
        Select-PtEnvUiNode @($desc | Where-Object automationId -CEQ $layout.Name) -Visible
    });Value=$(if ($layout.Value) {
        Select-PtEnvUiNode @($desc | Where-Object automationId -CEQ $layout.Value) -Visible
    });Commit=$commit;Cancel=$cancel}
}

function Read-PtEnvDraft {
    <#.SYNOPSIS
    Read an explicitly selected live owned draft. Contains private text; do not archive raw output.
    #>
    param([Parameter(Mandatory)]$Target,
        [Parameter(Mandatory)][ValidateSet('AddVariable','EditVariable','Profile','ProfileVariable','Confirmation')][string]$Kind,
        [Parameter(Mandatory)][AllowEmptyString()][string]$ExpectedName)
    $draft = Resolve-PtEnvDraft (Read-PtEnvPrivateTree $Target) $Kind $ExpectedName
    $name = if ($draft.Name) { Read-PtEnvDraftText $Target $draft.Name } else { $ExpectedName }
    if ($name -cne $ExpectedName) { Stop-PtEnvUiOperation WrongTarget 'Draft name differs; no input permitted' }
    $value = if ($draft.Value) { Read-PtEnvDraftText $Target $draft.Value } else { $null }
    if ($draft.Commit.isEnabled -isnot [bool]) { Stop-PtEnvUiOperation Incomplete 'Commit state not exposed' }
    [pscustomobject]@{Kind=$Kind;Name=$name;Value=$value;CommitEnabled=$draft.Commit.isEnabled;Draft=$draft}
}

function Read-PtEnvDraftText {
    param($Target,$Node)
    Assert-PtUiObservationTarget $Target
    try {
        $element = Resolve-PtUiElement -Hwnd $Target.hwnd -AutomationId $Node.automationId -ControlType Edit
        $value = $element.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
    } catch { Stop-PtEnvUiOperation ReadError 'Read draft ValuePattern, without accessible-name fallback' }
    Assert-PtUiObservationTarget $Target
    if ($value -isnot [string]) { Stop-PtEnvUiOperation Incomplete 'Draft text is not exposed' }
    $value
}

function Set-PtEnvDraftField {
    <#.SYNOPSIS
    Set one guarded draft field once and return actual readback, including rejected/truncated input.
    .NOTES
    Caller supplies owned fixture names and synthetic text; this does not save or infer validation PASS.
    #>
    param([Parameter(Mandatory)]$Target,
        [Parameter(Mandatory)][ValidateSet('AddVariable','EditVariable','Profile','ProfileVariable')][string]$Kind,
        [Parameter(Mandatory)][AllowEmptyString()][string]$ExpectedName,
        [Parameter(Mandatory)][ValidateSet('Name','Value')][string]$Field,
        [Parameter(Mandatory)][AllowEmptyString()][string]$Text)
    $before = Read-PtEnvDraft $Target $Kind $ExpectedName
    $node = $before.Draft.$Field
    if (-not $node) { Stop-PtEnvUiOperation InvalidInput 'This draft has no requested field' }
    Assert-PtUiObservationTarget $Target
    try {
        $element = Resolve-PtUiElement -Hwnd $Target.hwnd -AutomationId $node.automationId -ControlType Edit
        if ($element.Current.IsOffscreen -or -not $element.Current.IsEnabled) { Stop-PtEnvUiOperation WrongState 'Draft field not interactive' }
        $pattern = $element.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
        $pattern.SetValue($Text)
        $actual = $pattern.Current.Value
    } catch { Stop-PtEnvUiOperation ActionError 'Set draft field through ValuePattern' }
    Assert-PtUiObservationTarget $Target
    if ($actual -isnot [string]) { Stop-PtEnvUiOperation Incomplete 'Draft readback unavailable' }
    $nextName = if ($Field -eq 'Name') { $actual } else { $ExpectedName }
    $after = Read-PtEnvDraft $Target $Kind $nextName
    [pscustomobject]@{Kind=$Kind;Field=$Field;Actual=$after.$Field;InputPreserved=($after.$Field -ceq $Text);CommitEnabled=$after.CommitEnabled}
}

function Complete-PtEnvDraft {
    <#.SYNOPSIS
    Explicitly commit or cancel one target-checked draft; never blindly dismiss every modal.
    #>
    param([Parameter(Mandatory)]$Target,
        [Parameter(Mandatory)][ValidateSet('AddVariable','EditVariable','Profile','ProfileVariable','Confirmation')][string]$Kind,
        [Parameter(Mandatory)][AllowEmptyString()][string]$ExpectedName,
        [Parameter(Mandatory)][ValidateSet('Commit','Cancel')][string]$Decision)
    $draft = Read-PtEnvDraft $Target $Kind $ExpectedName
    $button = $draft.Draft.$Decision
    if ($button.isEnabled -cne $true) { Stop-PtEnvUiOperation Disabled 'Draft action disabled' }
    Invoke-PtEnvPrivateAction $Target invoke $button.selector
    [pscustomobject]@{Kind=$Kind;Decision=$Decision;Invoked=$true;ProductOutcome='NotObserved'}
}

function Compare-PtEnvUiValue {
    <#.SYNOPSIS
    Create a safe comparison receipt. Absence, incomplete observation and mismatching values differ.
    #>
    param([Parameter(Mandatory)]$Observation, [Parameter(Mandatory)][bool]$ExpectedPresent,
        [AllowNull()][AllowEmptyString()][string]$ExpectedValue)
    if ($Observation.Status -notin 'Observed','Absent','Incomplete') { Stop-PtEnvUiOperation InvalidInput 'Unknown observation status' }
    if ($ExpectedPresent -and -not $PSBoundParameters.ContainsKey('ExpectedValue')) { Stop-PtEnvUiOperation InvalidInput 'Present expectation requires an explicit value' }
    if (($Observation.Status -eq 'Observed' -and $Observation.Present -cne $true) -or
        ($Observation.Status -eq 'Absent' -and $Observation.Present -cne $false)) { Stop-PtEnvUiOperation InvalidInput 'Inconsistent presence status' }
    $match = $null
    if ($Observation.Status -eq 'Absent') { $match = -not $ExpectedPresent }
    elseif ($Observation.Status -eq 'Observed') {
        if ($Observation.Value -isnot [string]) { Stop-PtEnvUiOperation InvalidInput 'Observed value must be text' }
        $match = $ExpectedPresent -and $Observation.Value -ceq $ExpectedValue
    }
    $receipt=[ordered]@{Status=$Observation.Status;Present=$Observation.Present;Complete=($Observation.Status -ne 'Incomplete')
        ExpectedPresent=$ExpectedPresent;Matches=$match;Method=$Observation.Method}
    foreach($field in 'NameLength','ListNameLength'){
        if($Observation.PSObject.Properties[$field]){$receipt[$field]=$Observation.$field}
    }
    [pscustomobject]$receipt
}

function Read-PtEnvAppliedVariable {
    <#.SYNOPSIS
    Read the nonvirtualized Applied name/value TextBlock pairs privately, without CLI text truncation.
    #>
    param([Parameter(Mandatory)]$Target, [Parameter(Mandatory)][string]$Name)
    Assert-PtUiObservationTarget $Target
    try {
        $panel = Resolve-PtUiElement -Hwnd $Target.hwnd -AutomationId AppliedVariablesScrollViewer -ControlType Pane
        $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Text)
        $texts = @($panel.FindAll([Windows.Automation.TreeScope]::Descendants,$condition) | ForEach-Object { $_.Current.Name })
        $result = ConvertFrom-PtEnvAppliedPairs -Texts $texts -Name $Name
    } catch {
        if ($_.Exception.Data['PtEnvUiStatus']) { throw }
        Stop-PtEnvUiOperation ReadError 'Applied name/value pairs'
    }
    Assert-PtUiObservationTarget $Target
    $result
}

function ConvertFrom-PtEnvAppliedPairs {
    param([Parameter(Mandatory)][AllowNull()][AllowEmptyCollection()][object[]]$Texts, [Parameter(Mandatory)][string]$Name)
    if (-not $Texts.Count -or $Texts.Count % 2 -ne 0) { Stop-PtEnvUiOperation Incomplete 'Applied text pairs are not complete' }
    $matches = @()
    for ($i=0; $i -lt $Texts.Count; $i+=2) {
        if ($Texts[$i] -isnot [string] -or [string]::IsNullOrWhiteSpace($Texts[$i]) -or $Texts[$i+1] -isnot [string]) {
            Stop-PtEnvUiOperation Incomplete 'Applied pair has an invalid name or value'
        }
        if ([string]::Equals($Texts[$i],$Name,[StringComparison]::OrdinalIgnoreCase)) { $matches += $i }
    }
    if ($matches.Count -gt 1) { Stop-PtEnvUiOperation Ambiguous 'Duplicate Applied names' }
    [pscustomobject]@{Status=$(if ($matches.Count) {'Observed'} else {'Absent'});Present=($matches.Count -eq 1)
        Value=$(if ($matches.Count) {$Texts[$matches[0]+1]} else {$null});Method='Nonvirtualized Applied TextBlock pairs'}
}
#endregion
