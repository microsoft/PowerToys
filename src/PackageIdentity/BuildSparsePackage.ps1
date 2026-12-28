#Requires -Version 5.1

[CmdletBinding()]
Param(
    [Parameter(Mandatory=$false)]
    [ValidateSet("arm64", "x64")]
    [string]$Platform = "x64",
    
    [Parameter(Mandatory=$false)]
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",

    [switch]$Clean,
    [switch]$ForceCert,
    [switch]$NoSign,
    [switch]$CIBuild,
    [switch]$DevRegister,
    [switch]$Unregister,

    # Module mode: build a per-module sparse package instead of the shared SparseApp.
    [string]$ManifestPath,
    [string]$ImagesDir,
    # Output path relative to <Platform>\<Configuration>, e.g. SparsePackages\MyModule.msix.
    [string]$OutputName
)

# PowerToys sparse packaging helper.
# Generates a sparse MSIX (no payload) that grants package identity to selected Win32 components.
# By default it builds the shared Microsoft.PowerToys.SparseApp; -ManifestPath builds a module's own package.

$ErrorActionPreference = 'Stop'

# Configuration constants - centralized management
$script:Config = @{
    IdentityName   = "Microsoft.PowerToys.SparseApp"
    SparseMsixName = "PowerToysSparse.msix"
    CertPrefix     = "PowerToysSparse"
    CertSubject    = 'CN=PowerToys Dev, O=PowerToys, L=Redmond, S=Washington, C=US'
    CertValidMonths = 12
}

$isModulePackage = [bool]$ManifestPath
if ($isModulePackage) {
    $ManifestPath = (Resolve-Path $ManifestPath).Path
    if (-not $ImagesDir) { $ImagesDir = Join-Path (Split-Path $ManifestPath -Parent) 'Images' }
    [xml]$moduleManifest = Get-Content -Path $ManifestPath -Raw
    $script:Config.IdentityName = $moduleManifest.Package.Identity.Name
    $script:Config.SparseMsixName = if ($OutputName) { $OutputName } else { "SparsePackages\$($script:Config.IdentityName -replace '^Microsoft\.PowerToys\.', '').msix" }
} else {
    $ManifestPath = Join-Path $PSScriptRoot 'AppxManifest.xml'
    $ImagesDir = Join-Path $PSScriptRoot 'Images'
}

# Handle -Unregister early exit
if ($Unregister) {
    $identityName = $script:Config.IdentityName
    $existing = Get-AppxPackage -Name $identityName -ErrorAction SilentlyContinue
    if ($existing) {
        Write-Host "Removing $identityName..."
        $existing | Remove-AppxPackage
        Write-Host "Done."
    } else {
        Write-Host "$identityName is not registered."
    }
    exit 0
}

$isCIBuild = $false
if ($CIBuild.IsPresent) {
    $isCIBuild = $true
} elseif ($env:CIBuild) {
    $isCIBuild = $env:CIBuild -ieq 'true'
}

$currentPublisherHint = $script:Config.CertSubject

#region Helper Functions

function Find-WindowsSDKTool {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$ToolName,
        
        [Parameter(Mandatory=$false)]
        [string]$Architecture = "x64"
    )
    
    # Simple fallback: check common Windows SDK locations
    $commonPaths = @(
        "${env:ProgramFiles}\Windows Kits\10\bin\*\$Architecture\$ToolName",
        "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\$Architecture\$ToolName",
        "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x86\$ToolName"  # SignTool fallback
    )
    
    foreach ($pattern in $commonPaths) {
        $found = Get-ChildItem $pattern -ErrorAction SilentlyContinue | 
                 Sort-Object Name -Descending | 
                 Select-Object -First 1
        if ($found) {
            Write-BuildLog "Found $ToolName at: $($found.FullName)" -Level Info
            return $found.FullName
        }
    }
    
    throw "$ToolName not found. Please ensure Windows SDK is installed."
}

function Test-CertificateValidity {
    param([string]$ThumbprintFile)
    
    if (-not (Test-Path $ThumbprintFile)) { return $false }
    
    try {
        $thumb = (Get-Content $ThumbprintFile -Raw).Trim()
        if (-not $thumb) { return $false }
        $cert = Get-Item "cert:\CurrentUser\My\$thumb" -ErrorAction Stop
        return $cert.HasPrivateKey -and $cert.NotAfter -gt (Get-Date)
    } catch {
        return $false
    }
}

function Write-BuildLog {
    param([string]$Message, [string]$Level = "Info")
    
    $colors = @{ Error = "Red"; Warning = "Yellow"; Success = "Green"; Info = "Cyan" }
    $color = if ($colors.ContainsKey($Level)) { $colors[$Level] } else { "White" }
    
    Write-Host "[$(Get-Date -f 'HH:mm:ss')] $Message" -ForegroundColor $color
}

