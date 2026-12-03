[CmdletBinding()]
# todo: send in arch / conf, could send in actual path
Param(
    [Parameter(Mandatory = $True, Position = 1)]
    [AllowEmptyString()]
    [string]$targetDir = $PSScriptRoot + '/../extractedMsi/File',
    [switch]$WinmdOnly
)

$DirPath = $targetDir; #this file is in pipeline, we need root.
$filePatterns = @('*.exe', '*.dll', '*.winmd', '*.ttf', 'PTCustomActions')
if ($WinmdOnly) {
    # MSIX payloads need the same metadata signature check without MSI version rules.
    $filePatterns = @('*.winmd')
}
# The MSI media check verifies the extracted Monaco Codicon font against its source hash.
$items = Get-ChildItem -Path $DirPath -File -Include $filePatterns -Recurse -Force -ErrorAction SilentlyContinue |
    Where-Object Name -ne 'MonacoPreviewHandlerMonacoAssetsFiles_File_codicon.ttf'
$versionExceptions = @(
    "AdaptiveCards.Templating.dll",
    "Microsoft.Windows.ApplicationModel.DynamicDependency.Projection.dll",
    "Microsoft.Windows.ApplicationModel.Resources.Projection.dll",
    "Microsoft.Windows.ApplicationModel.WindowsAppRuntime.Projection.dll",
    "Microsoft.Windows.AppLifecycle.Projection.dll",
    "Microsoft.Windows.System.Power.Projection.dll",
    "Microsoft.Windows.Widgets.Providers.Projection.dll",
    "Microsoft.WindowsAppRuntime.Bootstrap.Net.dll",
    "Microsoft.Xaml.Interactions.dll",
    "Microsoft.Xaml.Interactivity.dll",
    "hyjiacan.py4n.dll",
    "TraceReloggerLib.dll",
    "Microsoft.WindowsAppRuntime.Release.Net.dll",
    "Microsoft.Windows.Widgets.Projection.dll",
    "WinRT.Host.Shim.dll",
    "WyHash.dll",
    "Microsoft.Recognizers.Text.DataTypes.TimexExpression.dll",
    "ObjectModelCsProjection.dll",
    "RendererCsProjection.dll",
    "Microsoft.ML.OnnxRuntime.dll") -join '|';
$nullVersionExceptions = @(
    "SkiaSharp.Views.WinUI.Native.dll",
    "libSkiaSharp.dll",
    "codicon.ttf",
    "e_sqlite3.dll",
    "getfilesiginforedist.dll",
    "vcamp140_app.dll",
    "vcruntime140_app.dll",
    "vcruntime140_1_app.dll",
    "msvcp140_app.dll",
    "marshal.dll",
    "Microsoft.Toolkit.Win32.UI.XamlHost.dll",
    "Microsoft.UI.Composition.OSSupport.dll",
    "Microsoft.UI.Windowing.dll",
    "Microsoft.UI.Xaml.Internal.dll",
    "Microsoft.Windows.ApplicationModel.Resources.dll",
    "Microsoft.WindowsAppRuntime.dll",
    "Microsoft.WindowsAppRuntime.Bootstrap.dll",
    "MRM.dll",
    "PushNotificationsLongRunningTask.ProxyStub.dll",
    "WindowsAppSdk.AppxDeploymentExtensions.Desktop.dll",
    "System.Diagnostics.EventLog.Messages.dll",
    "Microsoft.Windows.Widgets.dll",
    "AdaptiveCards.ObjectModel.WinUI3.dll",
    "AdaptiveCards.Rendering.WinUI3.dll"
    ) -join '|';
# Microsoft.WSL.Containers 3.0.3 ships these two signed DLLs without a FileVersion.
# Pin the actual bytes rather than exempting every future SDK payload with the same name.
$unversionedWslSdkHashes = @(
    '3C7CF0AF5315B500B54D4FD40C21CC5D81D8176DEE25D361C354E93D93E65383', # x64
    '447561431DC6DD71285D9ECB1ABD12B7BE20D940A17CFD6CD39B2AC8E91CA28B'  # ARM64
)
$totalFailure = 0;

Write-Host $DirPath;

if (-not (Test-Path $DirPath)) {
    Write-Error "Folder does not exist!"
}

Write-Host "Total items: " $items.Count

if ($items.Count -eq 0) {
    # no items means something bad happened.  We should fail ASAP
    exit 1;
}

$items | ForEach-Object {
    # WinRT metadata does not require a FileVersion resource, but still needs a valid signature.
    if ($_.Extension -ne '.winmd') {
        if ($_.VersionInfo.FileVersion -eq "0.0.0.0" -and $_.Name -notmatch $versionExceptions) {
            # These items are exceptions that actually have the 0.0.0.0 version.
            Write-Host "Version set to 0.0.0.0: " + $_.FullName
            $totalFailure++;
        }
        if ($_.VersionInfo.FileVersion -eq "1.0.0.0" -and $_.Name -notmatch $versionExceptions) {
            # These items are exceptions that actually have the 1.0.0.0 version.
            Write-Host "Version set to 1.0.0.0: " + $_.FullName
            $totalFailure++;
        }
        elseif ($_.VersionInfo.FileVersion -eq $null -and $_.Name -notmatch $nullVersionExceptions) {
            # These items are exceptions that actually a version not set.
            $knownWslSdk = $_.Name -in 'wslcsdk.dll', 'PowerScripts_File_wslcsdk.dll' -and
                (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256 -ErrorAction Stop).Hash -in $unversionedWslSdkHashes
            if (-not $knownWslSdk) {
                Write-Host "Version not set: " + $_.FullName
                $totalFailure++;
            }
        }
    }

    $auth = Get-AuthenticodeSignature -LiteralPath $_.FullName
    if ($null -eq $auth.SignerCertificate -or $auth.Status -ne 'Valid') {
        Write-Host "Invalid signature ($($auth.Status)): $($_.FullName)"
        $totalFailure++;
    }
}

if ($totalFailure -gt 0) {
    Write-Error "Some items had issues."
    exit 1
}

exit 0
