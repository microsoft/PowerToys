# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT license. See LICENSE file in the project root for full license information.

<#
.SYNOPSIS
Scripted, recoverable PowerToys comparison-baseline installation.
.DESCRIPTION
Dot-source this definitions-only library. Resolve/New functions do not change the
installation. Enter/Restore require explicit installation authority and the run's
private state-preservation/normal-shutdown adapters. See references/guides/baseline-installation.md.
No automatic elevation, reboot, forced process termination or arbitrary uninstall command.
#>

function ConvertTo-PtBaselineVersion {
    param([Parameter(Mandatory)][string]$Version)
    if ($Version -notmatch '^v?(\d+\.\d+\.\d+)(?:\.(\d+))?$') { throw "Unsupported PowerToys version: $Version" }
    $revision = if ($Matches[2]) { $Matches[2] } else { '0' }
    ([version]"$($Matches[1]).$revision").ToString(4)
}

function Invoke-PtBaselineGitHub {
    param([Parameter(Mandatory)][string]$Endpoint,[switch]$AllowMissingTag)
    $PSNativeCommandUseErrorActionPreference = $false
    $text = & gh api --hostname github.com $Endpoint 2>&1
    if ($LASTEXITCODE -ne 0 -and $AllowMissingTag -and $text -match 'HTTP 404') { return }
    if ($LASTEXITCODE -ne 0) { throw "Official release lookup failed: $Endpoint (gh exit $LASTEXITCODE)" }
    ($text -join "`n") | ConvertFrom-Json -Depth 50
}

function Resolve-PtBaselineRelease {
    [CmdletBinding()]
    param(
        [ValidateSet('Stable', 'DevPreview')][string]$Channel = 'Stable',
        [string]$Version,
        [ValidateSet('x64', 'arm64')][string]$Architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant(),
        [ValidateSet('PerUser', 'PerMachine')][string]$Scope = 'PerUser'
    )
    $repo = 'repos/microsoft/PowerToys'
    if ($Version) {
        $normalized = ConvertTo-PtBaselineVersion $Version
        $tagVersion = $Version -replace '^v',''
        $releases = @(Invoke-PtBaselineGitHub "$repo/releases/tags/v$tagVersion" -AllowMissingTag:$normalized.EndsWith('.0'))
        if (-not $releases.Count) {
            $alternate = if ($tagVersion -eq $normalized) { $normalized.Substring(0, $normalized.Length - 2) } else { $normalized }
            $releases = @(Invoke-PtBaselineGitHub "$repo/releases/tags/v$alternate")
        }
    }
    elseif ($Channel -eq 'Stable') {
        $releases = @(Invoke-PtBaselineGitHub "$repo/releases/latest")
    }
    else {
        # Bound discovery; absence is an acquisition limitation, not permission to use a CI/fork asset.
        $releases = @(Invoke-PtBaselineGitHub "$repo/releases?per_page=100") |
            Where-Object { $_.prerelease -and -not $_.draft } | Sort-Object published_at -Descending
    }
    foreach ($release in $releases) {
        if ($release.draft) { continue }
        if (-not $Version -and $Channel -eq 'Stable' -and $release.prerelease) { continue }
        $releaseVersion = ConvertTo-PtBaselineVersion ([string]$release.tag_name)
        if ($Version -and $releaseVersion -ne $normalized) { throw 'Release tag does not match the pinned version.' }
        $commit = Invoke-PtBaselineGitHub "$repo/commits/$([uri]::EscapeDataString($release.tag_name))"
        if ([string]$commit.sha -notmatch '^[0-9a-f]{40}$') { throw 'Release commit is not an immutable SHA.' }
        if (-not $Version -and $Channel -eq 'DevPreview') {
            $ancestry = Invoke-PtBaselineGitHub "$repo/compare/$($commit.sha)...main"
            if ($ancestry.status -notin @('ahead', 'identical')) { continue }
        }
        $prefix = if ($Scope -eq 'PerUser') { 'PowerToysUserSetup' } else { 'PowerToysSetup' }
        $assetVersion = ([string]$release.tag_name).TrimStart('v')
        $names = @(
            foreach ($text in @($assetVersion, $releaseVersion) | Select-Object -Unique) {
                "$prefix-$Architecture-$text.exe"
                "$prefix-$text-$Architecture.exe"
            }
        )
        $assets = @($release.assets | Where-Object { $_.name -in $names })
        if ($assets.Count -ne 1) { throw "Expected one exact $Scope/$Architecture installer in $($release.tag_name); found $($assets.Count)." }
        $asset = $assets[0]
        $expectedUrl = "https://github.com/microsoft/PowerToys/releases/download/$($release.tag_name)/$($asset.name)"
        if ($asset.browser_download_url -cne $expectedUrl) { throw 'Installer is not the exact official release asset URL.' }
        $digest = if ($asset.PSObject.Properties['digest']) { [string]$asset.digest } else { '' }
        if ($digest -and $digest -notmatch '^sha256:[0-9a-fA-F]{64}$') { throw 'Unsupported release asset digest.' }
        return [pscustomobject]@{
            SourceKind = 'GitHubRelease'
            Version = $releaseVersion; Channel = $(if ($release.prerelease) { 'DevPreview' } else { 'Stable' })
            Architecture = $Architecture; Scope = $Scope; Tag = $release.tag_name; Commit = $commit.sha
            AssetName = $asset.name; LocalSourcePath = ''; Url = $expectedUrl; Size = [long]$asset.size
            Digest = $digest; ReleaseId = $release.id; AssetId = $asset.id
        }
    }
    throw "No eligible official $Channel release found. Do not substitute another channel."
}

function Resolve-PtLocalReleaseInstaller {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$ExpectedSha256,
        [ValidateSet('x64', 'arm64')][string]$Architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant(),
        [ValidateSet('PerUser', 'PerMachine')][string]$Scope = 'PerUser',
        [string]$Tag = '',
        [string]$Commit = '',
        [string]$BuildId = ''
    )
    $normalized = ConvertTo-PtBaselineVersion $Version
    $cleanHash = ($ExpectedSha256 -replace '^sha256:', '').Trim().ToUpperInvariant()
    if ($cleanHash -notmatch '^[0-9A-F]{64}$') { throw 'ExpectedSha256 must be a 64-character hexadecimal SHA-256 digest.' }
    $resolvedTag = if ($Tag) { $Tag.Trim() } else { "v$normalized" }
    $tagVersion = $resolvedTag.TrimStart('v')
    if ((ConvertTo-PtBaselineVersion $tagVersion) -ne $normalized) { throw 'Local installer tag does not match the selected version.' }
    if ($Commit -and $Commit -notmatch '^[0-9a-f]{40}$') { throw 'Local installer commit must be a 40-character lowercase hexadecimal SHA.' }
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Local installer not found: $Path" }
    $file = Get-Item -LiteralPath $Path -ErrorAction Stop
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Local installer source must not be a reparse point.' }
    $selection = [pscustomobject]@{
        SourceKind      = 'LocalValidatedInstaller'
        Version         = $normalized
        Channel         = 'LocalCandidate'
        Architecture    = $Architecture
        Scope           = $Scope
        Tag             = $resolvedTag
        Commit          = $Commit
        BuildId         = $BuildId
        AssetName       = $file.Name
        LocalSourcePath = $file.FullName
        Url             = ''
        Size            = [long]$file.Length
        Digest          = "sha256:$cleanHash"
        ReleaseId       = $null
        AssetId         = $null
    }
    $actualHash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    if ($actualHash -ne $cleanHash) { throw 'Local installer SHA-256 does not match ExpectedSha256.' }
    Assert-PtBaselineInstaller ([pscustomobject]@{ Path = $file.FullName; Selection = $selection; Sha256 = $actualHash })
    $selection
}

function Get-PtBaselineBinaryIdentity {
    param([Parameter(Mandatory)][string]$Path)
    $file = Get-Item -LiteralPath $Path -ErrorAction Stop
    $stream = [IO.File]::OpenRead($file.FullName)
    $reader = [IO.BinaryReader]::new($stream)
    try {
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw 'Not a PE executable.' }
        $stream.Position = 0x3c
        $header = $reader.ReadInt32()
        if ($header -lt 64 -or $header -gt $stream.Length - 6) { throw 'Invalid PE header.' }
        $stream.Position = $header
        if ($reader.ReadUInt32() -ne 0x4550) { throw 'Invalid PE signature.' }
        $architecture = switch ($reader.ReadUInt16()) {
            0x8664 { 'x64' }
            0xaa64 { 'arm64' }
            default { throw 'Unsupported PowerToys executable architecture.' }
        }
    }
    finally { $reader.Dispose(); $stream.Dispose() }
    [pscustomobject]@{
        Path = $file.FullName; Architecture = $architecture
        Version = ConvertTo-PtBaselineVersion $file.VersionInfo.FileVersion
        Sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
}

function Get-PtBaselineRegistrations {
    param()
    if (-not $IsWindows) { throw 'PowerToys installation discovery requires Windows PowerShell 7.' }
    $entries = @(
        foreach ($scope in @('PerUser', 'PerMachine')) {
            $hive = if ($scope -eq 'PerUser') { [Microsoft.Win32.RegistryHive]::CurrentUser } else { [Microsoft.Win32.RegistryHive]::LocalMachine }
            foreach ($view in @([Microsoft.Win32.RegistryView]::Registry64, [Microsoft.Win32.RegistryView]::Registry32)) {
                $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey($hive, $view)
                $uninstall = $base.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall')
                try {
                    if ($null -eq $uninstall) { continue }
                    foreach ($name in $uninstall.GetSubKeyNames()) {
                        $key = $uninstall.OpenSubKey($name)
                        try {
                            $displayName = [string]$key.GetValue('DisplayName')
                            if ($displayName -notmatch '^PowerToys(?:\s|\(|$)') { continue }
                            if ([string]$key.GetValue('Publisher') -ne 'Microsoft Corporation') { throw 'Unrecognized PowerToys publisher.' }
                            [pscustomobject]@{
                                Scope = $scope; RegistrationId = $name; Key = "$hive\$view\$name"; Version = [string]$key.GetValue('DisplayVersion')
                                Location = [string]$key.GetValue('InstallLocation')
                                Kind = $(if ($key.GetValue('BundleCachePath')) { 'Bundle' } else { 'Msi' })
                            }
                        }
                        finally { $key.Dispose() }
                    }
                }
                finally { if ($uninstall) { $uninstall.Dispose() }; $base.Dispose() }
            }
        }
    )
    $entries
}