function Stop-FileProcesses {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$FilePath
    )
    
    # This function is kept for compatibility but simplified since 
    # the staging directory approach resolves the file lock issues
    Write-Verbose "File process check for: $FilePath"
}

#endregion

# Environment diagnostics for troubleshooting
Write-BuildLog "Starting PackageIdentity build process..." -Level Info
Write-BuildLog "PowerShell Version: $($PSVersionTable.PSVersion)" -Level Info
try {
    $execPolicy = Get-ExecutionPolicy
    Write-BuildLog "Execution Policy: $execPolicy" -Level Info
} catch {
    Write-BuildLog "Execution Policy: Unable to determine (MSBuild environment)" -Level Info
}
Write-BuildLog "Current User: $env:USERNAME" -Level Info
Write-BuildLog "Build Platform: $Platform, Configuration: $Configuration" -Level Info

# Check for Visual Studio environment
if ($env:VSINSTALLDIR) {
    Write-BuildLog "Running in Visual Studio environment: $env:VSINSTALLDIR" -Level Info
}

# Ensure certificate provider is available
try {
    # Force load certificate provider for MSBuild environment
    if (-not (Get-PSProvider -PSProvider Certificate -ErrorAction SilentlyContinue)) {
        Write-BuildLog "Loading certificate provider..." -Level Warning
        Import-Module Microsoft.PowerShell.Security -Force
    }
    if (-not (Test-Path 'Cert:\CurrentUser')) {
        Write-BuildLog "Certificate drive not available, attempting to initialize..." -Level Warning
        Import-Module PKI -ErrorAction SilentlyContinue
        # Try to access the certificate store to force initialization
        Get-ChildItem "Cert:\CurrentUser\My" -ErrorAction SilentlyContinue | Out-Null
    }
} catch {
    Write-BuildLog ("Note: Certificate provider setup may need manual configuration: {0}" -f $_) -Level Warning
}

# Project root folder (now set to current script folder for local builds)
$ProjectRoot = $PSScriptRoot
$UserFolder = Join-Path $ProjectRoot '.user'
if (-not (Test-Path $UserFolder)) { New-Item -ItemType Directory -Path $UserFolder -Force | Out-Null }

# Certificate file paths using configuration
$prefix = $script:Config.CertPrefix
$CertThumbFile, $CertCerFile = @('.thumbprint', '.cer') | 
    ForEach-Object { Join-Path $UserFolder "$prefix.certificate.sample$_" }

# Clean option: remove bin/obj and uninstall existing sparse package if present
if ($Clean) {
    Write-BuildLog "Cleaning build artifacts..." -Level Info
    'bin','obj' | ForEach-Object { 
        $target = Join-Path $ProjectRoot $_
        if (Test-Path $target) { Remove-Item $target -Recurse -Force }
    }
    Write-BuildLog "Attempting to remove existing sparse package (best effort)" -Level Info
    try { Get-AppxPackage -Name $script:Config.IdentityName | Remove-AppxPackage } catch {}
}

# Force certificate regeneration if requested
if ($ForceCert -and (Test-Path $UserFolder)) {
    Write-BuildLog "ForceCert specified: removing existing certificate artifacts..." -Level Warning
    Remove-Item $UserFolder -Recurse -Force
    New-Item -ItemType Directory -Path $UserFolder | Out-Null
}

