<#
.SYNOPSIS
Sets up the development environment for building PowerToys.

.DESCRIPTION
This script automates the setup of prerequisites needed to build PowerToys locally:
- Enables Windows long path support (requires elevation)
- Enables Windows Developer Mode (requires elevation)
- Installs required Visual Studio workloads from .vsconfig
- Installs Node.js LTS if missing (used to build the Monaco editor bundle)
- Checks whether the repository resides on a Dev Drive (ReFS Copy-on-Write + Defender Performance Mode) and provides non-destructive guidance

Run this script once after cloning the repository to prepare your development environment.

.PARAMETER SkipLongPaths
Skip enabling long path support in Windows.

.PARAMETER SkipDevMode
Skip enabling Windows Developer Mode.

.PARAMETER SkipVSComponents
Skip installing Visual Studio components from .vsconfig.

.PARAMETER SkipNode
Skip checking for Node.js.

.PARAMETER SkipDevDriveCheck
Skip checking whether the repository is on a Dev Drive.

.PARAMETER VSInstallPath
Path to Visual Studio installation. Default: auto-detected.

.PARAMETER Help
Show this help message.

.EXAMPLE
.\tools\build\setup-dev-environment.ps1
Runs the full setup process.

.EXAMPLE
.\tools\build\setup-dev-environment.ps1 -SkipVSComponents
Runs setup but skips Visual Studio component installation.

.EXAMPLE
.\tools\build\setup-dev-environment.ps1 -VSInstallPath "C:\Program Files\Microsoft Visual Studio\18\Enterprise"
Runs setup with a custom Visual Studio installation path.

.NOTES
- Some operations require administrator privileges (long paths, VS component installation).
- If not running as administrator, the script will prompt for elevation for those steps.
- The script is idempotent and safe to run multiple times.
#>

param (
    [switch]$SkipLongPaths,
    [switch]$SkipDevMode,
    [switch]$SkipVSComponents,
    [switch]$SkipNode,
    [switch]$SkipDevDriveCheck,
    [string]$VSInstallPath = '',
    [switch]$Help
)

if ($Help) {
    Get-Help $MyInvocation.MyCommand.Path -Detailed
    exit 0
}

$ErrorActionPreference = 'Stop'

# Find repository root
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$repoRoot = $scriptDir
while ($repoRoot -and -not (Test-Path (Join-Path $repoRoot "PowerToys.slnx"))) {
    $parent = Split-Path -Parent $repoRoot
    if ($parent -eq $repoRoot) {
        Write-Error "Could not find PowerToys repository root. Ensure this script is in the PowerToys repository."
        exit 1
    }
    $repoRoot = $parent
}

Write-Host "Repository: $repoRoot"
Write-Host ""