function Get-PtBaselineInstallation {
    [CmdletBinding()]
    param()
    $entries = @(
        foreach ($group in @(Get-PtBaselineRegistrations | Group-Object Scope, RegistrationId)) {
            # HKCU uninstall keys can be shared between the 32/64-bit registry views.
            $identities = @($group.Group | Select-Object Scope, RegistrationId, Version, Location, Kind -Unique)
            if ($identities.Count -ne 1) { throw 'Conflicting PowerToys registration views.' }
            $group.Group[0]
        }
    )
    $bundles = @($entries | Where-Object Kind -EQ Bundle)
    foreach ($msi in @($entries | Where-Object Kind -NE Bundle)) {
        if (@($bundles | Where-Object {
            # A per-user Burn bundle omits InstallLocation in HKCU while its payload MSI records InstallLocation in HKLM.
            $bundleLocation = if ($_.Location) { $_.Location }
                elseif ($_.Scope -eq 'PerUser') { Join-Path $env:LOCALAPPDATA 'PowerToys' }
                else { Join-Path $env:ProgramFiles 'PowerToys' }
            $sameLocation = if ($bundleLocation -and $msi.Location) {
                [IO.Path]::GetFullPath($bundleLocation).TrimEnd('\') -eq [IO.Path]::GetFullPath($msi.Location).TrimEnd('\')
            } else { $_.Scope -eq $msi.Scope }
            $sameLocation -and (ConvertTo-PtBaselineVersion $_.Version) -eq (ConvertTo-PtBaselineVersion $msi.Version)
        }).Count -ne 1) { throw 'Standalone or orphaned PowerToys MSI registration; no automatic switching.' }
    }
    $entries = $bundles
    $defaults = @(
        (Join-Path $env:LOCALAPPDATA 'PowerToys\PowerToys.exe'),
        (Join-Path $env:ProgramFiles 'PowerToys\PowerToys.exe')
    )
    if ($entries.Count -gt 1) { throw 'Ambiguous PowerToys bundle registrations; no automatic switching.' }
    if ($entries.Count -eq 0) {
        if (@($defaults | Where-Object { Test-Path -LiteralPath $_ }).Count) { throw 'Unregistered PowerToys files require investigation before installation.' }
        return [pscustomobject]@{ Installed = $false; Version = ''; Architecture = ''; Scope = ''; Path = ''; Sha256 = '' }
    }
    $entry = $entries[0]
    $path = if ($entry.Location) { Join-Path $entry.Location 'PowerToys.exe' } elseif ($entry.Scope -eq 'PerUser') { $defaults[0] } else { $defaults[1] }
    if (@($defaults | Where-Object { $_ -ne $path -and (Test-Path -LiteralPath $_) }).Count) { throw 'Another PowerToys installation path exists.' }
    $identity = Get-PtBaselineBinaryIdentity $path
    if ($identity.Version -ne (ConvertTo-PtBaselineVersion $entry.Version)) { throw 'Registry and installed executable versions disagree.' }
    [pscustomobject]@{
        Installed = $true; Version = $identity.Version; Architecture = $identity.Architecture
        Scope = $entry.Scope; Path = $identity.Path; Sha256 = $identity.Sha256; RegistryKey = $entry.Key
    }
}

function Test-PtBaselineInstallationMatch {
    param($Actual, $Expected, [switch]$Exact)
    if (-not $Actual.Installed) { return ($Expected.PSObject.Properties['Installed'] -and -not $Expected.Installed) }
    if ($Expected.PSObject.Properties['Installed'] -and -not $Expected.Installed) { return $false }
    $match = $Actual.Version -eq $Expected.Version -and $Actual.Scope -eq $Expected.Scope -and $Actual.Architecture -eq $Expected.Architecture
    if ($Exact) { $match = $match -and $Actual.Path -eq $Expected.Path -and $Actual.Sha256 -eq $Expected.Sha256 }
    [bool]$match
}

function New-PtBaselineInstallationPlan {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Baseline)
    $original = Get-PtBaselineInstallation
    if ($original.Installed -and $original.Scope -ne $Baseline.Scope) { throw 'Cross-scope switching is not supported; select the existing scope.' }
    [pscustomobject]@{
        Schema = 'pt-baseline-plan/v1'; Original = $original; Baseline = $Baseline
        SwitchRequired = -not (Test-PtBaselineInstallationMatch $original $Baseline)
        CreatedUtc = [datetime]::UtcNow.ToString('o')
    }
}

function Assert-PtBaselineInstaller {
    param([Parameter(Mandatory)]$Artifact)
    $file = Get-Item -LiteralPath $Artifact.Path -ErrorAction Stop
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Installer artifact must not be a reparse point.' }
    if ($file.Length -ne $Artifact.Selection.Size -or (Get-FileHash -LiteralPath $file.FullName).Hash -ne $Artifact.Sha256) { throw 'Cached installer hash/length changed.' }
    $signature = Get-AuthenticodeSignature -LiteralPath $file.FullName
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(?:^|,\s*)O=Microsoft Corporation(?:,|$)') {
        throw 'Installer must have a valid Microsoft Authenticode signature.'
    }
    if ((ConvertTo-PtBaselineVersion $file.VersionInfo.FileVersion) -ne $Artifact.Selection.Version) { throw 'Installer file version does not match release selection.' }
    # Burn launchers can be x86 even for ARM64 payloads. Architecture is bound by the exact release asset, not its PE header.
    $selection = $Artifact.Selection
    $prefix = if ($selection.Scope -eq 'PerUser') { 'PowerToysUserSetup' } elseif ($selection.Scope -eq 'PerMachine') { 'PowerToysSetup' } else { throw 'Invalid installer scope.' }
    if ($selection.Architecture -notin @('x64', 'arm64')) { throw 'Invalid installer architecture.' }
    if ($file.Name -cne $selection.AssetName) { throw 'Installer file name does not match selection AssetName.' }
    $versionText = ([string]$selection.Tag).TrimStart('v')
    $names = @(foreach ($text in @($versionText, $selection.Version) | Select-Object -Unique) {
        "$prefix-$($selection.Architecture)-$text.exe"
        "$prefix-$text-$($selection.Architecture).exe"
    })
    if ((ConvertTo-PtBaselineVersion $versionText) -ne $selection.Version -or $selection.AssetName -notin $names) {
        throw 'Installer filename does not match the selected version/architecture/scope.'
    }
    $sourceKind = if ($selection.PSObject.Properties['SourceKind'] -and $selection.SourceKind) { [string]$selection.SourceKind } else { 'GitHubRelease' }
    if ($sourceKind -eq 'GitHubRelease') {
        if ($selection.Url -cne "https://github.com/microsoft/PowerToys/releases/download/$($selection.Tag)/$($selection.AssetName)") { throw 'Non-official installer source.' }
        if ($selection.Digest -and $Artifact.Sha256 -ne $selection.Digest.Substring(7)) { throw 'Installer does not match the release asset digest.' }
    }
    elseif ($sourceKind -eq 'LocalValidatedInstaller') {
        if ($selection.Url) { throw 'Local installer selection must not specify a download URL.' }
        if (-not $selection.PSObject.Properties['LocalSourcePath'] -or -not $selection.LocalSourcePath) { throw 'Local installer selection must specify LocalSourcePath.' }
        if (-not $selection.Digest -or $selection.Digest -notmatch '^sha256:[0-9a-fA-F]{64}$') { throw 'Local installer requires an explicit SHA-256 digest.' }
        if ($Artifact.Sha256 -ne $selection.Digest.Substring(7)) { throw 'Installer does not match the expected SHA-256 digest.' }
    }
    else {
        throw "Unsupported installer source kind: $sourceKind"
    }
}