# Ensure dev cert (development only; not for production use) - skip if NoSign specified
# Module packages share this cert and may build in parallel, so only one process may create it.
$certMutex = New-Object System.Threading.Mutex($false, 'Local\PowerToysSparseDevCert')
try {
    try { [void]$certMutex.WaitOne() } catch [System.Threading.AbandonedMutexException] { }
$needNewCert = -not $NoSign -and (-not (Test-Path $CertThumbFile) -or $ForceCert -or -not (Test-CertificateValidity -ThumbprintFile $CertThumbFile))

if ($needNewCert) {
    Write-BuildLog "Generating development certificate (prefix=$($script:Config.CertPrefix))..." -Level Info

    # Clear stale files in the certificate cache
    if (Test-Path $UserFolder) {
        Get-ChildItem -Path $UserFolder | ForEach-Object {
            if ($_.PSIsContainer) {
                Remove-Item $_.FullName -Recurse -Force
            } else {
                Remove-Item $_.FullName -Force
            }
        }
    }
    if (-not (Test-Path $UserFolder)) {
        New-Item -ItemType Directory -Path $UserFolder | Out-Null
    }

    $now = Get-Date
    $expiration = $now.AddMonths($script:Config.CertValidMonths)
    # Subject MUST match <Identity Publisher="..."> inside AppxManifest.xml
    $friendlyName = "PowerToys Dev Sparse Cert Create=$now"
    $keyFriendly = "PowerToys Dev Sparse Key Create=$now"

    $certStore = 'cert:\CurrentUser\My'
    $ekuOid = '2.5.29.37'
    $ekuValue = '1.3.6.1.5.5.7.3.3,1.3.6.1.4.1.311.10.3.13'
    $eku = "$ekuOid={text}$ekuValue"

    $cert = New-SelfSignedCertificate -CertStoreLocation $certStore `
        -NotAfter $expiration `
        -Subject $script:Config.CertSubject `
        -FriendlyName $friendlyName `
        -KeyFriendlyName $keyFriendly `
        -KeyDescription $keyFriendly `
        -TextExtension $eku

    # Export certificate files
    Set-Content -Path $CertThumbFile -Value $cert.Thumbprint -Force
    Export-Certificate -Cert $cert -FilePath $CertCerFile -Force | Out-Null
}
} finally {
    $certMutex.ReleaseMutex()
    $certMutex.Dispose()
}

# Determine output directory - using PowerToys standard structure
# Navigate to PowerToys root (two levels up from src/PackageIdentity)
$PowerToysRoot = Split-Path (Split-Path $ProjectRoot -Parent) -Parent
$outDir = Join-Path $PowerToysRoot "$Platform\$Configuration"

if (-not (Test-Path $outDir)) {
    Write-BuildLog "Creating output directory: $outDir" -Level Info
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}

# Manifest and images: the shared SparseApp in this folder, or a module's own (-ManifestPath)
$manifestPath = $ManifestPath
if (-not (Test-Path $manifestPath)) { throw "Missing sparse package manifest: $manifestPath" }

$versionPropsPath = Join-Path $PowerToysRoot 'src\Version.props'
$targetManifestVersion = $null
$versionCandidate = $null
if (Test-Path $versionPropsPath) {
    try {
        [xml]$propsXml = Get-Content -Path $versionPropsPath -Raw
        $versionCandidate = $propsXml.Project.PropertyGroup.Version
    } catch {
        Write-BuildLog ("Unable to read version from {0}: {1}" -f $versionPropsPath, $_) -Level Warning
    }
} else {
    Write-BuildLog "Version.props not found at $versionPropsPath; manifest version will remain unchanged." -Level Warning
}

if ($versionCandidate) {
    $targetManifestVersion = $versionCandidate.Trim()
    if (($targetManifestVersion -split '\.').Count -lt 4) {
        $targetManifestVersion = "$targetManifestVersion.0"
    }
    Write-BuildLog "Using sparse package version from Version.props: $targetManifestVersion" -Level Info
} else {
    Write-BuildLog "No version value provided; manifest version will remain unchanged." -Level Info
}

# Find MakeAppx.exe from Windows SDK
try {
    $hostSdkArchitecture = if ([System.Environment]::Is64BitProcess) { 'x64' } else { 'x86' }
    $makeAppxPath = Find-WindowsSDKTool -ToolName "makeappx.exe" -Architecture $hostSdkArchitecture
} catch {
    Write-Error "MakeAppx.exe not found. Please ensure Windows SDK is installed."
    exit 1
}

# Pack sparse MSIX
$msixPath = Join-Path $outDir $script:Config.SparseMsixName
$msixDir = Split-Path $msixPath -Parent
if (-not (Test-Path $msixDir)) { New-Item -ItemType Directory -Path $msixDir -Force | Out-Null }

# Clean up existing MSIX file
if (Test-Path $msixPath) {
    Write-BuildLog "Removing existing MSIX file..." -Level Info
    try {
        Remove-Item $msixPath -Force -ErrorAction Stop
        Write-BuildLog "Successfully removed existing MSIX file" -Level Success
    } catch {
    Write-BuildLog ("Warning: Could not remove existing MSIX file: {0}" -f $_) -Level Warning
    }
}

# Create a clean staging directory to avoid file lock issues (one per package so parallel builds don't collide)
$stagingName = if ($isModulePackage) { "staging-$($script:Config.IdentityName)" } else { "staging" }
$stagingDir = Join-Path $outDir $stagingName
if (Test-Path $stagingDir) {
    Remove-Item $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
}
New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null

