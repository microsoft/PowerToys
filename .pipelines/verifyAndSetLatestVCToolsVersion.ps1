# Build common vswhere base arguments
$vsWhereBaseArgs = @('-latest', '-requires', 'Microsoft.VisualStudio.Component.VC.Tools.x86.x64')
if ($env:VCWhereExtraVersionTarget) {
    # Add version target if specified (e.g., '-version [18.0,19.0)' for VS2026)
    $vsWhereBaseArgs += $env:VCWhereExtraVersionTarget.Split(' ')
}

$VSInstances = ([xml](& 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe' @vsWhereBaseArgs -include packages -format xml))
$VSPackages = $VSInstances.instances.instance.packages.package
$LatestVCPackage = ($VSPackages | ? { $_.id -eq "Microsoft.VisualCpp.Tools.Core" })
$LatestVCToolsVersion = $LatestVCPackage.version;

$VSRoot = (& 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe' @vsWhereBaseArgs -property 'resolvedInstallationPath')
$VCToolsRoot = Join-Path $VSRoot "VC\Tools\MSVC"

# The package and installed toolset can differ in build number. Stay on the
# same major.minor so a newer preview toolset cannot win the fallback.
$PackageVCToolPath = Join-Path $VCToolsRoot $LatestVCToolsVersion
If ($Null -Eq (Get-Item $PackageVCToolPath -ErrorAction:Ignore)) {
    $PackageVersion = [Version]$LatestVCToolsVersion
    $LatestActualVCToolsVersion = Get-ChildItem -LiteralPath $VCToolsRoot -Directory | ForEach-Object {
        [Version]$_.Name
    } | Where-Object {
        $_.Major -eq $PackageVersion.Major -and $_.Minor -eq $PackageVersion.Minor
    } | Sort-Object -Descending | Select-Object -First 1

    If ($null -eq $LatestActualVCToolsVersion) {
        Write-Warning "No installed MSVC toolset matches $($PackageVersion.ToString(2)) in $VCToolsRoot. Leaving toolset selection to MSBuild."
        return
    }

    Write-Output "VC Tools Mismatch: Directory = $LatestActualVCToolsVersion, Package = $LatestVCToolsVersion"
    $LatestVCToolsVersion = $LatestActualVCToolsVersion.ToString()
}

Write-Output "Latest VCToolsVersion: $LatestVCToolsVersion"

# VS2026 (MSVC 14.50+) doesn't need explicit VCToolsVersion - let MSBuild auto-select
$MajorMinorVersion = [Version]::Parse($LatestVCToolsVersion)
If ($MajorMinorVersion.Major -eq 14 -and $MajorMinorVersion.Minor -ge 50) {
    Write-Output "VS2026 detected (MSVC 14.50+). Skipping VCToolsVersion override to allow MSBuild auto-selection."
} Else {
    Write-Output "Updating VCToolsVersion environment variable for job"
    Write-Output "##vso[task.setvariable variable=VCToolsVersion]$LatestVCToolsVersion"
}