function Save-PtBaselineInstaller {
    param([Parameter(Mandatory)]$Selection, [Parameter(Mandatory)][string]$Directory)
    [void][IO.Directory]::CreateDirectory($Directory)
    if ([IO.Path]::GetFileName($Selection.AssetName) -cne $Selection.AssetName) { throw 'Invalid installer asset name.' }
    $sourceKind = if ($Selection.PSObject.Properties['SourceKind'] -and $Selection.SourceKind) { [string]$Selection.SourceKind } else { 'GitHubRelease' }
    $path = Join-Path $Directory $Selection.AssetName
    if (-not (Test-Path -LiteralPath $path)) {
        if ($sourceKind -eq 'LocalValidatedInstaller') {
            if (-not $Selection.PSObject.Properties['LocalSourcePath'] -or -not $Selection.LocalSourcePath -or -not (Test-Path -LiteralPath $Selection.LocalSourcePath -PathType Leaf)) {
                throw 'Local installer source path does not exist.'
            }
            $sourceFile = Get-Item -LiteralPath $Selection.LocalSourcePath -ErrorAction Stop
            if ($sourceFile.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Local installer source must not be a reparse point.' }
            Copy-Item -LiteralPath $sourceFile.FullName -Destination $path -ErrorAction Stop
        }
        elseif ($sourceKind -eq 'GitHubRelease') {
            if ($Selection.Url -cne "https://github.com/microsoft/PowerToys/releases/download/$($Selection.Tag)/$($Selection.AssetName)") { throw 'Non-official download URL.' }
            Invoke-WebRequest -Uri $Selection.Url -OutFile $path -ErrorAction Stop
        }
        else {
            throw "Unsupported installer source kind: $sourceKind"
        }
    }
    $artifact = [pscustomobject]@{ Path = $path; Selection = $Selection; Sha256 = (Get-FileHash -LiteralPath $path).Hash }
    Assert-PtBaselineInstaller $artifact
    $artifact
}

function Test-PtBaselinePendingFileRenames {
    param([object[]]$Entries)
    # Only PowerToys/CmdPal/CommandPalette pending file renames block installation; unrelated Edge/Copilot temp-delete pairs do not.
    $matches = @($Entries | Where-Object { $_ -and ([string]$_) -match 'PowerToys|CmdPal|CommandPalette' })
    return ($matches.Count -gt 0)
}

function Get-PtBaselineBootState {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Control\Session Manager')
    if ($null -eq $key) { throw 'Cannot read pending file-replacement state.' }
    try { $pendingFiles = @($key.GetValue('PendingFileRenameOperations')) } finally { $key.Dispose() }
    [pscustomobject]@{
        Boot = (Get-CimInstance Win32_OperatingSystem -ErrorAction Stop).LastBootUpTime.ToUniversalTime().ToString('o')
        RebootPending = [bool](
            (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending' -ErrorAction Stop) -or
            (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired' -ErrorAction Stop) -or
            (Test-PtBaselinePendingFileRenames -Entries $pendingFiles)
        )
    }
}

function Assert-PtBaselineQuiescent {
    # Do not enumerate titles/command lines or stop processes. The caller owns normal, identity-checked shutdown.
    $processes = @(Get-Process -Name 'PowerToys*', 'Microsoft.CmdPal*', 'FancyZonesCLI', 'FileLocksmithCLI' -ErrorAction SilentlyContinue)
    if ($processes.Count) { throw "PowerToys/companion processes remain (PIDs: $($processes.Id -join ', ')); refuse installer execution." }
}

function Confirm-PtBaselineRuntime {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Installation, [Parameter(Mandatory)][int]$ProcessId)
    $process = Get-Process -Id $ProcessId -ErrorAction Stop
    if ($process.Path -ne $Installation.Path) { throw 'Runtime is not the installed Runner executable.' }
    $identity = Get-PtBaselineBinaryIdentity $process.Path
    if ($identity.Version -ne $Installation.Version -or $identity.Sha256 -ne $Installation.Sha256) { throw 'Runtime executable changed after installation observation.' }
    [pscustomobject]@{ ProcessId = $ProcessId; StartTimeUtc = $process.StartTime.ToUniversalTime().ToString('o'); Binary = $identity }
}

function New-PtBaselinePrivateDirectory {
    param([Parameter(Mandatory)][string]$Path)
    $full = [IO.Path]::GetFullPath($Path)
    if (Test-Path -LiteralPath $full) { throw 'Use a new private recovery directory, not an existing run.' }
    $local = [IO.Path]::GetFullPath($env:LOCALAPPDATA).TrimEnd('\') + '\'
    if (-not $full.StartsWith($local, [StringComparison]::OrdinalIgnoreCase)) { throw 'Recovery must stay under LOCALAPPDATA, outside the review delivery.' }
    for ($parent = [IO.DirectoryInfo]::new($full).Parent; $null -ne $parent; $parent = $parent.Parent) {
        if ($parent.Exists -and ($parent.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Recovery path has a reparse-point ancestor.' }
    }
    $directory = [IO.Directory]::CreateDirectory($full)
    $acl = [Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User, [Security.Principal.SecurityIdentifier]::new('S-1-5-18'))) {
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
    }
    [IO.FileSystemAclExtensions]::SetAccessControl($directory, $acl)
    $full
}

function Save-PtBaselineSession {
    param([Parameter(Mandatory)]$Session, [Parameter(Mandatory)][string]$Phase)
    $Session.Sequence++
    $Session.Phase = $Phase
    $Session.UpdatedUtc = [datetime]::UtcNow.ToString('o')
    $path = Join-Path $Session.Directory ('receipt-{0:D5}.json' -f $Session.Sequence)
    $bytes = [Text.Encoding]::UTF8.GetBytes(($Session | ConvertTo-Json -Depth 50))
    $stream = [IO.File]::Open($path, [IO.FileMode]::CreateNew)
    try { $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
    $Session.PreviousSha256 = (Get-FileHash -LiteralPath $path).Hash
}

function Get-PtBaselineSession {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Directory)
    $previous = ''
    $sequence = 0
    $expectedSchema = $null
    $session = $null
    foreach ($file in @(Get-ChildItem -LiteralPath $Directory -Filter 'receipt-*.json' -File | Sort-Object Name)) {
        $record = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json -Depth 50
        if ($null -eq $expectedSchema) {
            if ($record.Schema -notin @('pt-baseline-session/v1', 'pt-release-comparison-session/v1')) {
                throw 'Invalid or relocated baseline recovery receipt chain.'
            }
            $expectedSchema = $record.Schema
        }
        if ($record.Schema -ne $expectedSchema -or $record.Sequence -ne (++$sequence) -or $record.PreviousSha256 -ne $previous -or $record.Directory -ne [IO.Path]::GetFullPath($Directory)) {
            throw 'Invalid or relocated baseline recovery receipt chain.'
        }
        $previous = (Get-FileHash -LiteralPath $file.FullName).Hash
        $session = $record
    }
    if ($null -eq $session) { throw 'No baseline recovery receipt found.' }
    $session.PreviousSha256 = $previous
    $session
}

function Invoke-PtBaselineInstaller {
    param([Parameter(Mandatory)]$Session, [Parameter(Mandatory)]$Artifact, [ValidateSet('Install', 'Uninstall', 'Repair')][string]$Operation)
    Assert-PtBaselineInstaller $Artifact
    Assert-PtBaselineQuiescent
    if ((Get-PtBaselineBootState).RebootPending) { throw 'A reboot is pending; do not execute another installer.' }
    $Session.InstallationTouched = $true
    $Session.Installer = [pscustomobject]@{ Operation = $Operation; Path = $Artifact.Path; ProcessId = 0; StartTimeUtc = ''; Completed = $false; LaunchFailed = $false; ExitCode = $null }
    Save-PtBaselineSession $Session 'InstallerStarting'
    $log = Join-Path $Session.Directory ("installer-$($Session.Sequence)-$Operation.log")
    $arguments = @("/$($Operation.ToLowerInvariant())", '/quiet', '/norestart', '/log', "`"$log`"")
    if ($Operation -ne 'Uninstall' -and $Session.Plan.Original.Installed) {
        $installFolder = [IO.Path]::GetDirectoryName($Session.Plan.Original.Path)
        if ($installFolder.Contains('"')) { throw 'Invalid original installation directory.' }
        $arguments += "InstallFolder=`"$installFolder`""
    }
    try { $process = Start-Process -FilePath $Artifact.Path -ArgumentList $arguments -PassThru -ErrorAction Stop }
    catch {
        $Session.Installer.LaunchFailed = $true
        $Session.Installer.Completed = $true
        Save-PtBaselineSession $Session 'InstallerLaunchFailed'
        throw
    }
    $Session.Installer.ProcessId = $process.Id
    $Session.Installer.StartTimeUtc = $process.StartTime.ToUniversalTime().ToString('o')
    Save-PtBaselineSession $Session 'InstallerRunning'
    if (-not $process.WaitForExit(600000)) { throw 'Installer is still running; retain recovery and do not launch another installer.' }
    $process.Refresh()
    $afterBoot = Get-PtBaselineBootState
    $Session.RebootRequired = $process.ExitCode -in @(3010, 1641) -or $afterBoot.RebootPending
    $Session.Boot = $afterBoot.Boot
    $Session.Installer.Completed = $true
    $Session.Installer.ExitCode = $process.ExitCode
    Save-PtBaselineSession $Session $(if ($Session.RebootRequired) { 'RebootRequired' } else { 'InstallerCompleted' })
    if ($Session.RebootRequired) {
        throw 'Installer requires a reboot; no automatic reboot or further mutation.'
    }
    if ($process.ExitCode -ne 0) { throw "PowerToys $Operation failed: exit $($process.ExitCode)." }
}

function Get-PtBaselineUninstallAtRiskCredentials {
    <#
    .SYNOPSIS
    Read-only metadata preflight for PasswordVault credentials that UnsetAdvancedPasteAPIKeyCA deletes on full uninstall.
    .NOTES
    Never reads or returns credential passwords. Returns count and SHA-256(Resource + NUL + UserName) fingerprints only.
    #>
    [CmdletBinding()]
    param([scriptblock]$VaultReader)
    $resourcePrefixes = @(
        'https://platform.openai.com/api-keys'
        'https://azure.microsoft.com/products/ai-services/openai-service'
        'https://azure.microsoft.com/products/ai-services/ai-inference'
        'https://console.mistral.ai/account/api-keys'
        'https://ai.google.dev/'
    )
    $usernamePrefixes = @(
        'PowerToys_AdvancedPaste_'
    )
    $entries = if ($VaultReader) {
        @(& $VaultReader)
    } else {
        $ps5Script = @'
$ErrorActionPreference = 'Stop'
$null = [Windows.Security.Credentials.PasswordVault, Windows.Security.Credentials, ContentType = WindowsRuntime]
$vault = [Windows.Security.Credentials.PasswordVault]::new()
try {
    $all = @($vault.RetrieveAll())
} catch {
    if ($_.Exception.HResult -eq -2147023728 -or ($_.Exception.InnerException -and $_.Exception.InnerException.HResult -eq -2147023728)) {
        $all = @()
    } else { throw }
}
$out = foreach ($c in $all) {
    [pscustomobject]@{ Resource = [string]$c.Resource; UserName = [string]$c.UserName }
}
ConvertTo-Json -InputObject @($out) -Compress
'@
        $raw = & powershell.exe -NoProfile -NonInteractive -Command $ps5Script 2>&1
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to enumerate PasswordVault metadata before uninstall: $($raw -join ' ')"
        }
        $jsonText = ($raw | Out-String).Trim()
        if ([string]::IsNullOrWhiteSpace($jsonText)) { @() } else { @($jsonText | ConvertFrom-Json) }
    }

    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $fingerprints = [Collections.Generic.List[string]]::new()
        foreach ($entry in $entries) {
            if ($null -eq $entry) { continue }
            $res = [string]$entry.Resource
            $usr = [string]$entry.UserName
            $matched = $false
            foreach ($p in $resourcePrefixes) {
                if ($res.StartsWith($p, [StringComparison]::Ordinal)) { $matched = $true; break }
            }
            if (-not $matched) {
                foreach ($p in $usernamePrefixes) {
                    if ($usr.StartsWith($p, [StringComparison]::Ordinal)) { $matched = $true; break }
                }
            }
            if ($matched) {
                $bytes = [Text.Encoding]::UTF8.GetBytes("$res`0$usr")
                $hex = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '')
                $fingerprints.Add($hex)
            }
        }
    } finally {
        $sha.Dispose()
    }
    $sorted = @($fingerprints | Sort-Object -Unique)
    [pscustomobject]@{
        Checked      = $true
        Count        = $sorted.Count
        Fingerprints = $sorted
    }
}

function Enter-PtBaselineInstallation {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Plan,
        [Parameter(Mandatory)][string]$Directory,
        [Parameter(Mandatory)][scriptblock]$PreserveState,
        [Parameter(Mandatory)][scriptblock]$Quiesce,
        [Parameter(Mandatory)][scriptblock]$StartRuntime,
        [switch]$AllowInstall,
        [switch]$AllowMachineScope,
        [switch]$AllowCredentialPreservation,
        [scriptblock]$VaultReader
    )
    if ($Plan.Schema -ne 'pt-baseline-plan/v1') { throw 'Invalid baseline plan.' }
    $directoryPath = New-PtBaselinePrivateDirectory $Directory
    $session = [pscustomobject]@{
        Schema = 'pt-baseline-session/v1'; Directory = $directoryPath; Sequence = 0; PreviousSha256 = ''
        Phase = 'Prepared'; UpdatedUtc = ''; Plan = $Plan; BaselineInstaller = $null; OriginalInstaller = $null
        StateReceipt = ''; StateReceiptSha256 = ''; StateTouched = $false; InstallationTouched = $false
        AtRiskCredentials = $null
        Installer = $null; RebootRequired = $false; Boot = ''; Runtime = $null
        Ready = $false; SafeForTarget = $true; Restored = $false; Error = ''
    }
    Save-PtBaselineSession $session 'Prepared'
    try {
        if (-not (Test-PtBaselineInstallationMatch (Get-PtBaselineInstallation) $Plan.Original -Exact)) { throw 'Installation changed after planning.' }
        if ($Plan.SwitchRequired) {
            if (-not $AllowInstall) { throw 'Installation authority was not supplied.' }
            if ($Plan.Baseline.Scope -eq 'PerMachine') {
                $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
                if (-not $AllowMachineScope -or -not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Machine scope requires explicit authority and an already elevated session.' }
            }
            $atRisk = Get-PtBaselineUninstallAtRiskCredentials -VaultReader $VaultReader
            $session.AtRiskCredentials = $atRisk
            if ($atRisk.Count -gt 0 -and -not $AllowCredentialPreservation) {
                throw "Full PowerToys uninstall (during replacement or temporary-baseline removal) triggers UnsetAdvancedPasteAPIKeyCA and would delete $($atRisk.Count) matching PasswordVault credential(s). Refusing baseline switch unless -AllowCredentialPreservation is explicitly authorized and PreserveState/RestoreState/VerifyState preserve and restore those credentials."
            }
            $boot = Get-PtBaselineBootState
            if ($boot.RebootPending) { throw 'Reboot pending before baseline preparation.' }
            $session.Boot = $boot.Boot
            $session.BaselineInstaller = Save-PtBaselineInstaller $Plan.Baseline (Join-Path $directoryPath 'baseline')
            if ($Plan.Original.Installed) {
                $rollback = Resolve-PtBaselineRelease -Version $Plan.Original.Version -Architecture $Plan.Original.Architecture -Scope $Plan.Original.Scope
                $session.OriginalInstaller = Save-PtBaselineInstaller $rollback (Join-Path $directoryPath 'original')
            }
            Save-PtBaselineSession $session 'InstallersVerified'
        }
        $stateDirectory = Join-Path $directoryPath 'state'
        [void][IO.Directory]::CreateDirectory($stateDirectory)
        $receipt = & $PreserveState $stateDirectory
        if ($receipt -isnot [string] -or -not [IO.Path]::GetFullPath($receipt).StartsWith("$stateDirectory\", [StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $receipt -PathType Leaf)) {
            throw 'PreserveState must return one existing immutable receipt file inside the private state directory.'
        }
        $session.StateReceipt = [IO.Path]::GetFullPath($receipt)
        $session.StateReceiptSha256 = (Get-FileHash -LiteralPath $receipt).Hash
        $session.StateTouched = $true
        $session.SafeForTarget = $false
        Save-PtBaselineSession $session 'StatePreserved'
        if ($Plan.SwitchRequired) {
            & $Quiesce $session | Out-Null
            Assert-PtBaselineQuiescent
            if (-not (Test-PtBaselineInstallationMatch (Get-PtBaselineInstallation) $Plan.Original -Exact)) { throw 'Installation changed before replacement.' }
            Assert-PtBaselineInstaller $session.BaselineInstaller
            if ($Plan.Original.Installed) {
                Invoke-PtBaselineInstaller $session $session.OriginalInstaller Uninstall
                if ((Get-PtBaselineInstallation).Installed) { throw 'Original installation remains after uninstall.' }
            }
            Invoke-PtBaselineInstaller $session $session.BaselineInstaller Install
        }
        $installed = Get-PtBaselineInstallation
        if (-not (Test-PtBaselineInstallationMatch $installed $Plan.Baseline)) { throw 'Actual installation does not match the selected baseline.' }
        $runtimeId = & $StartRuntime $session
        $session.Runtime = Confirm-PtBaselineRuntime -Installation $installed -ProcessId $runtimeId
        $session.Ready = $true
        Save-PtBaselineSession $session 'Ready'
    }
    catch {
        $session.Error = $_.Exception.Message
        Save-PtBaselineSession $session $(if ($session.SafeForTarget) { 'Unavailable' } else { 'RecoveryRequired' })
    }
    $session
}

function ConvertTo-PtBaselineUtcTimestamp {
    param([Parameter(Mandatory)]$Value)
    if ($Value -is [DateTimeOffset]) { return $Value.ToUniversalTime() }
    if ($Value -is [DateTime]) {
        $utc = if ($Value.Kind -eq [DateTimeKind]::Unspecified) {
            [DateTime]::SpecifyKind($Value, [DateTimeKind]::Utc)
        } else { $Value.ToUniversalTime() }
        return [DateTimeOffset]::new($utc)
    }
    return [DateTimeOffset]::Parse(
        [string]$Value,
        [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::RoundtripKind
    ).ToUniversalTime()
}

function Restore-PtBaselineInstallation {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Directory,
        [Parameter(Mandatory)][scriptblock]$Quiesce,
        [Parameter(Mandatory)][scriptblock]$RestoreState,
        [Parameter(Mandatory)][scriptblock]$VerifyState,
        [scriptblock]$VaultReader
    )
    $session = Get-PtBaselineSession $Directory
    if ($session.Schema -ne 'pt-baseline-session/v1') { throw 'Use Complete-PtReleaseComparison for release-comparison recovery sessions.' }
    try {
        if ($session.Restored) {
            if (-not (Test-PtBaselineInstallationMatch (Get-PtBaselineInstallation) $session.Plan.Original -Exact)) { throw 'Original installation changed after restoration.' }
            return $session
        }
        if (-not $session.StateTouched) { return $session }
        if ((Get-FileHash -LiteralPath $session.StateReceipt).Hash -ne $session.StateReceiptSha256) { throw 'Private original-state receipt changed.' }
        if ($session.Installer -and -not $session.Installer.Completed) { throw 'Interrupted installer has no recorded exit status; explicit recovery is required.' }
        if ($session.RebootRequired) {
            $boot = Get-PtBaselineBootState
            $currentBoot = ConvertTo-PtBaselineUtcTimestamp $boot.Boot
            $savedBoot = ConvertTo-PtBaselineUtcTimestamp $session.Boot
            if ($currentBoot -le $savedBoot -or $boot.RebootPending) { throw 'Required reboot has not completed; recovery remains pending.' }
            $session.RebootRequired = $false
        }
        if ($session.InstallationTouched) {
            if ($session.Plan.Original.Installed) { Assert-PtBaselineInstaller $session.OriginalInstaller }
            Assert-PtBaselineInstaller $session.BaselineInstaller
            & $Quiesce $session | Out-Null
            Assert-PtBaselineQuiescent
            $current = Get-PtBaselineInstallation
            if ($current.Installed -and -not (Test-PtBaselineInstallationMatch $current $session.Plan.Original)) {
                if (-not (Test-PtBaselineInstallationMatch $current $session.Plan.Baseline)) { throw 'Unexpected installation appeared; refuse to uninstall it.' }
                Invoke-PtBaselineInstaller $session $session.BaselineInstaller Uninstall
                $current = Get-PtBaselineInstallation
                if ($current.Installed) { throw 'Baseline remains after uninstall.' }
            }
            if ($session.Plan.Original.Installed) {
                $operation = if ($current.Installed) { 'Repair' } else { 'Install' }
                Invoke-PtBaselineInstaller $session $session.OriginalInstaller $operation
            }
        }
        if (-not (Test-PtBaselineInstallationMatch (Get-PtBaselineInstallation) $session.Plan.Original -Exact)) { throw 'Original installation identity was not restored.' }
        & $RestoreState $session.StateReceipt $session | Out-Null
        $verified = & $VerifyState $session.StateReceipt $session
        if ($verified -isnot [bool] -or -not $verified) { throw 'Original configuration/runtime restoration was not independently verified.' }
        if ($session.PSObject.Properties['AtRiskCredentials'] -and $session.AtRiskCredentials -and $session.AtRiskCredentials.Count -gt 0) {
            $afterVault = Get-PtBaselineUninstallAtRiskCredentials -VaultReader $VaultReader
            $afterSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            foreach ($fp in @($afterVault.Fingerprints)) { [void]$afterSet.Add([string]$fp) }
            $missing = @($session.AtRiskCredentials.Fingerprints | Where-Object { -not $afterSet.Contains([string]$_) })
            if ($missing.Count -gt 0) {
                throw "Independent PasswordVault verification failed after baseline restoration: $($missing.Count) of $($session.AtRiskCredentials.Count) at-risk credential(s) were not restored."
            }
        }
        $session.Ready = $false
        $session.Restored = $true
        $session.SafeForTarget = $true
        Save-PtBaselineSession $session 'Restored'
    }
    catch {
        $session.Error = $_.Exception.Message
        $session.SafeForTarget = $false
        Save-PtBaselineSession $session 'RecoveryRequired'
    }
    $session
}

function Invoke-PtBaselineComparison {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][scriptblock]$AcquirePlan,
        [Parameter(Mandatory)][string]$Directory,
        [Parameter(Mandatory)][scriptblock]$PreserveState,
        [Parameter(Mandatory)][scriptblock]$Quiesce,
        [Parameter(Mandatory)][scriptblock]$StartRuntime,
        [Parameter(Mandatory)][scriptblock]$CaptureBaseline,
        [Parameter(Mandatory)][scriptblock]$RestoreState,
        [Parameter(Mandatory)][scriptblock]$VerifyState,
        [Parameter(Mandatory)][scriptblock]$CaptureTarget,
        [switch]$AllowInstall,
        [switch]$AllowMachineScope,
        [switch]$AllowCredentialPreservation,
        [scriptblock]$VaultReader
    )
    $session = $null
    $directoryExisted = Test-Path -LiteralPath $Directory
    $result = [ordered]@{ BaselineStatus = 'Unavailable'; Baseline = $null; BaselineError = ''; Recovery = $null; TargetExecuted = $false; Target = $null; TargetError = '' }
    try {
        if ($directoryExisted) { throw 'Comparison requires a new recovery directory; an existing session will not be adopted.' }
        $plan = & $AcquirePlan
        $session = Enter-PtBaselineInstallation -Plan $plan -Directory $Directory -PreserveState $PreserveState -Quiesce $Quiesce -StartRuntime $StartRuntime -AllowInstall:$AllowInstall -AllowMachineScope:$AllowMachineScope -AllowCredentialPreservation:$AllowCredentialPreservation -VaultReader $VaultReader
        if ($session.Ready) {
            $baseline = & $CaptureBaseline $session
            if ($baseline.Status -notin @('Reproduced', 'NotReproduced', 'Unavailable')) { throw 'Baseline capture must return Reproduced, NotReproduced or Unavailable.' }
            $result.BaselineStatus = $baseline.Status
            $result.Baseline = $baseline
        }
        else { $result.BaselineError = $session.Error }
    }
    catch { $result.BaselineError = $_.Exception.Message }
    finally {
        # Recover from a controller exception after a durable checkpoint, too.
        if (-not $directoryExisted -and (Test-Path -LiteralPath (Join-Path $Directory 'receipt-00001.json'))) {
            try { $result.Recovery = Restore-PtBaselineInstallation -Directory $Directory -Quiesce $Quiesce -RestoreState $RestoreState -VerifyState $VerifyState -VaultReader $VaultReader }
            catch { $result.Recovery = [pscustomobject]@{ SafeForTarget = $false; Error = $_.Exception.Message; Directory = $Directory } }
            $session = $result.Recovery
        }
    }
    if ($null -eq $session -or $session.SafeForTarget) {
        $result.TargetExecuted = $true
        try { $result.Target = & $CaptureTarget ([pscustomobject]$result) }
        catch { $result.TargetError = $_.Exception.Message }
    }
    [pscustomobject]$result
}