try {
    Write-BuildLog "Creating clean staging directory for packaging..." -Level Info

    # Copy only the manifest and images, keeping the Images folder so manifest paths such as Images\Square44x44Logo.png resolve
    Copy-Item -Path $manifestPath -Destination (Join-Path $stagingDir 'AppxManifest.xml') -Force
    if (Test-Path $ImagesDir) {
        $stagingImages = Join-Path $stagingDir 'Images'
        New-Item -ItemType Directory -Path $stagingImages -Force | Out-Null
        Copy-Item -Path (Join-Path $ImagesDir '*') -Destination $stagingImages -Recurse -Force
    }
    # Ensure publisher matches the dev certificate for local builds
    $manifestStagingPath = Join-Path $stagingDir 'AppxManifest.xml'
    $shouldUseDevPublisher = -not $isCIBuild
    if (Test-Path $manifestStagingPath) {
        try {
            [xml]$manifestXml = Get-Content -Path $manifestStagingPath -Raw
            $identityNode = $manifestXml.Package.Identity
            $manifestChanged = $false
            if ($identityNode) {
                $currentPublisherHint = $identityNode.Publisher
            }

            if ($identityNode) {
                if ($targetManifestVersion -and $identityNode.Version -ne $targetManifestVersion) {
                    Write-BuildLog "Updating manifest version to $targetManifestVersion" -Level Info
                    $identityNode.SetAttribute('Version', $targetManifestVersion)
                    $manifestChanged = $true
                }

                if ($shouldUseDevPublisher -and $identityNode.Publisher -ne $script:Config.CertSubject) {
                    Write-BuildLog "Updating manifest publisher for local build" -Level Warning
                    $identityNode.SetAttribute('Publisher', $script:Config.CertSubject)
                    $manifestChanged = $true
                }
                $currentPublisherHint = $identityNode.Publisher
            }

            if ($manifestChanged) {
                $manifestXml.Save($manifestStagingPath)
            }
        } catch {
            Write-BuildLog ("Unable to adjust manifest metadata: {0}" -f $_) -Level Warning
        }
    }

    Write-BuildLog "Staging directory prepared with essential files only" -Level Success
    
    # Pack MSIX using staging directory
    Write-BuildLog "Packing sparse MSIX ($($script:Config.SparseMsixName)) from staging -> $msixPath" -Level Info
    
    & $makeAppxPath pack /d $stagingDir /p $msixPath /nv /o
    
    if ($LASTEXITCODE -eq 0 -and (Test-Path $msixPath)) {
        Write-BuildLog "MSIX packaging completed successfully" -Level Success
    } else {
        Write-BuildLog "MakeAppx failed with exit code $LASTEXITCODE" -Level Error
        exit 1
    }
} finally {
    # Clean up staging directory
    if (Test-Path $stagingDir) {
        try {
            Remove-Item $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
            Write-BuildLog "Cleaned up staging directory" -Level Info
        } catch {
            Write-BuildLog ("Warning: Could not clean up staging directory: {0}" -f $_) -Level Warning
        }
    }
}

# Sign package (skip if NoSign specified for CI scenarios)
if ($NoSign) {
    Write-BuildLog "Skipping signing (NoSign specified for CI build)" -Level Warning
} else {
    # Use certificate thumbprint for signing (safer, no password)
    $certThumbprint = (Get-Content -Path $CertThumbFile -Raw).Trim()
    try {
        $signToolPath = Find-WindowsSDKTool -ToolName "signtool.exe"
    } catch {
        Write-Error "SignTool.exe not found. Please ensure Windows SDK is installed."
        exit 1
    }
    Write-BuildLog "Signing sparse MSIX using cert thumbprint $certThumbprint..." -Level Info
    & $signToolPath sign /fd SHA256 /sha1 $certThumbprint $msixPath
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "SignTool failed (exit $LASTEXITCODE). Ensure the certificate is in CurrentUser\\My and try -ForceCert if needed."
        exit $LASTEXITCODE
    }
}

$publisherHintFile = Join-Path $UserFolder "$($script:Config.CertPrefix).publisher.txt"
try {
    Set-Content -Path $publisherHintFile -Value $currentPublisherHint -Force -NoNewline
} catch {
    Write-BuildLog ("Unable to write publisher hint: {0}" -f $_) -Level Warning
}

Write-BuildLog "`nPackage created: $msixPath" -Level Success

if ($NoSign) {
    Write-BuildLog "UNSIGNED package created for CI build. Sign before deployment." -Level Warning
} else {
    Write-BuildLog "Install the dev certificate (once): $CertCerFile" -Level Info
    Write-BuildLog "Identity Name: $($script:Config.IdentityName)" -Level Info
}

