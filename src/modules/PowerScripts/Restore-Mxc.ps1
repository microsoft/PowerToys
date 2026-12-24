# Copyright (c) Microsoft Corporation
# Licensed under the MIT license.

[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('x64', 'ARM64')][string]$Architecture,
    [Parameter(Mandatory)][string]$CacheDirectory,
    [string]$ArchiveDirectory = $env:PowerScriptsMxcArchiveDirectory,
    [switch]$AcquireOnly,
    [switch]$Offline
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Import-Module (Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1') -ErrorAction Stop
$dependency = ([xml](Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Mxc.Runtime.targets') -Raw)).Project.PropertyGroup
$cache = [IO.Path]::GetFullPath($CacheDirectory)
$archiveRoot = if ($ArchiveDirectory) { [IO.Path]::GetFullPath($ArchiveDirectory) } else { $cache }
$archivePath = Join-Path $archiveRoot ($dependency.MxcVersion + '.zip')
$destination = Join-Path $cache ($dependency.MxcVersion + '\' + $Architecture.ToLowerInvariant())
$mutex = [Threading.Mutex]::new($false, ('Local\PowerToys.PowerScripts.Mxc.' + $dependency.MxcArchiveSha256))
$locked = $false

function Restore-VerifiedArchive([string]$Path, [string]$Url, [string]$Sha256, [string]$Sha512) {
    if (-not (Test-Path -LiteralPath $Path)) {
        if ($Offline -or $ArchiveDirectory) {
            throw "Missing pinned archive '$Path'. Run the PowerScripts MXC dependency restore or supply a pre-provisioned PowerScriptsMxcArchiveDirectory."
        }
        $download = $Path + '.' + [Guid]::NewGuid().ToString('N') + '.download'
        try {
            if ($env:PowerScriptsMxcRequireAssetMirror -eq '1') {
                if (-not $env:VCPKG_ROOT -or -not $env:X_VCPKG_ASSET_SOURCES) {
                    throw 'Official PowerScripts restore requires the configured vcpkg asset mirror or a pre-provisioned archive directory.'
                }
                & (Join-Path $env:VCPKG_ROOT 'vcpkg.exe') x-download $download "--sha512=$Sha512" "--url=$Url" --x-asset-sources=x-block-origin
                if ($LASTEXITCODE -ne 0) { throw "The asset mirror could not supply $Url. No direct download was attempted." }
            } else {
                Write-Host "Restoring MXC dependency from $Url"
                [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
                Invoke-WebRequest -UseBasicParsing -Uri $Url -OutFile $download
            }
            if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $Sha256) {
                throw 'Downloaded MXC dependency failed SHA-256 verification.'
            }
            Move-Item -LiteralPath $download -Destination $Path
        } finally {
            if (Test-Path -LiteralPath $download) { Remove-Item -LiteralPath $download }
        }
    }
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Sha256) {
        throw "Cached MXC dependency failed SHA-256 verification. Remove '$Path' and rebuild."
    }
}

function Restore-Entry($Archive, [string]$EntryPath, [string]$Path) {
    $entry = $Archive.GetEntry($EntryPath)
    if ($null -eq $entry) { throw "MXC dependency is missing $EntryPath." }
    $temporary = $Path + '.restore'
    try {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $temporary, $true)
        if (-not (Test-Path -LiteralPath $Path) -or
            (Get-FileHash -LiteralPath $temporary).Hash -ne (Get-FileHash -LiteralPath $Path).Hash) {
            Move-Item -LiteralPath $temporary -Destination $Path -Force
        }
    } finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
    }
}

try {
    try {
        $locked = $mutex.WaitOne([TimeSpan]::FromMinutes(10))
    } catch [Threading.AbandonedMutexException] {
        $locked = $true
        Write-Warning 'A previous MXC restore was interrupted; revalidating its archive.'
    }
    if (-not $locked) { throw 'Timed out waiting for the MXC dependency restore.' }

    New-Item -ItemType Directory -Path $cache -Force | Out-Null
    Restore-VerifiedArchive $archivePath $dependency.MxcArchiveUrl $dependency.MxcArchiveSha256 $dependency.MxcArchiveSha512
    $sdkPath = Join-Path $archiveRoot ('wslc-' + $dependency.MxcWslcSdkVersion + '.nupkg')
    Restore-VerifiedArchive $sdkPath $dependency.MxcWslcSdkUrl $dependency.MxcWslcSdkSha256 $dependency.MxcWslcSdkSha512
    if ($AcquireOnly) { return }

    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        # Only the WSLC daemon is needed for the shared managed-Linux session.
        foreach ($file in @(
            @{ Name = 'wxc-exec.exe'; Entry = 'wxc-exec.exe' },
            @{ Name = 'wxc-wslc-daemon.exe'; Entry = 'wxc-wslc-daemon.exe' },
            @{ Name = 'plm.exe'; Entry = 'plm.exe' },
            @{ Name = 'Mxc.spdx.json'; Entry = '_manifest/spdx_2.2/manifest.spdx.json' }
        )) {
            $entryPath = $Architecture.ToLowerInvariant() + '/' + $file.Entry
            Restore-Entry $archive $entryPath (Join-Path $destination $file.Name)
        }
    } finally {
        $archive.Dispose()
    }

    # The WSLC SDK is loaded only by the Linux backend; the Windows executor remains pinned.
    $sdk = [IO.Compression.ZipFile]::OpenRead($sdkPath)
    try {
        Restore-Entry $sdk ('runtimes/win-' + $Architecture.ToLowerInvariant() + '/native/wslcsdk.dll') (Join-Path $destination 'wslcsdk.dll')
        Restore-Entry $sdk 'NOTICE.txt' (Join-Path $destination 'Wslc.NOTICE.txt')
    } finally {
        $sdk.Dispose()
    }
} finally {
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