function New-PtReleaseComparisonPlan {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Baseline,
        [Parameter(Mandatory)]$Target,
        $OriginalSelection = $null,
        [ValidateSet('RestoreOriginal', 'KeepTarget')][string]$PostRunAction = 'RestoreOriginal',
        [switch]$ForceCleanTargetInstall
    )
    if ($Baseline.Scope -ne $Target.Scope) { throw 'Baseline and Target must use the same installation scope.' }
    if ($Baseline.Architecture -ne $Target.Architecture) { throw 'Baseline and Target must use the same architecture.' }
    $baselineVer = [version](ConvertTo-PtBaselineVersion $Baseline.Version)
    $targetVer = [version](ConvertTo-PtBaselineVersion $Target.Version)
    if ($baselineVer -eq $targetVer) { throw 'Baseline and Target must be distinct PowerToys versions.' }

    $original = Get-PtBaselineInstallation
    if ($original.Installed -and $original.Scope -ne $Baseline.Scope) { throw 'Cross-scope switching is not supported; select the existing scope.' }
    if ($original.Installed -and $original.Architecture -ne $Baseline.Architecture) { throw 'Cross-architecture switching is not supported; select the existing architecture.' }
    if ($null -ne $OriginalSelection) {
        if (-not $original.Installed) { throw 'OriginalSelection was provided but no PowerToys installation is present.' }
        if (-not (Test-PtBaselineInstallationMatch $original $OriginalSelection)) { throw 'OriginalSelection does not match the currently installed PowerToys version, scope, or architecture.' }
    }

    $originalMatchesBaseline = [bool]($original.Installed -and (Test-PtBaselineInstallationMatch $original $Baseline))
    $originalMatchesTarget = [bool]($original.Installed -and (Test-PtBaselineInstallationMatch $original $Target))
    $switchToBaselineRequired = -not $originalMatchesBaseline
    $targetUpgradeInPlace = (-not $ForceCleanTargetInstall) -and ($targetVer -gt $baselineVer)
    $uninstallPlanned = [bool](
        ($switchToBaselineRequired -and $original.Installed) -or
        (-not $targetUpgradeInPlace) -or
        ($PostRunAction -eq 'RestoreOriginal' -and (-not $original.Installed -or -not $originalMatchesTarget))
    )

    [pscustomobject]@{
        Schema                   = 'pt-release-comparison-plan/v1'
        Original                 = $original
        OriginalSelection        = $OriginalSelection
        Baseline                 = $Baseline
        Target                   = $Target
        PostRunAction            = $PostRunAction
        SwitchToBaselineRequired = $switchToBaselineRequired
        TargetUpgradeInPlace     = $targetUpgradeInPlace
        OriginalMatchesBaseline  = $originalMatchesBaseline
        OriginalMatchesTarget    = $originalMatchesTarget
        UninstallPlanned         = $uninstallPlanned
        CreatedUtc               = [datetime]::UtcNow.ToString('o')
    }
}