$winUI3AppsDir = Join-Path $outDir "WinUI3Apps"
Write-BuildLog "Register sparse package:" -Level Info
Write-BuildLog "  Add-AppxPackage -Path `"$msixPath`" -ExternalLocation `"$winUI3AppsDir`"" -Level Warning
Write-BuildLog "(If already installed and you changed manifest only): Add-AppxPackage -Register `"$manifestPath`" -ExternalLocation `"$winUI3AppsDir`" -ForceApplicationShutdown" -Level Warning

# -DevRegister: automatically register the sparse package for local development
if ($DevRegister) {
    Write-BuildLog "`nDev registration requested..." -Level Info

    # Ensure the dev certificate is trusted (CurrentUser\TrustedPeople + CurrentUser\Root).
    # Without trust, sparse identity lookup silently fails at runtime (GetPackageFamilyName
    # returns APPMODEL_ERROR_NO_PACKAGE) so LAF unlocks like Phi Silica return Unavailable.
    if (Test-Path $CertCerFile) {
        try {
            $devCert = (Get-PfxCertificate -FilePath $CertCerFile -ErrorAction Stop)
            $devThumbprint = $devCert.Thumbprint
            foreach ($store in @('TrustedPeople', 'Root')) {
                $storePath = "Cert:\CurrentUser\$store"
                $present = Get-ChildItem $storePath -ErrorAction SilentlyContinue |
                    Where-Object { $_.Thumbprint -eq $devThumbprint }
                if (-not $present) {
                    Write-BuildLog "Importing dev certificate ($devThumbprint) into CurrentUser\$store" -Level Info
                    Import-Certificate -FilePath $CertCerFile -CertStoreLocation $storePath | Out-Null
                }
            }
        } catch {
            Write-BuildLog "Failed to import dev certificate into trust stores: $($_.Exception.Message)" -Level Warning
            Write-BuildLog "Sparse identity may not be granted at runtime; LAF unlocks (e.g., Phi Silica) will fail." -Level Warning
        }
    } else {
        Write-BuildLog "Certificate .cer file not found at $CertCerFile; skipping trust-store import." -Level Warning
    }

    # Remove existing registration
    $existing = Get-AppxPackage -Name $script:Config.IdentityName -ErrorAction SilentlyContinue
    if ($existing) {
        Write-BuildLog "Removing existing registration..." -Level Info
        $existing | Remove-AppxPackage
    }

    # Create a temp manifest with the dev publisher for -Register
    $devRegDir = Join-Path ([System.IO.Path]::GetTempPath()) "PowerToysSparseDevReg"
    if (Test-Path $devRegDir) { Remove-Item $devRegDir -Recurse -Force }
    New-Item -ItemType Directory -Path $devRegDir -Force | Out-Null

    try {
        Copy-Item $manifestPath (Join-Path $devRegDir 'AppxManifest.xml')
        if (Test-Path $ImagesDir) {
            Copy-Item $ImagesDir (Join-Path $devRegDir 'Images') -Recurse
        }

        $devManifest = Join-Path $devRegDir 'AppxManifest.xml'
        [xml]$devXml = Get-Content $devManifest -Raw
        $devIdentity = $devXml.Package.Identity

        if ($devIdentity.Publisher -ne $script:Config.CertSubject) {
            Write-BuildLog "Rewriting publisher for dev registration" -Level Info
            $devIdentity.SetAttribute('Publisher', $script:Config.CertSubject)
            $devXml.Save($devManifest)
        }

        Write-BuildLog "Registering with ExternalLocation: $winUI3AppsDir" -Level Info
        Add-AppxPackage -Register $devManifest -ExternalLocation $winUI3AppsDir

        $pkg = Get-AppxPackage -Name $script:Config.IdentityName -ErrorAction SilentlyContinue
        if ($pkg) {
            Write-BuildLog "Dev registration successful:" -Level Success
            Write-BuildLog "  Publisher:         $($pkg.Publisher)" -Level Info
            Write-BuildLog "  PublisherId:       $($pkg.PublisherId)" -Level Info
            Write-BuildLog "  IsDevelopmentMode: $($pkg.IsDevelopmentMode)" -Level Info
            Write-BuildLog "  InstallLocation:   $($pkg.InstallLocation)" -Level Info

            if ($pkg.PublisherId -ne 'djwsxzxb4ksa8') {
                Write-BuildLog "PublisherId mismatch! Expected 'djwsxzxb4ksa8', got '$($pkg.PublisherId)'. LAF unlock will fail." -Level Warning
            }
        } else {
            Write-BuildLog "Dev registration failed — package not found." -Level Error
            exit 1
        }
    } finally {
        if (Test-Path $devRegDir) {
            Remove-Item $devRegDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}