function Test-Administrator {
    $currentUser = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($currentUser)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

$isAdmin = Test-Administrator

# Step 1: Enable Long Paths
if (-not $SkipLongPaths) {
    Write-Host "[1/5] Checking Windows long path support"

    $longPathsEnabled = $false
    try {
        $regValue = Get-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Control\FileSystem" -Name "LongPathsEnabled" -ErrorAction SilentlyContinue
        $longPathsEnabled = ($regValue.LongPathsEnabled -eq 1)
    }
    catch {
        $longPathsEnabled = $false
    }

    if ($longPathsEnabled) {
        Write-Host "  Long paths already enabled" -ForegroundColor Green
    }
    elseif ($isAdmin) {
        Write-Host "  Enabling long paths..."
        try {
            Set-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Control\FileSystem" -Name "LongPathsEnabled" -Value 1 -Type DWord
            Write-Host "  Long paths enabled" -ForegroundColor Green
        }
        catch {
            Write-Warning "  Failed to enable long paths: $_"
        }
    }
    else {
        Write-Warning "  Long paths not enabled. Run as Administrator to enable, or run manually:"
        Write-Host "  Set-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Control\FileSystem' -Name 'LongPathsEnabled' -Value 1" -ForegroundColor DarkGray
    }
}
else {
    Write-Host "[1/5] Skipping long path check" -ForegroundColor DarkGray
}

Write-Host ""

# Step 2: Enable Developer Mode
if (-not $SkipDevMode) {
    Write-Host "[2/5] Checking Windows Developer Mode"

    $devModeEnabled = $false
    try {
        $regValue = Get-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock" -Name "AllowDevelopmentWithoutDevLicense" -ErrorAction SilentlyContinue
        $devModeEnabled = ($regValue.AllowDevelopmentWithoutDevLicense -eq 1)
    }
    catch {
        $devModeEnabled = $false
    }

    if ($devModeEnabled) {
        Write-Host "  Developer Mode already enabled" -ForegroundColor Green
    }
    elseif ($isAdmin) {
        Write-Host "  Enabling Developer Mode..."
        try {
            $regPath = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock"
            if (-not (Test-Path $regPath)) {
                New-Item -Path $regPath -Force | Out-Null
            }
            Set-ItemProperty -Path $regPath -Name "AllowDevelopmentWithoutDevLicense" -Value 1 -Type DWord
            Write-Host "  Developer Mode enabled" -ForegroundColor Green
        }
        catch {
            Write-Warning "  Failed to enable Developer Mode: $_"
        }
    }
    else {
        Write-Warning "  Developer Mode not enabled. Run as Administrator to enable, or enable manually:"
        Write-Host "  Settings > System > For developers > Developer Mode" -ForegroundColor DarkGray
    }
}
else {
    Write-Host "[2/5] Skipping Developer Mode check" -ForegroundColor DarkGray
}

Write-Host ""

# Step 3: Install Visual Studio Components
if (-not $SkipVSComponents) {
    Write-Host "[3/5] Checking Visual Studio components"

    $vsConfigPath = Join-Path $repoRoot ".vsconfig"
    if (-not (Test-Path $vsConfigPath)) {
        Write-Warning "  .vsconfig not found at $vsConfigPath"
    }
    else {
        $vsWhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"

        if (-not $VSInstallPath -and (Test-Path $vsWhere)) {
            $VSInstallPath = & $vsWhere -latest -prerelease -property installationPath 2>$null
        }

        if (-not $VSInstallPath) {
            $commonPaths = @(
                "${env:ProgramFiles}\Microsoft Visual Studio\18\Enterprise",
                "${env:ProgramFiles}\Microsoft Visual Studio\18\Professional",
                "${env:ProgramFiles}\Microsoft Visual Studio\18\Community",
                "${env:ProgramFiles}\Microsoft Visual Studio\2022\Enterprise",
                "${env:ProgramFiles}\Microsoft Visual Studio\2022\Professional",
                "${env:ProgramFiles}\Microsoft Visual Studio\2022\Community"
            )
            foreach ($path in $commonPaths) {
                if (Test-Path $path) {
                    $VSInstallPath = $path
                    break
                }
            }
        }

        if (-not $VSInstallPath -or -not (Test-Path $VSInstallPath)) {
            Write-Warning "  Could not find Visual Studio installation"
            Write-Warning "  Please install Visual Studio 2026 (or 2022 17.4+) and try again, or import .vsconfig manually"
        }
        else {
            Write-Host "  Found: $VSInstallPath" -ForegroundColor DarkGray

            $vsInstaller = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vs_installer.exe"

            if (Test-Path $vsInstaller) {
                Write-Host ""
                Write-Host "  To install required components:"
                Write-Host ""
                Write-Host "  Option A - Visual Studio Installer GUI:"
                Write-Host "    1. Open Visual Studio Installer"
                Write-Host "    2. Click 'More' > 'Import configuration'"
                Write-Host "    3. Select: $vsConfigPath"
                Write-Host ""
                Write-Host "  Option B - Command line (close VS first):"
                Write-Host "    & `"$vsInstaller`" modify --installPath `"$VSInstallPath`" --config `"$vsConfigPath`"" -ForegroundColor DarkGray
                Write-Host ""

                $choices = @(
                    [System.Management.Automation.Host.ChoiceDescription]::new("&Install", "Run VS Installer now"),
                    [System.Management.Automation.Host.ChoiceDescription]::new("&Skip", "Continue without installing")
                )

                try {
                    $decision = $Host.UI.PromptForChoice("", "Install VS components now?", $choices, 1)

                    if ($decision -eq 0) {
                        # Check if VS Installer is already running (it runs as setup.exe from the Installer folder)
                        $vsInstallerDir = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"
                        $vsInstallerRunning = Get-Process -Name "setup" -ErrorAction SilentlyContinue |
                        Where-Object { $_.Path -and $_.Path.StartsWith($vsInstallerDir, [System.StringComparison]::OrdinalIgnoreCase) }
                        if ($vsInstallerRunning) {
                            Write-Warning "  Visual Studio Installer is already running"
                            Write-Host "  Close it and run this script again, or import .vsconfig manually" -ForegroundColor DarkGray
                        }
                        else {
                            Write-Host "  Launching Visual Studio Installer..."
                            Write-Host "  Close Visual Studio if it's running." -ForegroundColor DarkGray
                            $process = Start-Process -FilePath $vsInstaller -ArgumentList "modify", "--installPath", "`"$VSInstallPath`"", "--config", "`"$vsConfigPath`"" -Wait -PassThru
                            if ($process.ExitCode -eq 0) {
                                Write-Host "  VS component installation completed" -ForegroundColor Green
                            }
                            elseif ($process.ExitCode -eq 3010) {
                                Write-Host "  VS component installation completed (restart may be required)" -ForegroundColor Green
                            }
                            else {
                                Write-Warning "  VS Installer exited with code $($process.ExitCode)"
                                Write-Host "  You may need to run the installer manually" -ForegroundColor DarkGray
                            }
                        }
                    }
                    else {
                        Write-Host "  Skipped VS component installation"
                    }
                }
                catch {
                    Write-Host "  Non-interactive mode. Run the command above manually if needed." -ForegroundColor DarkGray
                }
            }
            else {
                Write-Warning "  Visual Studio Installer not found"
            }
        }
    }
}
else {
    Write-Host "[3/5] Skipping VS component check" -ForegroundColor DarkGray
}

Write-Host ""

# Step 4: Node.js (src\Monaco.props builds the Monaco editor bundle with npm during the build)
if (-not $SkipNode) {
    Write-Host "[4/5] Checking Node.js"

    $nodeMajor = 0
    try {
        $nodeVersion = & node --version 2>$null
        if ($nodeVersion -match '^v(\d+)\.') {
            $nodeMajor = [int]$Matches[1]
        }
    }
    catch {
        $nodeVersion = $null
    }

    if ($nodeMajor -ge 20) {
        Write-Host "  Node.js $nodeVersion found" -ForegroundColor Green
    }
    elseif (Get-Command winget -ErrorAction SilentlyContinue) {
        Write-Host "  Running: winget install --id OpenJS.NodeJS.LTS --exact --source winget" -ForegroundColor DarkGray
        winget install --id OpenJS.NodeJS.LTS --exact --source winget --accept-package-agreements --accept-source-agreements
        if ($LASTEXITCODE -eq 0) {
            Write-Host "  Node.js LTS installed. Open a new terminal so it is on PATH." -ForegroundColor Green
        }
        else {
            Write-Warning "  Node.js installation may have encountered issues (exit code: $LASTEXITCODE)"
        }
    }
    else {
        Write-Warning "  Node.js 20 or later is required. Install the LTS release from https://nodejs.org"
    }
}
else {
    Write-Host "[4/5] Skipping Node.js check" -ForegroundColor DarkGray
}

Write-Host ""

# Step 5: Dev Drive guidance (non-destructive check)
if (-not $SkipDevDriveCheck) {
    Write-Host "[5/5] Checking Dev Drive (ReFS Copy-on-Write + Defender Performance Mode)"

    $fileSystemType = $null
    $driveRoot = [System.IO.Path]::GetPathRoot($repoRoot)
    if ($driveRoot -match '^([A-Za-z]):\\$') {
        $driveLetter = $Matches[1]
        try {
            $volume = Get-Volume -DriveLetter $driveLetter -ErrorAction Stop
            $fileSystemType = $volume.FileSystemType
        }
        catch {
            $fileSystemType = $null
        }
    }

    if ($fileSystemType -eq 'ReFS') {
        Write-Host "  Repository is on a ReFS volume ($driveRoot) -- Copy-on-Write (Microsoft.Build.CopyOnWrite) is supported" -ForegroundColor Green
        Write-Host "  Tip: Point package caches (NUGET_PACKAGES, VCPKG_DEFAULT_BINARY_CACHE) to this Dev Drive for maximum build speed." -ForegroundColor DarkGray
    }
    else {
        $fsLabel = if ($fileSystemType) { $fileSystemType } else { 'unknown filesystem' }
        Write-Host "  Repository is on $driveRoot ($fsLabel). For faster local builds, consider using a Windows 11 Dev Drive:" -ForegroundColor Yellow
        Write-Host "    - ReFS Copy-on-Write: PowerToys already enables Microsoft.Build.CopyOnWrite in Directory.Build.targets." -ForegroundColor DarkGray
        Write-Host "    - Defender Performance Mode: asynchronous antivirus scanning reduces build I/O overhead." -ForegroundColor DarkGray
        Write-Host "    - Create a Dev Drive: Settings > System > Storage > Advanced storage settings > Disks & volumes > Create Dev Drive" -ForegroundColor DarkGray
        Write-Host "    - Recommended: clone PowerToys and set NUGET_PACKAGES / VCPKG_DEFAULT_BINARY_CACHE on the Dev Drive." -ForegroundColor DarkGray
    }
}
else {
    Write-Host "[5/5] Skipping Dev Drive check" -ForegroundColor DarkGray
}

Write-Host ""
Write-Host "Setup complete" -ForegroundColor Green
Write-Host ""
Write-Host "Next steps:"
Write-Host "  1. Open PowerToys.slnx in Visual Studio"
Write-Host "  2. If prompted to install additional components, click Install"
Write-Host "  3. Build the solution (Ctrl+Shift+B)"
Write-Host ""
Write-Host "Or build from command line:"
Write-Host "  .\tools\build\build.ps1" -ForegroundColor DarkGray
Write-Host ""