function Assert-PtBaselineRollbackMaterial {
    param(
        [Parameter(Mandatory)]$Installation,
        [Parameter(Mandatory)]$Installer,
        [string]$ExpectedRunnerSha256 = ''
    )
    if (-not $Installation.Installed) { return }
    Assert-PtBaselineInstaller $Installer
    if ([string]::IsNullOrWhiteSpace($Installation.Path) -or -not [IO.File]::Exists($Installation.Path)) {
        throw 'Cannot verify rollback material: installed Runner executable is missing.'
    }
    $sig = Get-AuthenticodeSignature -LiteralPath $Installation.Path
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch '(?:^|,\s*)O=Microsoft Corporation(?:,|$)') {
        throw 'Installed PowerToys executable is not validly Microsoft-signed (locally rebuilt or sideloaded); cached official installer cannot reproduce exact original binaries. Refusing uninstall.'
    }
    if (-not [string]::IsNullOrWhiteSpace($ExpectedRunnerSha256)) {
        if ($ExpectedRunnerSha256 -notmatch '^[0-9A-Fa-f]{64}$') { throw 'ExpectedRunnerSha256 must be a 64-character hexadecimal SHA-256.' }
        if ($Installation.Sha256 -ine $ExpectedRunnerSha256) {
            throw 'Installed Runner SHA-256 does not match the expected rollback identity; refusing uninstall.'
        }
    }
}

function Assert-PtBaselineTargetProvenance {
    param(
        [Parameter(Mandatory)]$Installation,
        [Parameter(Mandatory)]$Target,
        [string]$ExpectedRunnerSha256 = ''
    )
    if (-not $Installation.Installed -or -not (Test-PtBaselineInstallationMatch $Installation $Target)) {
        throw 'BLOCKED: Installed PowerToys does not match the selected target version, scope, and architecture.'
    }
    if ([string]::IsNullOrWhiteSpace($ExpectedRunnerSha256)) {
        throw 'BLOCKED: Pre-installed same-version target lacks verified provenance; supply authenticated payload/deployment-receipt -TargetRunnerSha256 or execute the validated target installer.'
    }
    if ($ExpectedRunnerSha256 -notmatch '^[0-9A-Fa-f]{64}$') {
        throw 'TargetRunnerSha256 must be a 64-character hexadecimal SHA-256.'
    }
    if ([string]::IsNullOrWhiteSpace($Installation.Path) -or -not [IO.File]::Exists($Installation.Path)) {
        throw 'BLOCKED: Target Runner executable path is missing.'
    }
    $sig = Get-AuthenticodeSignature -LiteralPath $Installation.Path
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch '(?:^|,\s*)O=Microsoft Corporation(?:,|$)') {
        throw 'BLOCKED: Pre-installed target Runner does not carry a valid Microsoft Corporation Authenticode signature.'
    }
    if ($Installation.Sha256 -ine $ExpectedRunnerSha256) {
        throw 'BLOCKED: Pre-installed target Runner SHA-256 does not match the verified target provenance digest.'
    }
}

function Assert-PtBaselinePreinstalledProvenance {
    param(
        [Parameter(Mandatory)]$Installation,
        [Parameter(Mandatory)]$Baseline,
        [string]$ExpectedRunnerSha256 = ''
    )
    if (-not $Installation.Installed -or -not (Test-PtBaselineInstallationMatch $Installation $Baseline)) {
        throw 'Installed PowerToys does not match the selected baseline version, scope, and architecture.'
    }
    if ([string]::IsNullOrWhiteSpace($Installation.Path) -or -not [IO.File]::Exists($Installation.Path)) {
        throw 'Pre-installed baseline Runner executable path is missing.'
    }
    $sig = Get-AuthenticodeSignature -LiteralPath $Installation.Path
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch '(?:^|,\s*)O=Microsoft Corporation(?:,|$)') {
        throw 'Pre-installed baseline Runner does not carry a valid Microsoft Corporation Authenticode signature; cannot certify BEFORE provenance.'
    }
    if (-not [string]::IsNullOrWhiteSpace($ExpectedRunnerSha256)) {
        if ($ExpectedRunnerSha256 -notmatch '^[0-9A-Fa-f]{64}$') {
            throw 'BaselineRunnerSha256 must be a 64-character hexadecimal SHA-256.'
        }
        if ($Installation.Sha256 -ine $ExpectedRunnerSha256) {
            throw 'Pre-installed baseline Runner SHA-256 does not match the verified baseline provenance digest.'
        }
    }
}

function Get-PtBaselineVaultWitnessMap {
    param(
        [Parameter(Mandatory)][byte[]]$Key,
        [scriptblock]$VaultReader
    )
    $resourcePrefixes = @(
        'https://platform.openai.com/api-keys'
        'https://azure.microsoft.com/products/ai-services/openai-service'
        'https://azure.microsoft.com/products/ai-services/ai-inference'
        'https://console.mistral.ai/account/api-keys'
        'https://ai.google.dev/'
    )
    $usernamePrefixes = @('PowerToys_AdvancedPaste_')
    $hmac = [Security.Cryptography.HMACSHA256]::new($Key)
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        if ($VaultReader) {
            $entries = @(& $VaultReader)
            $map = [ordered]@{}
            foreach ($e in $entries) {
                if ($null -eq $e) { continue }
                $res = [string]$e.Resource
                $usr = [string]$e.UserName
                $hit = $false
                foreach ($p in $usernamePrefixes) { if ($usr.StartsWith($p, [StringComparison]::Ordinal)) { $hit = $true; break } }
                if (-not $hit) {
                    foreach ($p in $resourcePrefixes) { if ($res.StartsWith($p, [StringComparison]::Ordinal)) { $hit = $true; break } }
                }
                if ($hit) {
                    if (-not ($e.PSObject.Properties['Password'] -or ($e -is [Collections.IDictionary] -and $e.Contains('Password')))) {
                        throw 'Custom VaultReader entries require a Password property to compute a secret-value rotation witness when -AllowCredentialPreservation is active.'
                    }
                    $fp = [BitConverter]::ToString($sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes("$res`0$usr"))).Replace('-', '')
                    $pwd = [string]$e.Password
                    $digest = [BitConverter]::ToString($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes("$res`0$usr`0$pwd"))).Replace('-', '')
                    $map[$fp] = $digest
                }
            }
            return $map
        }
        $ps5Witness = @'
$ErrorActionPreference = 'Stop'
$keyHex = [Console]::In.ReadLine()
if ([string]::IsNullOrWhiteSpace($keyHex)) { throw 'Missing witness key on stdin.' }
$keyBytes = [byte[]]::new($keyHex.Length / 2)
for ($i = 0; $i -lt $keyBytes.Length; $i++) { $keyBytes[$i] = [Convert]::ToByte($keyHex.Substring($i * 2, 2), 16) }
$null = [Windows.Security.Credentials.PasswordVault, Windows.Security.Credentials, ContentType = WindowsRuntime]
$vault = [Windows.Security.Credentials.PasswordVault]::new()
try { $all = @($vault.RetrieveAll()) } catch {
    if ($_.Exception.HResult -eq -2147023728 -or ($_.Exception.InnerException -and $_.Exception.InnerException.HResult -eq -2147023728)) { $all = @() } else { throw }
}
$resPrefixes = @('https://platform.openai.com/api-keys','https://azure.microsoft.com/products/ai-services/openai-service','https://azure.microsoft.com/products/ai-services/ai-inference','https://console.mistral.ai/account/api-keys','https://ai.google.dev/')
$usrPrefixes = @('PowerToys_AdvancedPaste_')
$map = [ordered]@{}
$hmac = [Security.Cryptography.HMACSHA256]::new($keyBytes)
$sha = [Security.Cryptography.SHA256]::Create()
try {
    foreach ($c in $all) {
        $res = [string]$c.Resource; $usr = [string]$c.UserName
        $hit = $false
        foreach ($p in $usrPrefixes) { if ($usr.StartsWith($p, [StringComparison]::Ordinal)) { $hit = $true; break } }
        if (-not $hit) { foreach ($p in $resPrefixes) { if ($res.StartsWith($p, [StringComparison]::Ordinal)) { $hit = $true; break } } }
        if ($hit) {
            $c.RetrievePassword()
            $fp = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes("$res`0$usr"))).Replace('-', '')
            $dg = [BitConverter]::ToString($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes("$res`0$usr`0$([string]$c.Password)"))).Replace('-', '')
            $map[$fp] = $dg
        }
    }
    ConvertTo-Json -InputObject $map -Compress
} finally {
    $hmac.Dispose()
    $sha.Dispose()
    [Array]::Clear($keyBytes, 0, $keyBytes.Length)
}
'@
        $keyHex = [BitConverter]::ToString($Key).Replace('-', '')
        $psi = [Diagnostics.ProcessStartInfo]::new('powershell.exe')
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardInput = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        [void]$psi.ArgumentList.Add('-NoProfile')
        [void]$psi.ArgumentList.Add('-NonInteractive')
        [void]$psi.ArgumentList.Add('-Command')
        [void]$psi.ArgumentList.Add($ps5Witness)
        $proc = [Diagnostics.Process]::Start($psi)
        try {
            $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
            $stderrTask = $proc.StandardError.ReadToEndAsync()
            $proc.StandardInput.WriteLine($keyHex)
            $proc.StandardInput.Close()
            if (-not $proc.WaitForExit(30000)) {
                try { $proc.Kill($true); $proc.WaitForExit(5000) | Out-Null } catch {}
                throw 'Timed out after 30s waiting for PasswordVault secret witness process.'
            }
            $stdout = $stdoutTask.GetAwaiter().GetResult().Trim()
            $stderr = $stderrTask.GetAwaiter().GetResult().Trim()
            if ($proc.ExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($stdout)) {
                throw "Failed to compute private PasswordVault secret witness: $stderr"
            }
            $parsed = $stdout | ConvertFrom-Json
            $map = [ordered]@{}
            foreach ($prop in $parsed.PSObject.Properties) { $map[[string]$prop.Name] = [string]$prop.Value }
            return $map
        } finally {
            $proc.Dispose()
        }
    } finally {
        $hmac.Dispose()
        $sha256.Dispose()
    }
}

function Save-PtBaselineVaultWitness {
    param(
        [Parameter(Mandatory)]$Session,
        [Parameter(Mandatory)][string]$StateDirectory,
        [scriptblock]$VaultReader
    )
    Add-Type -AssemblyName System.Security -ErrorAction Stop
    $key = [Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
    try {
        $entriesMap = Get-PtBaselineVaultWitnessMap -Key $key -VaultReader $VaultReader
        $plainJson = ([ordered]@{
            Schema    = 'pt-vault-witness/v2'
            KeyBase64 = [Convert]::ToBase64String($key)
            Entries   = $entriesMap
        } | ConvertTo-Json -Depth 4 -Compress)
        $plainBytes = [Text.Encoding]::UTF8.GetBytes($plainJson)
        $protected = [Security.Cryptography.ProtectedData]::Protect($plainBytes, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
        [Array]::Clear($plainBytes, 0, $plainBytes.Length)
        $witnessPath = Join-Path $StateDirectory 'vault-witness.dpapi'
        [IO.File]::WriteAllBytes($witnessPath, $protected)
        $Session | Add-Member -Force -NotePropertyName VaultWitnessPath -NotePropertyValue ([IO.Path]::GetFullPath($witnessPath))
        $Session | Add-Member -Force -NotePropertyName VaultWitnessSha256 -NotePropertyValue (Get-FileHash -LiteralPath $witnessPath -Algorithm SHA256).Hash
    } finally {
        [Array]::Clear($key, 0, $key.Length)
    }
}

function Assert-PtBaselineVaultSafeForUninstall {
    param(
        [Parameter(Mandatory)]$Session,
        [scriptblock]$VaultReader,
        [string]$Context = 'uninstall'
    )
    $live = Get-PtBaselineUninstallAtRiskCredentials -VaultReader $VaultReader
    if ($live.Count -le 0) { return $live }
    if (-not $Session.CredentialPreservationAuthorized) {
        throw "Refusing $Context because $($live.Count) at-risk PasswordVault credential(s) are currently present without -AllowCredentialPreservation."
    }
    $covered = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    if ($Session.PSObject.Properties['AtRiskCredentials'] -and $Session.AtRiskCredentials -and $Session.AtRiskCredentials.Fingerprints) {
        foreach ($fp in @($Session.AtRiskCredentials.Fingerprints)) { [void]$covered.Add([string]$fp) }
    }
    $uncovered = @($live.Fingerprints | Where-Object { -not $covered.Contains([string]$_) })
    if ($uncovered.Count -gt 0) {
        throw "Refusing $Context because $($uncovered.Count) at-risk PasswordVault credential(s) were added after PreserveState and are not covered by the preservation receipt."
    }
    # Validate per-credential keyed HMAC witnesses so unchanged surviving subsets after partial deletion pass,
    # while any rotated or newly added credential is rejected before uninstall.
    $wPath = if ($Session.PSObject.Properties['VaultWitnessPath']) { [string]$Session.VaultWitnessPath } else { '' }
    $wSha  = if ($Session.PSObject.Properties['VaultWitnessSha256']) { [string]$Session.VaultWitnessSha256 } else { '' }
    if ([string]::IsNullOrWhiteSpace($wPath) -or [string]::IsNullOrWhiteSpace($wSha) -or -not [IO.File]::Exists($wPath)) {
        throw "Refusing $Context because the private DPAPI PasswordVault secret-value witness is missing."
    }
    if ((Get-FileHash -LiteralPath $wPath -Algorithm SHA256).Hash -ine $wSha) {
        throw "Refusing $Context because the private PasswordVault secret-value witness was modified."
    }
    Add-Type -AssemblyName System.Security -ErrorAction Stop
    $protected = [IO.File]::ReadAllBytes($wPath)
    $plainBytes = [Security.Cryptography.ProtectedData]::Unprotect($protected, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
    $key = $null
    try {
        $witness = ([Text.Encoding]::UTF8.GetString($plainBytes) | ConvertFrom-Json)
        $key = [Convert]::FromBase64String([string]$witness.KeyBase64)
        $liveMap = Get-PtBaselineVaultWitnessMap -Key $key -VaultReader $VaultReader
        foreach ($fp in $liveMap.Keys) {
            $savedProp = $witness.Entries.PSObject.Properties[$fp]
            if ($null -eq $savedProp) {
                throw "Refusing $Context because a live at-risk PasswordVault credential has no matching preservation witness."
            }
            $expectedBytes = [Text.Encoding]::ASCII.GetBytes(([string]$savedProp.Value).ToUpperInvariant())
            $actualBytes = [Text.Encoding]::ASCII.GetBytes(([string]$liveMap[$fp]).ToUpperInvariant())
            if (-not [Security.Cryptography.CryptographicOperations]::FixedTimeEquals($expectedBytes, $actualBytes)) {
                throw "Refusing $Context because at-risk PasswordVault secret value(s) changed or rotated after PreserveState and are not covered by the preservation receipt."
            }
        }
    } finally {
        [Array]::Clear($plainBytes, 0, $plainBytes.Length)
        if ($null -ne $key) { [Array]::Clear($key, 0, $key.Length) }
    }
    return $live
}

function Enter-PtReleaseComparisonBaseline {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Plan,
        [Parameter(Mandatory)][string]$Directory,
        [Parameter(Mandatory)][scriptblock]$PreserveState,
        [Parameter(Mandatory)][scriptblock]$Quiesce,
        [Parameter(Mandatory)][scriptblock]$StartRuntime,
        [switch]$AllowInstall,
        [switch]$AllowMachineScope,
        [switch]$AllowCredentialPreservation,
        [scriptblock]$VaultReader,
        [string]$OriginalRunnerSha256 = '',
        [string]$BaselineRunnerSha256 = ''
    )
    if ($Plan.Schema -ne 'pt-release-comparison-plan/v1') { throw 'Invalid release comparison plan.' }
    $directoryPath = New-PtBaselinePrivateDirectory $Directory
    $session = [pscustomobject]@{
        Schema                           = 'pt-release-comparison-session/v1'
        Directory                        = $directoryPath
        Sequence                         = 0
        PreviousSha256                   = ''
        Phase                            = 'Prepared'
        UpdatedUtc                       = ''
        Plan                             = $Plan
        BaselineInstaller                = $null
        TargetInstaller                  = $null
        OriginalInstaller                = $null
        StateReceipt                     = ''
        StateReceiptSha256               = ''
        StateTouched                     = $false
        InstallationTouched              = $false
        BaselineInstalled                = $false
        TargetInstalledBySession         = $false
        AtRiskCredentials                = $null
        VaultWitnessPath                 = ''
        VaultWitnessSha256               = ''
        CredentialPreservationAuthorized = [bool]$AllowCredentialPreservation
        Installer                        = $null
        RebootRequired                   = $false
        Boot                             = ''
        BaselineRuntime                  = $null
        TargetRuntime                    = $null
        Runtime                          = $null
        BaselineReady                    = $false
        TargetReady                      = $false
        TargetCompleted                  = $false
        Ready                            = $false
        SafeForTarget                    = $true
        Restored                         = $false
        FinalInstallation                = ''
        Error                            = ''
    }
    Save-PtBaselineSession $session 'Prepared'
    try {
        if (-not (Test-PtBaselineInstallationMatch (Get-PtBaselineInstallation) $Plan.Original -Exact)) { throw 'Installation changed after planning.' }
        if (-not $AllowInstall) { throw 'Installation authority was not supplied.' }
        if ($Plan.Baseline.Scope -eq 'PerMachine') {
            $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
            if (-not $AllowMachineScope -or -not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
                throw 'Machine scope requires explicit authority and an already elevated session.'
            }
        }
        $atRisk = Get-PtBaselineUninstallAtRiskCredentials -VaultReader $VaultReader
        $session.AtRiskCredentials = $atRisk
        if ($Plan.UninstallPlanned -and $atRisk.Count -gt 0 -and -not $AllowCredentialPreservation) {
            throw "Full PowerToys uninstall triggers UnsetAdvancedPasteAPIKeyCA and would delete $($atRisk.Count) matching PasswordVault credential(s). Refusing release comparison unless -AllowCredentialPreservation is explicitly authorized and PreserveState/RestoreState/VerifyState preserve and restore those credentials."
        }
        $boot = Get-PtBaselineBootState
        if ($boot.RebootPending) { throw 'Reboot pending before release comparison preparation.' }
        $session.Boot = $boot.Boot

        $session.BaselineInstaller = Save-PtBaselineInstaller $Plan.Baseline (Join-Path $directoryPath 'baseline')
        $session.TargetInstaller = Save-PtBaselineInstaller $Plan.Target (Join-Path $directoryPath 'target')
        if ($Plan.Original.Installed) {
            if ($null -ne $Plan.OriginalSelection) {
                $session.OriginalInstaller = Save-PtBaselineInstaller $Plan.OriginalSelection (Join-Path $directoryPath 'original')
            }
            elseif ($Plan.OriginalMatchesBaseline) {
                $session.OriginalInstaller = $session.BaselineInstaller
            }
            elseif ($Plan.OriginalMatchesTarget) {
                $session.OriginalInstaller = $session.TargetInstaller
            }
            else {
                $rollback = Resolve-PtBaselineRelease -Version $Plan.Original.Version -Architecture $Plan.Original.Architecture -Scope $Plan.Original.Scope
                $session.OriginalInstaller = Save-PtBaselineInstaller $rollback (Join-Path $directoryPath 'original')
            }
            if ($Plan.SwitchToBaselineRequired -or $Plan.UninstallPlanned) {
                Assert-PtBaselineRollbackMaterial -Installation $Plan.Original -Installer $session.OriginalInstaller -ExpectedRunnerSha256 $OriginalRunnerSha256
            }
        }
        Save-PtBaselineSession $session 'InstallersVerified'

        $stateDirectory = Join-Path $directoryPath 'state'
        [void][IO.Directory]::CreateDirectory($stateDirectory)
        if ($session.CredentialPreservationAuthorized -and $session.AtRiskCredentials -and $session.AtRiskCredentials.Count -gt 0) {
            Save-PtBaselineVaultWitness -Session $session -StateDirectory $stateDirectory -VaultReader $VaultReader
        }
        $receipt = & $PreserveState $stateDirectory
        if ($receipt -isnot [string] -or -not [IO.Path]::GetFullPath($receipt).StartsWith("$stateDirectory\", [StringComparison]::OrdinalIgnoreCase) -or -not [IO.File]::Exists($receipt)) {
            throw 'PreserveState must return one existing immutable receipt file inside the private state directory.'
        }
        $session.StateReceipt = [IO.Path]::GetFullPath($receipt)
        $session.StateReceiptSha256 = (Get-FileHash -LiteralPath $receipt).Hash
        if ($session.CredentialPreservationAuthorized -and $session.AtRiskCredentials -and $session.AtRiskCredentials.Count -gt 0) {
            Assert-PtBaselineVaultSafeForUninstall -Session $session -VaultReader $VaultReader -Context 'post-PreserveState witness check' | Out-Null
        }
        $session.StateTouched = $true
        $session.SafeForTarget = $false
        Save-PtBaselineSession $session 'StatePreserved'

        if ($Plan.SwitchToBaselineRequired) {
            & $Quiesce $session | Out-Null
            Assert-PtBaselineQuiescent
            if (-not (Test-PtBaselineInstallationMatch (Get-PtBaselineInstallation) $Plan.Original -Exact)) { throw 'Installation changed before baseline replacement.' }
            Assert-PtBaselineInstaller $session.BaselineInstaller
            if ($Plan.Original.Installed) {
                Assert-PtBaselineVaultSafeForUninstall -Session $session -VaultReader $VaultReader -Context 'baseline switch uninstall' | Out-Null
                Assert-PtBaselineRollbackMaterial -Installation $Plan.Original -Installer $session.OriginalInstaller -ExpectedRunnerSha256 $OriginalRunnerSha256
                Invoke-PtBaselineInstaller $session $session.OriginalInstaller Uninstall
                if ((Get-PtBaselineInstallation).Installed) { throw 'Original installation remains after uninstall.' }
            }
            Invoke-PtBaselineInstaller $session $session.BaselineInstaller Install
        }
        $installed = Get-PtBaselineInstallation
        if (-not (Test-PtBaselineInstallationMatch $installed $Plan.Baseline)) { throw 'Actual installation does not match the selected baseline.' }
        $session.BaselineInstalled = $true
        Save-PtBaselineSession $session 'BaselineInstalled'
        if (-not $Plan.SwitchToBaselineRequired) {
            Assert-PtBaselinePreinstalledProvenance -Installation $installed -Baseline $Plan.Baseline -ExpectedRunnerSha256 $BaselineRunnerSha256
        }
        $runtimeId = & $StartRuntime $session
        $session.BaselineRuntime = Confirm-PtBaselineRuntime -Installation $installed -ProcessId $runtimeId
        $session.Runtime = $session.BaselineRuntime
        $session.BaselineReady = $true
        $session.Ready = $true
        Save-PtBaselineSession $session 'BaselineReady'
    }
    catch {
        $session.Error = $_.Exception.Message
        Save-PtBaselineSession $session $(if ($session.SafeForTarget) { 'Unavailable' } else { 'RecoveryRequired' })
    }
    $session
}

function Step-PtReleaseComparisonTarget {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Directory,
        [Parameter(Mandatory)][scriptblock]$Quiesce,
        [Parameter(Mandatory)][scriptblock]$StartRuntime,
        [scriptblock]$VaultReader,
        [string]$TargetRunnerSha256 = ''
    )
    $session = Get-PtBaselineSession $Directory
    if ($session.Schema -ne 'pt-release-comparison-session/v1') { throw 'Expected a pt-release-comparison-session/v1 recovery session.' }
    try {
        if ($session.Restored) { throw 'Release comparison session is already completed or restored.' }
        if (-not $session.StateTouched) { throw 'State has not been preserved; cannot upgrade to target.' }
        if ((Get-FileHash -LiteralPath $session.StateReceipt).Hash -ne $session.StateReceiptSha256) { throw 'Private original-state receipt changed.' }
        if ($session.Installer -and -not $session.Installer.Completed) { throw 'Interrupted installer has no recorded exit status; explicit recovery is required.' }
        if ($session.RebootRequired -or (Get-PtBaselineBootState).RebootPending) { throw 'A reboot is pending; do not upgrade to target.' }

        Assert-PtBaselineInstaller $session.TargetInstaller
        $current = Get-PtBaselineInstallation
        if (-not (Test-PtBaselineInstallationMatch $current $session.Plan.Target)) {
            if (-not (Test-PtBaselineInstallationMatch $current $session.Plan.Baseline)) {
                throw 'Current installation matches neither Baseline nor Target; refuse target upgrade.'
            }
            & $Quiesce $session | Out-Null
            Assert-PtBaselineQuiescent
            if ($session.Plan.TargetUpgradeInPlace) {
                Invoke-PtBaselineInstaller $session $session.TargetInstaller Install
                $session.TargetInstalledBySession = $true
            }
            else {
                Assert-PtBaselineVaultSafeForUninstall -Session $session -VaultReader $VaultReader -Context 'baseline uninstall before target install' | Out-Null
                Assert-PtBaselineInstaller $session.BaselineInstaller
                Invoke-PtBaselineInstaller $session $session.BaselineInstaller Uninstall
                if ((Get-PtBaselineInstallation).Installed) { throw 'Baseline installation remains after uninstall before target install.' }
                Invoke-PtBaselineInstaller $session $session.TargetInstaller Install
                $session.TargetInstalledBySession = $true
            }
        }
        elseif (-not ($session.PSObject.Properties['TargetInstalledBySession'] -and [bool]$session.TargetInstalledBySession)) {
            Assert-PtBaselineTargetProvenance -Installation $current -Target $session.Plan.Target -ExpectedRunnerSha256 $TargetRunnerSha256
        }
        $installed = Get-PtBaselineInstallation
        if (-not (Test-PtBaselineInstallationMatch $installed $session.Plan.Target)) { throw 'Actual installation does not match the selected target.' }
        $runtimeId = & $StartRuntime $session
        $session.TargetRuntime = Confirm-PtBaselineRuntime -Installation $installed -ProcessId $runtimeId
        $session.Runtime = $session.TargetRuntime
        $session.BaselineReady = $false
        $session.TargetReady = $true
        $session.Ready = $true
        Save-PtBaselineSession $session 'TargetReady'
    }
    catch {
        $session.Error = $_.Exception.Message
        $session.TargetReady = $false
        $session.Ready = $false
        Save-PtBaselineSession $session 'RecoveryRequired'
    }
    $session
}

function Complete-PtReleaseComparison {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Directory,
        [Parameter(Mandatory)][scriptblock]$Quiesce,
        [Parameter(Mandatory)][scriptblock]$RestoreState,
        [Parameter(Mandatory)][scriptblock]$VerifyState,
        [scriptblock]$VaultReader
    )
    $session = Get-PtBaselineSession $Directory
    if ($session.Schema -ne 'pt-release-comparison-session/v1') { throw 'Expected a pt-release-comparison-session/v1 recovery session.' }
    try {
        if ($session.Restored) {
            if ($session.FinalInstallation -eq 'Target') {
                if (-not (Test-PtBaselineInstallationMatch (Get-PtBaselineInstallation) $session.Plan.Target)) { throw 'Target installation changed after completion.' }
            }
            else {
                if (-not (Test-PtBaselineInstallationMatch (Get-PtBaselineInstallation) $session.Plan.Original -Exact)) { throw 'Original installation changed after restoration.' }
            }
            return $session
        }
        if (-not $session.StateTouched) { return $session }
        if ((Get-FileHash -LiteralPath $session.StateReceipt).Hash -ne $session.StateReceiptSha256) { throw 'Private original-state receipt changed.' }
        if ($session.Installer -and -not $session.Installer.Completed) { throw 'Interrupted installer has no recorded exit status; explicit recovery is required.' }
        if ($session.RebootRequired) {
            $boot = Get-PtBaselineBootState
            $currentBoot = ConvertTo-PtBaselineUtcTimestamp $boot.Boot
            $savedBoot = ConvertTo-PtBaselineUtcTimestamp $session.Boot
            if ($currentBoot -le $savedBoot -or $boot.RebootPending) { throw 'Required reboot has not completed; recovery remains pending.' }
            $session.RebootRequired = $false
        }

        $keepTarget = ($session.Plan.PostRunAction -eq 'KeepTarget') -and $session.TargetReady -and $session.TargetCompleted
        if ($keepTarget) {
            if (-not (Test-PtBaselineInstallationMatch (Get-PtBaselineInstallation) $session.Plan.Target)) { throw 'Target installation does not match the selected target.' }
            & $Quiesce $session | Out-Null
            Assert-PtBaselineQuiescent
            & $RestoreState $session.StateReceipt $session | Out-Null
            $verified = & $VerifyState $session.StateReceipt $session
            if ($verified -isnot [bool] -or -not $verified) { throw 'Configuration/runtime restoration was not independently verified.' }
            if ($session.PSObject.Properties['AtRiskCredentials'] -and $session.AtRiskCredentials -and $session.AtRiskCredentials.Count -gt 0) {
                $afterVault = Get-PtBaselineUninstallAtRiskCredentials -VaultReader $VaultReader
                $afterSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
                foreach ($fp in @($afterVault.Fingerprints)) { [void]$afterSet.Add([string]$fp) }
                $missing = @($session.AtRiskCredentials.Fingerprints | Where-Object { -not $afterSet.Contains([string]$_) })
                if ($missing.Count -gt 0) {
                    throw "Independent PasswordVault verification failed after release comparison completion: $($missing.Count) of $($session.AtRiskCredentials.Count) at-risk credential(s) were not preserved."
                }
            }
            $session.Ready = $false
            $session.BaselineReady = $false
            $session.Restored = $true
            $session.SafeForTarget = $true
            $session.FinalInstallation = 'Target'
            Save-PtBaselineSession $session 'Completed'
            return $session
        }

        if ($session.InstallationTouched) {
            $current = Get-PtBaselineInstallation
            $alreadyRestoredOriginal = $session.TargetReady -and (Test-PtBaselineInstallationMatch $current $session.Plan.Original -Exact)
            if ($alreadyRestoredOriginal) {
                & $Quiesce $session | Out-Null
                Assert-PtBaselineQuiescent
            }
            else {
                if ($session.Plan.Original.Installed) { Assert-PtBaselineInstaller $session.OriginalInstaller }
                & $Quiesce $session | Out-Null
                Assert-PtBaselineQuiescent
                $current = Get-PtBaselineInstallation
                if ($current.Installed -and -not (Test-PtBaselineInstallationMatch $current $session.Plan.Original)) {
                    $uninstallArtifact = if (Test-PtBaselineInstallationMatch $current $session.Plan.Target) {
                        $session.TargetInstaller
                    }
                    elseif (Test-PtBaselineInstallationMatch $current $session.Plan.Baseline) {
                        $session.BaselineInstaller
                    }
                    else {
                        throw 'Unexpected installation appeared; refuse to uninstall it.'
                    }
                    Assert-PtBaselineVaultSafeForUninstall -Session $session -VaultReader $VaultReader -Context 'rollback uninstall' | Out-Null
                    Assert-PtBaselineInstaller $uninstallArtifact
                    Invoke-PtBaselineInstaller $session $uninstallArtifact Uninstall
                    $current = Get-PtBaselineInstallation
                    if ($current.Installed) { throw 'Comparison installation remains after uninstall.' }
                }
                if ($session.Plan.Original.Installed) {
                    $operation = if ($current.Installed) { 'Repair' } else { 'Install' }
                    Invoke-PtBaselineInstaller $session $session.OriginalInstaller $operation
                }
            }
        }
        else {
            & $Quiesce $session | Out-Null
            Assert-PtBaselineQuiescent
        }
        if (-not (Test-PtBaselineInstallationMatch (Get-PtBaselineInstallation) $session.Plan.Original -Exact)) { throw 'Original installation identity was not restored.' }
        & $RestoreState $session.StateReceipt $session | Out-Null
        $verified = & $VerifyState $session.StateReceipt $session
        if ($verified -isnot [bool] -or -not $verified) { throw 'Original configuration/runtime restoration was not independently verified.' }
        if ($session.PSObject.Properties['AtRiskCredentials'] -and $session.AtRiskCredentials -and $session.AtRiskCredentials.Count -gt 0) {
            $afterVault = Get-PtBaselineUninstallAtRiskCredentials -VaultReader $VaultReader
            $afterSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            foreach ($fp in @($afterVault.Fingerprints)) { [void]$afterSet.Add([string]$fp) }
            $missing = @($session.AtRiskCredentials.Fingerprints | Where-Object { -not $afterSet.Contains([string]$_) })
            if ($missing.Count -gt 0) {
                throw "Independent PasswordVault verification failed after release comparison restoration: $($missing.Count) of $($session.AtRiskCredentials.Count) at-risk credential(s) were not restored."
            }
        }
        $session.Ready = $false
        $session.BaselineReady = $false
        $session.TargetReady = $false
        $session.Restored = $true
        $session.SafeForTarget = $true
        $session.FinalInstallation = 'Original'
        Save-PtBaselineSession $session 'Restored'
    }
    catch {
        $session.Error = $_.Exception.Message
        $session.SafeForTarget = $false
        Save-PtBaselineSession $session 'RecoveryRequired'
    }
    $session
}

function Invoke-PtReleaseComparison {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][scriptblock]$AcquirePlan,
        [Parameter(Mandatory)][string]$Directory,
        [Parameter(Mandatory)][scriptblock]$PreserveState,
        [Parameter(Mandatory)][scriptblock]$Quiesce,
        [Parameter(Mandatory)][scriptblock]$StartRuntime,
        [Parameter(Mandatory)][scriptblock]$CaptureBaseline,
        [Parameter(Mandatory)][scriptblock]$CaptureTarget,
        [Parameter(Mandatory)][scriptblock]$RestoreState,
        [Parameter(Mandatory)][scriptblock]$VerifyState,
        [switch]$AllowInstall,
        [switch]$AllowMachineScope,
        [switch]$AllowCredentialPreservation,
        [scriptblock]$VaultReader,
        [string]$OriginalRunnerSha256 = '',
        [string]$BaselineRunnerSha256 = '',
        [string]$TargetRunnerSha256 = ''
    )
    $plan = $null
    $session = $null
    $directoryExisted = Test-Path -LiteralPath $Directory
    $result = [ordered]@{
        BaselineStatus     = 'Unavailable'
        Baseline           = $null
        BaselineError      = ''
        TargetTransitioned = $false
        TargetExecuted     = $false
        Target             = $null
        TargetError        = ''
        FinalInstallation  = ''
        Recovery           = $null
    }
    try {
        if ($directoryExisted) { throw 'Release comparison requires a new recovery directory; an existing session will not be adopted.' }
        $plan = & $AcquirePlan
        $session = Enter-PtReleaseComparisonBaseline -Plan $plan -Directory $Directory -PreserveState $PreserveState -Quiesce $Quiesce -StartRuntime $StartRuntime -AllowInstall:$AllowInstall -AllowMachineScope:$AllowMachineScope -AllowCredentialPreservation:$AllowCredentialPreservation -VaultReader $VaultReader -OriginalRunnerSha256 $OriginalRunnerSha256 -BaselineRunnerSha256 $BaselineRunnerSha256
        if ($session.BaselineReady) {
            try {
                $baseline = & $CaptureBaseline $session
                if ($baseline.Status -notin @('Captured', 'Reproduced', 'NotReproduced', 'Partial', 'Unavailable')) {
                    throw 'Baseline capture must return Captured, Reproduced, NotReproduced, Partial or Unavailable.'
                }
                $result.BaselineStatus = $baseline.Status
                $result.Baseline = $baseline
            }
            catch {
                $result.BaselineStatus = 'Unavailable'
                $result.BaselineError = $_.Exception.Message
            }
        }
        else {
            $result.BaselineError = $session.Error
        }

        $baselineAvailableForUpgrade = $session.BaselineReady -or ($session.PSObject.Properties['BaselineInstalled'] -and [bool]$session.BaselineInstalled)
        if ($baselineAvailableForUpgrade -and $session.StateTouched) {
            $session = Get-PtBaselineSession $Directory
            if (-not $session.RebootRequired -and (-not $session.Installer -or $session.Installer.Completed)) {
                $session = Step-PtReleaseComparisonTarget -Directory $Directory -Quiesce $Quiesce -StartRuntime $StartRuntime -VaultReader $VaultReader -TargetRunnerSha256 $TargetRunnerSha256
                if ($session.TargetReady) {
                    $result.TargetTransitioned = $true
                    $result.TargetExecuted = $true
                    try {
                        $result.Target = & $CaptureTarget $session ([pscustomobject]$result)
                        $session.TargetCompleted = $true
                        Save-PtBaselineSession $session 'TargetCaptured'
                    }
                    catch {
                        $result.TargetError = $_.Exception.Message
                    }
                }
                else {
                    $result.TargetError = $session.Error
                }
            }
            else {
                $result.TargetError = 'Session requires reboot or recovery before target upgrade.'
            }
        }
        elseif (-not $baselineAvailableForUpgrade) {
            if ($session.SafeForTarget -and -not $session.InstallationTouched -and $plan.OriginalMatchesTarget) {
                try {
                    $currentTarget = Get-PtBaselineInstallation
                    Assert-PtBaselineTargetProvenance -Installation $currentTarget -Target $plan.Target -ExpectedRunnerSha256 $TargetRunnerSha256
                    if (-not $session.StateTouched) {
                        $stateDirectory = Join-Path $session.Directory 'state'
                        [void][IO.Directory]::CreateDirectory($stateDirectory)
                        if ($session.CredentialPreservationAuthorized -and $session.AtRiskCredentials -and $session.AtRiskCredentials.Count -gt 0) {
                            Save-PtBaselineVaultWitness -Session $session -StateDirectory $stateDirectory -VaultReader $VaultReader
                        }
                        $receipt = & $PreserveState $stateDirectory
                        if ($receipt -isnot [string] -or -not [IO.Path]::GetFullPath($receipt).StartsWith("$stateDirectory\", [StringComparison]::OrdinalIgnoreCase) -or -not [IO.File]::Exists($receipt)) {
                            throw 'PreserveState must return one existing immutable receipt file inside the private state directory.'
                        }
                        $session.StateReceipt = [IO.Path]::GetFullPath($receipt)
                        $session.StateReceiptSha256 = (Get-FileHash -LiteralPath $receipt).Hash
                        if ($session.CredentialPreservationAuthorized -and $session.AtRiskCredentials -and $session.AtRiskCredentials.Count -gt 0) {
                            Assert-PtBaselineVaultSafeForUninstall -Session $session -VaultReader $VaultReader -Context 'post-PreserveState witness check' | Out-Null
                        }
                        $session.StateTouched = $true
                        $session.SafeForTarget = $false
                        Save-PtBaselineSession $session 'StatePreserved'
                    }
                    $runtimeId = & $StartRuntime $session
                    $session.TargetRuntime = Confirm-PtBaselineRuntime -Installation $currentTarget -ProcessId $runtimeId
                    $session.Runtime = $session.TargetRuntime
                    $session.TargetReady = $true
                    $session.Ready = $true
                    Save-PtBaselineSession $session 'TargetReady'
                    $result.TargetExecuted = $true
                    $result.Target = & $CaptureTarget $session ([pscustomobject]$result)
                    $session.TargetCompleted = $true
                    Save-PtBaselineSession $session 'TargetCaptured'
                }
                catch {
                    $result.TargetError = $_.Exception.Message
                }
            }
        }
    }
    catch {
        if (-not $result.BaselineError) { $result.BaselineError = $_.Exception.Message }
    }
    finally {
        if (-not $directoryExisted -and [IO.File]::Exists((Join-Path $Directory 'receipt-00001.json'))) {
            try {
                $result.Recovery = Complete-PtReleaseComparison -Directory $Directory -Quiesce $Quiesce -RestoreState $RestoreState -VerifyState $VerifyState -VaultReader $VaultReader
                if ($result.Recovery.PSObject.Properties['FinalInstallation']) {
                    $result.FinalInstallation = $result.Recovery.FinalInstallation
                }
            }
            catch {
                $result.Recovery = [pscustomobject]@{ SafeForTarget = $false; Error = $_.Exception.Message; Directory = $Directory }
            }
        }
    }
    [pscustomobject]$result
}
