# Copyright (c) Microsoft Corporation
# The Microsoft Corporation licenses this file to you under the MIT license.
# See the LICENSE file in the project root for more information.

#Requires -Version 7.0
. "$PSScriptRoot\..\WinAppCli.Common.ps1"
. "$PSScriptRoot\..\mwb\MwbSandboxCi.Common.ps1"
$buildPath = Join-Path $PSScriptRoot '..\mwb\New-MwbSandboxCiArtifact.ps1'
$tokens = $null
$parseErrors = $null
$buildAst = [Management.Automation.Language.Parser]::ParseFile($buildPath, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors) { throw 'MWB CI preparation contains PowerShell parse errors.' }
# Load definitions only: no downloads, native compiler execution, OS mutation, or UI.
foreach ($name in @('Get-MwbCiCrossgen2', 'Invoke-MwbCiBuildCommand', 'Get-MwbCiRuntimeVersion',
    'Get-MwbCiFileVersion', 'Get-MwbCiPreparationPaths', 'Get-MwbCiDebugUcrtPath', 'Get-MwbCiWindowsTargetVersion')) {
    $definition = $buildAst.Find({
        param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name
    }, $true)
    . ([scriptblock]::Create($definition.Extent.Text))
}

function New-CiBundleFixture {
    param([string] $Root)

    $bundle = Join-Path $Root 'mwb-sandbox-ci'
    $null = New-Item -ItemType Directory -Path (Join-Path $bundle 'winapp-cli')
    $runtimeFiles = @('PowerToys.exe', 'PowerToys.MouseWithoutBorders.exe',
        'PowerToys.MouseWithoutBorders.dll', 'PowerToys.MouseWithoutBordersHelper.exe',
        'WinUI3Apps\PowerToys.Settings.exe', 'WinUI3Apps\PowerToys.QuickAccess.exe',
        'Microsoft.VisualBasic.dll', 'WinUI3Apps\Microsoft.VisualBasic.dll', 'WinUI3Apps\Nested\Microsoft.VisualBasic.dll',
        'PowerToys.FancyZonesModuleInterface.dll', 'PowerToys.MouseWithoutBordersModuleInterface.dll')
    $stage = Join-Path $Root 'fixture-files'
    $entries = foreach ($name in $runtimeFiles) {
        $file = Join-Path $stage $name
        $null = New-Item -ItemType Directory -Path (Split-Path $file) -Force
        # The nested copy shares the WinUI3Apps image, not the root image.
        Set-Content -LiteralPath $file -Value "nonexecutable fixture: $($name.Replace('Nested\', ''))"
        @{ Path = $name; Sha256 = (Get-FileHash -LiteralPath $file).Hash }
    }
    $archive = Join-Path $bundle 'runtime.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $archive)
    $archiveHash = (Get-FileHash -LiteralPath $archive).Hash
    $uiTestBuild = @{ SourceRevision = 'a' * 40; Path = 'PowerToys.MouseWithoutBorders.dll'; Sha256 = 'c' * 64 }
    @{ Sha256 = $archiveHash; FileCount = $runtimeFiles.Count; Files = $runtimeFiles
        Configuration = 'Release'; UiTestBuild = $uiTestBuild; ArchivePath = $archive; ProductRoot = $stage; Length = (Get-Item $archive).Length
        RunnerModules = @{ SourceSha256 = 'b' * 64; Modules = @('PowerToys.FancyZonesModuleInterface.dll', 'PowerToys.MouseWithoutBordersModuleInterface.dll') } } |
        ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$archive.manifest.json"
    $pin = Get-WinAppCliRelease
    $cli = foreach ($name in $pin.Files) {
        $file = Join-Path $bundle "winapp-cli\$name"
        Set-Content -LiteralPath $file -Value "nonexecutable CLI fixture: $name"
        @{ Path = $name; Sha256 = (Get-FileHash -LiteralPath $file).Hash }
    }
    $manifest = @{
        FormatVersion = 3; SourceRevision = 'a' * 40; Platform = 'x64'; Configuration = 'Release'
        Runtime = @{
            Sha256 = $archiveHash; ManifestSha256 = (Get-FileHash -LiteralPath "$archive.manifest.json").Hash
            ReadyToRun = $false; UiTestBuild = $uiTestBuild; Files = @($entries)
        }
        WinAppCli = @{
            Repository = $pin.Repository; Tag = $pin.Tag; Version = $pin.Version
            Asset = $pin.Asset; Sha256 = $pin.Sha256; Files = @($cli)
        }
    }
    $manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $bundle 'manifest.json')
    $manifest
}

function Get-CiShortPathFixture {
    $fileSystem = $null
    try {
        $fileSystem = New-Object -ComObject Scripting.FileSystemObject
        foreach ($path in @($TestDrive, $env:ProgramFiles, $env:USERPROFILE)) {
            $folder = $null
            try {
                $longPath = (Get-Item -LiteralPath $path -Force).FullName.TrimEnd('\')
                $folder = $fileSystem.GetFolder($longPath)
                $shortPath = [string]$folder.ShortPath
                if ($shortPath -ine $longPath) {
                    return [pscustomobject]@{ LongPath = $longPath; ShortPath = $shortPath }
                }
            }
            finally {
                if ($null -ne $folder) { $null = [Runtime.InteropServices.Marshal]::ReleaseComObject($folder) }
            }
        }
    }
    finally {
        if ($null -ne $fileSystem) { $null = [Runtime.InteropServices.Marshal]::ReleaseComObject($fileSystem) }
    }
}

Describe 'MWB CI test-build configuration guard' {
    It 'requires the isolated binary for Release while preserving Debug diagnostics' {
        $guard = $buildAst.Find({
            param($node)
            $node -is [Management.Automation.Language.IfStatementAst] -and
                $node.Extent.Text -like '*Release MWB CI bundles require an explicit isolated MwbUiTestBinaryPath*'
        }, $true)
        $guard | Should Not BeNullOrEmpty
        $validate = [scriptblock]::Create(
            'param([string]$Configuration, [string]$MwbUiTestBinaryPath)' + [Environment]::NewLine + $guard.Extent.Text)
        { & $validate Release '' } | Should Throw 'explicit isolated MwbUiTestBinaryPath'
        { & $validate Debug '' } | Should Not Throw
        { & $validate Release 'C:\fixture\PowerToys.MouseWithoutBorders.dll' } | Should Not Throw
    }
}

Describe 'Pinned Windows SDK debug UCRT preparation' {
    It 'reads the pinned version with or without the MSBuild namespace' -TestCases @(
        @{ Namespace = '' }
        @{ Namespace = ' xmlns="http://schemas.microsoft.com/developer/msbuild/2003"' }
    ) {
        param($Namespace)
        [xml]$properties = "<Project$Namespace><PropertyGroup><WindowsTargetPlatformVersion>10.0.26100.0</WindowsTargetPlatformVersion></PropertyGroup></Project>"
        Get-MwbCiWindowsTargetVersion $properties | Should Be '10.0.26100.0'
    }

    It 'reads the actual contributor C++ property file rather than guessing a host SDK' {
        [xml]$properties = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\Cpp.Build.props') -Raw
        $version = Get-MwbCiWindowsTargetVersion $properties
        $version | Should Match '^\d+\.\d+\.\d+\.\d+$'
    }

    It 'rejects missing or conflicting target versions' -TestCases @(
        @{ Xml = '<Project/>' }
        @{ Xml = '<Project><PropertyGroup><WindowsTargetPlatformVersion>latest</WindowsTargetPlatformVersion></PropertyGroup></Project>' }
        @{ Xml = '<Project><PropertyGroup><WindowsTargetPlatformVersion>10.0.26100.0</WindowsTargetPlatformVersion><WindowsTargetPlatformVersion>10.0.22621.0</WindowsTargetPlatformVersion></PropertyGroup></Project>' }
    ) {
        param($Xml)
        { Get-MwbCiWindowsTargetVersion ([xml]$Xml) } | Should Throw 'one pinned C++ Windows SDK'
    }

    It 'selects only the requested architecture and pinned SDK version' -TestCases @(
        @{ Platform = 'x64' }
        @{ Platform = 'arm64' }
    ) {
        param($Platform)
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $file = Join-Path $root "bin\10.0.26100.0\$Platform\ucrt\ucrtbased.dll"
        $null = New-Item -ItemType Directory -Path (Split-Path $file) -Force
        Set-Content -LiteralPath $file -Value 'Nonexecutable path fixture'
        Get-MwbCiDebugUcrtPath $root '10.0.26100.0' $Platform | Should Be $file
    }

    It 'fails closed for a missing SDK debug runtime' {
        { Get-MwbCiDebugUcrtPath $TestDrive '10.0.26100.0' x64 } | Should Throw 'debug UCRT is missing'
    }

    It 'does not guess SDK versions or accept a relative SDK root' -TestCases @(
        @{ Root = 'relative'; Version = '10.0.26100.0' }
        @{ Root = 'C:\Windows'; Version = '..\other' }
        @{ Root = 'C:\Windows'; Version = 'latest' }
    ) {
        param($Root, $Version)
        { Get-MwbCiDebugUcrtPath $Root $Version x64 } | Should Throw 'explicit installed Windows SDK root'
    }

    It 'passes the pinned SDK sidecar only to private runtime preparation' {
        $source = Get-Content -LiteralPath $buildPath -Raw
        $source | Should Match 'Cpp.Build.props'
        $source | Should Match '\$options.DebugUcrtPath = Get-MwbCiDebugUcrtPath'
        $source | Should Match '-Platform \$Platform -Configuration \$Configuration -MwbUiTestBinaryPath \$MwbUiTestBinaryPath'
        $source | Should Match '-SourceRevision \$SourceRevision @options'
        $source | Should Match "if \(\`$Configuration -eq 'Debug'\)"
        $source | Should Not Match 'Copy-Item.*\$product.*ucrtbased'
    }
}

Describe 'Canonical CI preparation path containment' {
    BeforeEach {
        $fixtureRoot = (New-Item -ItemType Directory -Path (Join-Path $TestDrive ([guid]::NewGuid().ToString('N')))).FullName
        $sourceRoot = Join-Path $fixtureRoot 'source'
        $productRoot = Join-Path $sourceRoot 'x64\Release'
        $outputRoot = Join-Path $fixtureRoot 'output\bundle'
        $workRoot = Join-Path $fixtureRoot 'work\audit'
        $Platform = 'x64'
        $null = New-Item -ItemType Directory -Path $productRoot -Force
        Set-Content -LiteralPath (Join-Path $productRoot 'PowerToys.MouseWithoutBorders.dll') -Value 'inert fixture'
    }

    It 'returns canonical identities without creating output or work directories' {
        $result = Get-MwbCiPreparationPaths $productRoot $outputRoot $workRoot $sourceRoot
        $result.ProductRoot | Should Be (Get-Item -LiteralPath $productRoot).FullName
        $result.SourceRoot | Should Be (Get-Item -LiteralPath $sourceRoot).FullName
        $result.OutputRoot | Should Be $outputRoot
        $result.WorkRoot | Should Be $workRoot
        Test-Path -LiteralPath $outputRoot | Should Be $false
        Test-Path -LiteralPath $workRoot | Should Be $false
    }

    It 'accepts distinct sibling names rather than comparing raw string prefixes' {
        $result = Get-MwbCiPreparationPaths $productRoot (Join-Path $fixtureRoot 'bundle') `
            (Join-Path $fixtureRoot 'bundle-work') $sourceRoot
        $result.WorkRoot | Should Be (Join-Path $fixtureRoot 'bundle-work')
    }

    It 'requires the filesystem provider for every identity' -TestCases @(
        @{ Parameter = 'ProductRoot' }; @{ Parameter = 'SourceRoot' }
        @{ Parameter = 'OutputRoot' }; @{ Parameter = 'WorkRoot' }
    ) {
        param($Parameter)
        $parameters = @{ ProductRoot = $productRoot; SourceRoot = $sourceRoot; OutputRoot = $outputRoot; WorkRoot = $workRoot }
        $parameters[$Parameter] = 'Env:PATH'
        { Get-MwbCiPreparationPaths @parameters } | Should Throw 'FileSystem provider'
    }

    It 'rejects a missing descendant with a file instead of a directory ancestor' {
        $ancestor = Join-Path $fixtureRoot 'file'
        Set-Content -LiteralPath $ancestor -Value 'inert fixture'
        { Resolve-MwbCiFileSystemPath (Join-Path $ancestor 'missing\bundle') -AllowMissing } |
            Should Throw 'non-directory ancestor'
    }

    It 'normalizes product, source and missing destinations through a real PSDrive' {
        $driveName = 'MwbCi' + [guid]::NewGuid().ToString('N')
        $null = New-PSDrive -Name $driveName -PSProvider FileSystem -Root $fixtureRoot
        try {
            $result = Get-MwbCiPreparationPaths "${driveName}:\source\x64\Release" "${driveName}:\output\bundle" `
                "${driveName}:\work\audit" "${driveName}:\source"
            $result.ProductRoot | Should Be $productRoot
            $result.SourceRoot | Should Be $sourceRoot
            $result.OutputRoot | Should Be $outputRoot
            $result.WorkRoot | Should Be $workRoot
        }
        finally { Remove-PSDrive -Name $driveName }
    }

    It 'rejects product containment through mixed PSDrive/native aliases' -TestCases @(
        @{ SourceAlias = $true; DestinationAlias = $false }
        @{ SourceAlias = $false; DestinationAlias = $true }
        @{ SourceAlias = $true; DestinationAlias = $true }
    ) {
        param($SourceAlias, $DestinationAlias)
        $driveName = 'MwbCi' + [guid]::NewGuid().ToString('N')
        $null = New-PSDrive -Name $driveName -PSProvider FileSystem -Root $productRoot
        try {
            $product = if ($SourceAlias) { "${driveName}:\" } else { $productRoot }
            $destination = if ($DestinationAlias) { "${driveName}:\missing\bundle" } else { Join-Path $productRoot 'missing\bundle' }
            { Get-MwbCiPreparationPaths $product $destination $workRoot $sourceRoot } | Should Throw 'outside the original product'
            { Get-MwbCiPreparationPaths $product $outputRoot $destination $sourceRoot } | Should Throw 'outside the original product'
        }
        finally { Remove-PSDrive -Name $driveName }
    }

    It 'rejects source-checkout containment through a PSDrive alias' {
        $driveName = 'MwbCi' + [guid]::NewGuid().ToString('N')
        $null = New-PSDrive -Name $driveName -PSProvider FileSystem -Root $sourceRoot
        try {
            $nested = Join-Path $sourceRoot 'missing\audit'
            { Get-MwbCiPreparationPaths $productRoot $outputRoot $nested "${driveName}:\" } |
                Should Throw 'outside the source checkout'
            { Get-MwbCiPreparationPaths $productRoot "${driveName}:\missing\bundle" $workRoot $sourceRoot } |
                Should Throw 'outside the source checkout'
        }
        finally { Remove-PSDrive -Name $driveName }
    }

    It 'rejects overlapping new bundle/work paths through PSDrive aliases' -TestCases @(
        @{ Output = 'missing\bundle'; Work = 'missing\bundle' }
        @{ Output = 'missing\bundle'; Work = 'missing\bundle\work' }
        @{ Output = 'missing\bundle\output'; Work = 'missing\bundle' }
    ) {
        param($Output, $Work)
        $driveName = 'MwbCi' + [guid]::NewGuid().ToString('N')
        $null = New-PSDrive -Name $driveName -PSProvider FileSystem -Root $fixtureRoot
        try {
            { Get-MwbCiPreparationPaths $productRoot (Join-Path $fixtureRoot $Output) "${driveName}:\$Work" $sourceRoot } |
                Should Throw 'outside the source checkout and published bundle'
        }
        finally { Remove-PSDrive -Name $driveName }
    }

    It 'rejects real DOS long/short product and source containment before preparation' {
        $alias = Get-CiShortPathFixture
        if ($null -eq $alias) {
            Set-TestInconclusive 'No existing DOS short-path alias is available on this host; deterministic PSDrive coverage remains active.'
            return
        }
        foreach ($shortSource in @($true, $false)) {
            $source = if ($shortSource) { $alias.ShortPath } else { $alias.LongPath }
            $destinationRoot = if ($shortSource) { $alias.LongPath } else { $alias.ShortPath }
            $destination = Join-Path $destinationRoot ("mwb-ci-missing-" + [guid]::NewGuid().ToString('N') + '\deeper')
            { Get-MwbCiPreparationPaths $source $destination $workRoot $sourceRoot } | Should Throw 'outside the original product'
            { Get-MwbCiPreparationPaths $source $outputRoot $destination $sourceRoot } | Should Throw 'outside the original product'
            { Get-MwbCiPreparationPaths $productRoot $outputRoot $destination $source } | Should Throw 'outside the source checkout'
            { Get-MwbCiPreparationPaths $productRoot $destination $workRoot $source } | Should Throw 'outside the source checkout'
            Test-Path -LiteralPath $destination | Should Be $false
        }
    }

    It 'rejects real DOS aliases of identical or nested missing bundle/work directories' {
        $alias = Get-CiShortPathFixture
        if ($null -eq $alias) {
            Set-TestInconclusive 'No existing DOS short-path alias is available on this host; deterministic PSDrive coverage remains active.'
            return
        }
        $leaf = 'mwb-ci-missing-' + [guid]::NewGuid().ToString('N')
        $longOutput = Join-Path $alias.LongPath $leaf
        $shortOutput = Join-Path $alias.ShortPath $leaf
        foreach ($pair in @(
            @($longOutput, $shortOutput),
            @($longOutput, (Join-Path $shortOutput 'work')),
            @((Join-Path $longOutput 'output'), $shortOutput))) {
            { Get-MwbCiPreparationPaths $productRoot $pair[0] $pair[1] $sourceRoot } |
                Should Throw 'outside the source checkout and published bundle'
        }
        Test-Path -LiteralPath $longOutput | Should Be $false
    }
}

Describe 'MWB CI manifest and initializer agreement' {
    BeforeAll {
        $tokens = $null
        $errors = $null
        $ci = [Management.Automation.Language.Parser]::ParseFile(
            (Join-Path $PSScriptRoot '..\mwb\mwbSandboxExperiment.ps1'), [ref]$tokens, [ref]$errors)
        if ($errors.Count) { throw 'CI manifest script contains parse errors.' }
        $assignment = $ci.Find({
            param($node)
            $node -is [Management.Automation.Language.AssignmentStatementAst] -and
                $node.Left.Extent.Text -ceq '$previewPath'
        }, $true)
        $script:legacyPreviewManifest = [scriptblock]::Create($assignment.Extent.Text + @'

@{ SandboxBackend = 'Legacy'; SandboxWinAppPath = $previewPath } | ConvertTo-Json | ConvertFrom-Json
'@)
        $guard = $ci.Find({
            param($node)
            $node -is [Management.Automation.Language.IfStatementAst] -and
                $node.Clauses[0].Item1.Extent.Text -match '\$marker\.SandboxBackend'
        }, $true)
        $script:backendGuard = [scriptblock]::Create('param($marker,$manifest)' + "`n" + $guard.Extent.Text)
        $initializer = [Management.Automation.Language.Parser]::ParseFile(
            (Join-Path $PSScriptRoot '..\..\src\modules\MouseWithoutBorders\MouseWithoutBorders.UITests\Scripts\Initialize-AutonomousHost.ps1'),
            [ref]$tokens, [ref]$errors)
        if ($errors.Count) { throw 'Initializer parameter contract contains parse errors.' }
        $script:bindInitializer = [scriptblock]::Create($initializer.ParamBlock.Extent.Text + @'

@{ SandboxBackend = $SandboxBackend; SandboxWinAppPath = $SandboxWinAppPath } | ConvertTo-Json | ConvertFrom-Json
'@)
    }

    It 'round-trips the Legacy optional preview path consistently without provisioning' {
        $manifest = & $script:legacyPreviewManifest
        $marker = & $script:bindInitializer -ProductRoot 'C:\fixture' -TestUser 'VM\standard' -GuestArchivePath 'C:\fixture.zip'
        $manifest.SandboxWinAppPath.GetType().FullName | Should Be 'System.String'
        $marker.SandboxWinAppPath.GetType().FullName | Should Be 'System.String'
        { & $script:backendGuard $marker $manifest } | Should Not Throw
    }

    It 'accepts the exact modern path and still rejects changed identities' {
        $manifest = @{ SandboxBackend = 'WinApp'; SandboxWinAppPath = 'C:\preview\winapp.exe' } |
            ConvertTo-Json | ConvertFrom-Json
        $marker = & $script:bindInitializer -ProductRoot 'C:\fixture' -TestUser 'VM\standard' `
            -GuestArchivePath 'C:\fixture.zip' -SandboxBackend WinApp -SandboxWinAppPath $manifest.SandboxWinAppPath
        { & $script:backendGuard $marker $manifest } | Should Not Throw
        $marker.SandboxWinAppPath = 'C:\different\winapp.exe'
        { & $script:backendGuard $marker $manifest } | Should Throw 'changed after preparation'
        $marker.SandboxWinAppPath = $manifest.SandboxWinAppPath
        $marker.SandboxBackend = 'Legacy'
        { & $script:backendGuard $marker $manifest } | Should Throw 'changed after preparation'
    }
}

Describe 'Explicit MWB CI hybrid backend selection' {
    It 'retains Win10 Legacy while selecting modern only for the Win11 x64/ARM64 jobs' -TestCases @(
        @{ Platform = 'x64Win10'; Build = 19044; Expected = 'Legacy' }
        @{ Platform = 'x64Win10'; Build = 19045; Expected = 'Legacy' }
        @{ Platform = 'x64Win11'; Build = 26100; Expected = 'WinApp' }
        @{ Platform = 'x64Win11'; Build = 26200; Expected = 'WinApp' }
        @{ Platform = 'arm64'; Build = 26100; Expected = 'WinApp' }
        @{ Platform = 'arm64'; Build = 26200; Expected = 'WinApp' }
    ) {
        param($Platform, $Build, $Expected)
        Get-MwbCiBackend $Platform $Build | Should Be $Expected
    }

    It 'blocks missing modern OS prerequisites and mismatched images without fallback' -TestCases @(
        @{ Platform = 'x64Win11'; Build = 22631 }
        @{ Platform = 'x64Win11'; Build = 19045 }
        @{ Platform = 'x64Win10'; Build = 26100 }
        @{ Platform = 'arm64'; Build = 22631 }
        @{ Platform = 'arm64'; Build = 19045 }
        @{ Platform = 'arm64Win10'; Build = 19044 }
        @{ Platform = ''; Build = 26100 }
    ) {
        param($Platform, $Build)
        { Get-MwbCiBackend $Platform $Build } | Should Throw 'BLOCKED_INFRASTRUCTURE'
    }
}

Describe 'Explicit MWB CI test-platform architecture mapping' {
    It 'maps each test platform to its unambiguous build architecture' -TestCases @(
        @{ Platform = 'x64Win10'; Expected = 'x64' }
        @{ Platform = 'x64Win11'; Expected = 'x64' }
        @{ Platform = 'arm64'; Expected = 'arm64' }
    ) {
        param($Platform, $Expected)
        Get-MwbCiArchitecture $Platform | Should Be $Expected
    }

    It 'rejects unrecognized test platforms rather than guessing an architecture' -TestCases @(
        @{ Platform = 'arm64Win10' }; @{ Platform = 'arm64Win11' }; @{ Platform = 'x86' }; @{ Platform = '' }
    ) {
        param($Platform)
        { Get-MwbCiArchitecture $Platform } | Should Throw 'BLOCKED_INFRASTRUCTURE'
    }
}

Describe 'Native CI compiler preparation command streams' {
    BeforeEach {
        $WorkRoot = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $directory = Join-Path $WorkRoot 'command'
        $null = New-Item -ItemType Directory -Path $directory, (Join-Path $WorkRoot 'scratch')
        $DotNetPath = (Get-Process -Id $PID).Path
        $powerShell = $DotNetPath
        $log = Join-Path $WorkRoot 'command.log'
    }

    It 'returns stdout only from a real native command while logging both streams' {
        $command = "[Console]::Out.Write('machine-identity'); [Console]::Error.Write('diagnostic-only'); exit 0"
        $result = Invoke-MwbCiBuildCommand $powerShell @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $command) `
            $directory $log 30
        $result | Should Be 'machine-identity'
        $text = Get-Content -LiteralPath $log -Raw
        $text | Should Match '\[stdout\]\r?\nmachine-identity'
        $text | Should Match '\[stderr\]\r?\ndiagnostic-only'
    }

    It 'does not turn stderr-only output into a machine identity' {
        $command = "[Console]::Error.Write('diagnostic-only'); exit 0"
        $result = Invoke-MwbCiBuildCommand $powerShell @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $command) `
            $directory $log 30
        $result | Should BeNullOrEmpty
        Get-Content -LiteralPath $log -Raw | Should Match 'diagnostic-only'
    }

    It 'retains both native streams before rejecting a nonzero exit code' {
        $command = "[Console]::Out.Write('stdout evidence'); [Console]::Error.Write('stderr evidence'); exit 37"
        {
            Invoke-MwbCiBuildCommand $powerShell @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $command) `
                $directory $log 30
        } | Should Throw 'exit 37'
        $text = Get-Content -LiteralPath $log -Raw
        $text | Should Match 'stdout evidence'
        $text | Should Match 'stderr evidence'
    }

}

Describe 'Build-only pinned SDK compiler resolution' {
    BeforeEach {
        $directory = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $nuGetConfig = (Get-Item -LiteralPath (Join-Path $PSScriptRoot '..\..\nuget.config')).FullName
        $DotNetPath = Join-Path $TestDrive 'fixture-sdk\dotnet.exe'
        $savedNuGetPackages = $env:NUGET_PACKAGES
        $env:NUGET_PACKAGES = Join-Path $TestDrive ("fixture-package-cache-" + [guid]::NewGuid().ToString('N'))
        Mock Invoke-MwbCiBuildCommand {
            param($Executable, $Arguments, $Directory)
            $compiler = Join-Path $Directory 'packages\microsoft.netcore.app.crossgen2.win-x64\10.0.12\tools\crossgen2.exe'
            $null = New-Item -ItemType Directory -Path (Split-Path $compiler) -Force
            Set-Content -LiteralPath $compiler -Value 'nonexecutable compiler fixture'
        }
    }

    AfterEach {
        $env:NUGET_PACKAGES = $savedNuGetPackages
    }

    It 'reuses an exact already-restored native SDK compiler without downloading again' {
        $nativeRoot = Join-Path $env:NUGET_PACKAGES 'microsoft.netcore.app.crossgen2.win-x64\10.0.12\tools'
        $null = New-Item -ItemType Directory -Path $nativeRoot -Force
        foreach ($name in @('crossgen2.exe', 'jitinterface_x64.dll', 'clrjit_win_x64_x64.dll')) {
            Set-Content -LiteralPath (Join-Path $nativeRoot $name) -Value 'nonexecutable compiler fixture'
        }
        Get-MwbCiCrossgen2 '10.0.12' $directory $nuGetConfig | Should Be (Join-Path $nativeRoot 'crossgen2.exe')
        Assert-MockCalled Invoke-MwbCiBuildCommand -Times 0 -Exactly -Scope It
        Test-Path -LiteralPath $directory | Should Be $false
    }

    It 'reuses the same host x64 compiler package for an ARM64 cross-compilation target' {
        $nativeRoot = Join-Path $env:NUGET_PACKAGES 'microsoft.netcore.app.crossgen2.win-x64\10.0.12\tools'
        $null = New-Item -ItemType Directory -Path $nativeRoot -Force
        foreach ($name in @('crossgen2.exe', 'jitinterface_x64.dll', 'clrjit_universal_arm64_x64.dll')) {
            Set-Content -LiteralPath (Join-Path $nativeRoot $name) -Value 'nonexecutable compiler fixture'
        }
        Get-MwbCiCrossgen2 '10.0.12' $directory $nuGetConfig -TargetArchitecture arm64 | Should Be (Join-Path $nativeRoot 'crossgen2.exe')
        Assert-MockCalled Invoke-MwbCiBuildCommand -Times 0 -Exactly -Scope It
        Test-Path -LiteralPath $directory | Should Be $false
    }

    It 'does not reuse an x64-only staged compiler for an ARM64 target missing its universal JIT' {
        $nativeRoot = Join-Path $env:NUGET_PACKAGES 'microsoft.netcore.app.crossgen2.win-x64\10.0.12\tools'
        $null = New-Item -ItemType Directory -Path $nativeRoot -Force
        foreach ($name in @('crossgen2.exe', 'jitinterface_x64.dll', 'clrjit_win_x64_x64.dll')) {
            Set-Content -LiteralPath (Join-Path $nativeRoot $name) -Value 'nonexecutable compiler fixture'
        }
        Get-MwbCiCrossgen2 '10.0.12' $directory $nuGetConfig -TargetArchitecture arm64 | Should Not Be (Join-Path $nativeRoot 'crossgen2.exe')
        Assert-MockCalled Invoke-MwbCiBuildCommand -Times 1 -Exactly -Scope It
    }

    It 'restores the exact SDK native Crossgen2 package through the repository NuGet config' {
        $compiler = Get-MwbCiCrossgen2 '10.0.12' $directory $nuGetConfig
        $compiler | Should Match 'crossgen2\.win-x64\\10\.0\.12\\tools\\crossgen2\.exe$'
        Get-Content -LiteralPath (Join-Path $directory 'compiler.csproj') -Raw |
            Should Match 'PackageDownload Include="Microsoft.NETCore.App.Crossgen2.win-x64" Version="\[10.0.12\]"'
        Assert-MockCalled Invoke-MwbCiBuildCommand -Times 1 -Exactly -Scope It -ParameterFilter {
            $configIndex = [array]::IndexOf($Arguments, '--configfile')
            $Arguments[0] -eq 'restore' -and $configIndex -ge 0 -and
                $Arguments[$configIndex + 1] -eq $nuGetConfig -and $Arguments -notcontains '--source'
        }
    }

    It 'rejects floating or injected package versions before touching NuGet' -TestCases @(
        @{ Version = 'latest' }; @{ Version = '10.0.*' }; @{ Version = '10.0.12" />' }
    ) {
        param($Version)
        { Get-MwbCiCrossgen2 $Version $directory $nuGetConfig } | Should Throw 'exact stable runtime'
        Assert-MockCalled Invoke-MwbCiBuildCommand -Times 0 -Exactly -Scope It
        Test-Path -LiteralPath $directory | Should Be $false
    }

    It 'does not silently substitute a different compiler when a package is incomplete' {
        Mock Invoke-MwbCiBuildCommand {}
        { Get-MwbCiCrossgen2 '10.0.12' $directory $nuGetConfig } | Should Throw 'did not contain'
    }

    It 'pins the actual serviced CoreLib version rather than an older runtimeconfig declaration' {
        Mock Get-MwbCiFileVersion {
            [pscustomobject]@{ ProductVersion = '10.0.12-servicing.26422.108+' + ('a' * 40) }
        }
        Get-MwbCiRuntimeVersion $TestDrive | Should Be '10.0.12'
        Assert-MockCalled Get-MwbCiFileVersion -Times 1 -Exactly -Scope It -ParameterFilter {
            $Path -like '*\System.Private.CoreLib.dll'
        }
    }

    It 'rejects nonsemantic file-version resources rather than guessing a compiler version' {
        Mock Get-MwbCiFileVersion {
            [pscustomobject]@{ ProductVersion = '10,0,1226,42308 @Commit: ' + ('a' * 40) }
        }
        { Get-MwbCiRuntimeVersion $TestDrive } | Should Throw 'identifiable self-contained CLR'
    }
}

Describe 'Portable release native architecture validation' {
    BeforeEach {
        $image = Join-Path $TestDrive 'native-fixture.bin'
        $bytes = [byte[]]::new(1024)
        [BitConverter]::GetBytes([uint16]0x5A4D).CopyTo($bytes, 0)
        [BitConverter]::GetBytes([int]128).CopyTo($bytes, 0x3C)
        [BitConverter]::GetBytes([uint32]0x4550).CopyTo($bytes, 128)
        [BitConverter]::GetBytes([uint16]0x8664).CopyTo($bytes, 132)
        [BitConverter]::GetBytes([uint16]0x20B).CopyTo($bytes, 152)
        [IO.File]::WriteAllBytes($image, $bytes)
    }

    It 'accepts only an x64 PE32+ image without a CLR directory' {
        { Assert-WinAppCliNativeFile $image } | Should Not Throw
    }

    It 'rejects ARM64 output even when named winapp.exe and x64 is expected' {
        [BitConverter]::GetBytes([uint16]0xAA64).CopyTo($bytes, 132)
        [IO.File]::WriteAllBytes($image, $bytes)
        { Assert-WinAppCliNativeFile $image } | Should Throw 'not native x64'
    }

    It 'rejects a managed executable rather than requiring a test-host SDK' {
        [BitConverter]::GetBytes([uint64]1).CopyTo($bytes, (128 + 24 + 112 + (14 * 8)))
        [IO.File]::WriteAllBytes($image, $bytes)
        { Assert-WinAppCliNativeFile $image } | Should Throw 'managed runtime'
    }

    It 'accepts a native ARM64 PE32+ image without a CLR directory when ARM64 is requested' {
        [BitConverter]::GetBytes([uint16]0xAA64).CopyTo($bytes, 132)
        [IO.File]::WriteAllBytes($image, $bytes)
        { Assert-WinAppCliNativeFile $image -Platform arm64 } | Should Not Throw
    }

    It 'rejects x64 output when native ARM64 is expected' {
        { Assert-WinAppCliNativeFile $image -Platform arm64 } | Should Throw 'not native arm64'
    }

    It 'rejects the ARM64EC hybrid machine type when native ARM64 is expected' {
        [BitConverter]::GetBytes([uint16]0xA641).CopyTo($bytes, 132)
        [IO.File]::WriteAllBytes($image, $bytes)
        { Assert-WinAppCliNativeFile $image -Platform arm64 } | Should Throw 'not native arm64'
    }
}

Describe 'MWB CI bundle provenance and coherent host staging' {
    BeforeEach {
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $fixture = New-CiBundleFixture $root
        $bundleRoot = Join-Path $root 'mwb-sandbox-ci'
        $manifestPath = Join-Path $bundleRoot 'manifest.json'
    }

    It 'accepts the pinned Release build and extracts host files from the exact guest archive' {
        $bundle = Get-MwbCiBundle $root ('a' * 40)
        $hostRoot = Join-Path $root 'private-host'
        Expand-MwbCiRuntime (Join-Path $bundle.Root 'runtime.zip') $hostRoot $bundle.Manifest.Runtime.Files
        foreach ($entry in $fixture.Runtime.Files) {
            (Get-FileHash -LiteralPath (Join-Path $hostRoot $entry.Path)).Hash | Should Be $entry.Sha256
            (Get-FileHash -LiteralPath (Join-Path $root "fixture-files\$($entry.Path)")).Hash | Should Be $entry.Sha256
        }
        (Get-FileHash -LiteralPath (Join-Path $bundle.Root 'runtime.zip')).Hash | Should Be $fixture.Runtime.Sha256
    }

    It 'accepts an explicitly requested ARM64 bundle when the manifest actually declares ARM64' {
        $fixture.Platform = 'arm64'
        $pin = Get-WinAppCliRelease -Platform arm64
        $fixture.WinAppCli.Asset = $pin.Asset
        $fixture.WinAppCli.Sha256 = $pin.Sha256
        $fixture | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath
        (Get-MwbCiBundle $root ('a' * 40) -Platform arm64).Manifest.Platform | Should Be 'arm64'
    }

    It 'rejects an x64 CLI asset in an otherwise ARM64 bundle' {
        $fixture.Platform = 'arm64'
        $fixture | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath
        { Get-MwbCiBundle $root ('a' * 40) -Platform arm64 } | Should Throw 'provenance'
    }

    It 'rejects the old private-preview bundle format' {
        $fixture.FormatVersion = 1
        $fixture | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath
        { Get-MwbCiBundle $root ('a' * 40) } | Should Throw 'provenance'
    }

    It 'rejects a bundle without the isolated test-build provenance' {
        $fixture.Runtime.Remove('UiTestBuild')
        $fixture | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath
        { Get-MwbCiBundle $root ('a' * 40) } | Should Throw 'provenance'
    }

    It 'preserves explicit Debug diagnostic bundles without a Release-only test variant' {
        $runtimePath = Join-Path $bundleRoot 'runtime.zip.manifest.json'
        $runtime = Get-Content -LiteralPath $runtimePath -Raw | ConvertFrom-Json
        $runtime.Configuration = 'Debug'
        $runtime.PSObject.Properties.Remove('UiTestBuild')
        $runtime | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $runtimePath
        $fixture.Configuration = 'Debug'
        $fixture.Runtime.Remove('UiTestBuild')
        $fixture.Runtime.ManifestSha256 = (Get-FileHash -LiteralPath $runtimePath).Hash
        $fixture | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath
        (Get-MwbCiBundle $root ('a' * 40) -Configuration Debug).Manifest.Configuration | Should Be 'Debug'
    }

    It 'rejects mismatched test-build identity even when archive hashes match' -TestCases @(
        @{ Field = 'SourceRevision'; Value = 'b' * 40 }
        @{ Field = 'Path'; Value = 'other.dll' }
        @{ Field = 'Sha256'; Value = 'd' * 64 }
    ) {
        param($Field, $Value)
        $fixture.Runtime.UiTestBuild[$Field] = $Value
        $fixture | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath
        { Get-MwbCiBundle $root ('a' * 40) } | Should Throw 'provenance'
    }

    It 'rejects a Platform mismatch between the request and the actual manifest in either direction' -TestCases @(
        @{ ManifestPlatform = 'arm64'; RequestedPlatform = 'x64' }
        @{ ManifestPlatform = 'x64'; RequestedPlatform = 'arm64' }
    ) {
        param($ManifestPlatform, $RequestedPlatform)
        $fixture.Platform = $ManifestPlatform
        $fixture | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath
        { Get-MwbCiBundle $root ('a' * 40) -Platform $RequestedPlatform } | Should Throw 'provenance'
    }

    It 'blocks an old artifact without build preparation rather than repackaging on the test agent' {
        Remove-Item -LiteralPath $manifestPath
        { Get-MwbCiBundle $root ('a' * 40) } | Should Throw 'BLOCKED_INFRASTRUCTURE'
    }

    It 'rejects the wrong source revision' {
        { Get-MwbCiBundle $root ('b' * 40) } | Should Throw 'provenance'
    }

    It 'rejects the wrong configuration or architecture even when their contents hash correctly' -TestCases @(
        @{ Field = 'Configuration'; Value = 'Debug' }
        @{ Field = 'Platform'; Value = 'arm64' }
    ) {
        param($Field, $Value)
        $fixture[$Field] = $Value
        $fixture | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath
        { Get-MwbCiBundle $root ('a' * 40) } | Should Throw 'provenance'
    }

    It 'rejects changed official release provenance' -TestCases @(
        @{ Field = 'Repository' }; @{ Field = 'Tag' }; @{ Field = 'Sha256' }
        @{ Field = 'Version' }; @{ Field = 'Asset' }
    ) {
        param($Field)
        $fixture.WinAppCli[$Field] = 'changed'
        $fixture | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath
        { Get-MwbCiBundle $root ('a' * 40) } | Should Throw 'provenance'
    }

    It 'rejects tampered archive, packager provenance, and portable files' -TestCases @(
        @{ File = 'runtime.zip' }; @{ File = 'runtime.zip.manifest.json' }
        @{ File = 'winapp-cli\winapp.exe' }; @{ File = 'winapp-cli\libSkiaSharp.dll' }
    ) {
        param($File)
        Add-Content -LiteralPath (Join-Path $bundleRoot $File) -Value 'tampered'
        { Get-MwbCiBundle $root ('a' * 40) } | Should Throw 'hash mismatch'
    }

    It 'rejects unmanifested CLI state or credentials' {
        Set-Content -LiteralPath (Join-Path $bundleRoot 'winapp-cli\unexpected.json') -Value '{}'
        { Get-MwbCiBundle $root ('a' * 40) } | Should Throw 'unmanifested'
    }

    It 'requires the packager R2R verification manifest when R2R is selected' {
        $fixture.Runtime.ReadyToRun = $true
        $fixture | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath
        { Get-MwbCiBundle $root ('a' * 40) } | Should Throw 'runtime archive provenance'
    }

    It 'rejects a Release bundle missing the eagerly loaded native-module closure' {
        $runtimePath = Join-Path $bundleRoot 'runtime.zip.manifest.json'
        $runtime = Get-Content -LiteralPath $runtimePath -Raw | ConvertFrom-Json
        $runtime.RunnerModules.Modules += 'PowerToys.MissingModule.dll'
        $runtime | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $runtimePath
        $fixture.Runtime.ManifestSha256 = (Get-FileHash -LiteralPath $runtimePath).Hash
        $fixture | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath
        { Get-MwbCiBundle $root ('a' * 40) } | Should Throw 'Runner-required module'
    }

    It 'checks each path of same-name R2R assemblies across partitions (tampered: <TamperedPath>)' -TestCases @(
        @{ TamperedPath = '' }
        @{ TamperedPath = 'Microsoft.VisualBasic.dll' }
        @{ TamperedPath = 'WinUI3Apps\Microsoft.VisualBasic.dll' }
        @{ TamperedPath = 'WinUI3Apps\Nested\Microsoft.VisualBasic.dll' }
    ) {
        param($TamperedPath)
        $runtimePath = Join-Path $bundleRoot 'runtime.zip.manifest.json'
        $runtime = Get-Content -LiteralPath $runtimePath -Raw | ConvertFrom-Json
        $rootCopy = $fixture.Runtime.Files | Where-Object { $_.Path -eq 'Microsoft.VisualBasic.dll' }
        $winUiCopy = $fixture.Runtime.Files | Where-Object { $_.Path -eq 'WinUI3Apps\Microsoft.VisualBasic.dll' }
        $rootCopy.Sha256 | Should Not Be $winUiCopy.Sha256
        $verification = @{
            FormatVersion = 1; Configuration = 'Release'; ManagedILAndAttributesUnchanged = $true
            CompiledAssemblies = 2; VerifiedAssemblyCopies = 3
            Compiler = @{ Files = @('crossgen2', 'jitinterface', 'clrjit') }
            Assemblies = @(
                @{ Name = 'Microsoft.VisualBasic'; Partition = 'Root'; Paths = @($rootCopy.Path); OutputSha256 = $rootCopy.Sha256 }
                @{ Name = 'Microsoft.VisualBasic'; Partition = 'WinUI3Apps'
                    Paths = @($winUiCopy.Path, 'WinUI3Apps\Nested\Microsoft.VisualBasic.dll'); OutputSha256 = $winUiCopy.Sha256 }
            )
        }
        $runtime | Add-Member -NotePropertyName ReadyToRun -NotePropertyValue $verification
        $runtime | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $runtimePath
        $fixture.Runtime.ManifestSha256 = (Get-FileHash -LiteralPath $runtimePath).Hash
        $fixture.Runtime.ReadyToRun = $true
        if ($TamperedPath) {
            $entry = $fixture.Runtime.Files | Where-Object { $_.Path -eq $TamperedPath }
            $entry.Sha256 = '0' * 64
        }
        $fixture | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath
        if ($TamperedPath) {
            { Get-MwbCiBundle $root ('a' * 40) } | Should Throw 'output hashes disagree'
        } else {
            (Get-MwbCiBundle $root ('a' * 40)).Manifest.Runtime.ReadyToRun | Should Be $true
        }
    }

    It 'refuses to overwrite an existing host product' {
        $hostRoot = Join-Path $root 'fixture-files'
        { Expand-MwbCiRuntime (Join-Path $bundleRoot 'runtime.zip') $hostRoot $fixture.Runtime.Files } |
            Should Throw 'new private directory'
    }

    It 'rejects missing archive members before staging any host files' {
        $hostRoot = Join-Path $root 'private-host'
        $entries = @($fixture.Runtime.Files) + @{ Path = 'missing.dll'; Sha256 = 'A' * 64 }
        { Expand-MwbCiRuntime (Join-Path $bundleRoot 'runtime.zip') $hostRoot $entries } |
            Should Throw 'incomplete'
        Test-Path -LiteralPath $hostRoot | Should Be $false
    }

    It 'rejects unexpected zip members before staging any host files' {
        $hostRoot = Join-Path $root 'private-host'
        $entries = @($fixture.Runtime.Files | Select-Object -Skip 1)
        { Expand-MwbCiRuntime (Join-Path $bundleRoot 'runtime.zip') $hostRoot $entries } |
            Should Throw 'unexpected'
        Test-Path -LiteralPath $hostRoot | Should Be $false
    }

    It 'rejects path escapes, streams, and DOS aliases' -TestCases @(
        @{ Path = '..\other.exe' }; @{ Path = 'C:\other.exe' }; @{ Path = '\\server\other.exe' }
        @{ Path = 'file.dll:stream' }; @{ Path = '.\file.dll' }; @{ Path = 'sub\..\file.dll' }
        @{ Path = 'file.dll.' }; @{ Path = 'directory \file.dll' }
    ) {
        param($Path)
        { Get-MwbCiRelativePath $root $Path } | Should Throw 'relative file paths'
    }
}

Describe 'MWB gated preparation source contracts' {
    BeforeEach {
        $script = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\mwb\mwbSandboxExperiment.ps1') -Raw
        $build = $buildAst.Extent.Text
        $templates = Join-Path $PSScriptRoot '..\v2\templates'
        $job = Get-Content -LiteralPath (Join-Path $templates 'job-build-project.yml') -Raw
        $testJob = Get-Content -LiteralPath (Join-Path $templates 'job-test-project.yml') -Raw
    }

    It 'defaults to no preparation for existing build callers' {
        $job | Should Match 'name: prepareMwbRuntime\r?\n    type: boolean\r?\n    default: false'
        $job | Should Match '\$\{\{ if eq\(parameters.prepareMwbRuntime, true\) \}\}:\r?\n    - pwsh:'
        $job | Should Match '-SourceRevision "\$\(Build.SourceVersion\)" -ReadyToRun'
        $buildAst.ParamBlock.Extent.Text | Should Match '\[switch\] \$ReadyToRun'
        $buildAst.ParamBlock.Extent.Text | Should Match "ValidateSet\('x64', 'arm64'\).*Platform = 'x64'"
    }

    It 'uses the same lean archive for a protected host and guest without modifying original outputs' {
        $script | Should Match 'New-MwbCiSignedRuntime \$bundle \$hostProductRoot \$guestArchive'
        $script | Should Match 'RuntimeFiles = @\(\$runtimeFiles\)'
        $script | Should Match 'Assert-MwbProtectedDirectory \$hostProductRoot'
        $script | Should Match 'Protect-MwbCiPayloadTree \$hostProductRoot'
        $script | Should Match "\`$acl.SetOwner\(\`$owner\)"
        $script | Should Match 'SourceArtifactRoot = \$payload.ArtifactRoot'
        $script | Should Match '\$env:POWERTOYS_INSTALL_DIR = \$manifest.HostProductRoot'
        $script | Should Match 'Read-MwbProvisioningMarker \$manifest.HostProductRoot'
    }

    It 'passes the selected backend and a separate protected official CLI to the initializer' {
        $script | Should Match "Get-MwbCiBackend \`$Platform \`$windowsBuild"
        $script | Should Match '-SandboxBackend'
        $script | Should Match '-SandboxWinAppPath'
        $script | Should Match 'SandboxBackend = \$backend'
        $script | Should Not Match '\$env:WINAPP_CLI_PATH\s*='
        $testJob | Should Match '\.pipelines\\InstallWinAppCli.ps1'
        Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\InstallWinAppCli.ps1') -Raw | Should Match 'Save-WinAppCliRelease'
        $script | Should Match '\$bundle.Manifest.WinAppCli.Files'
    }

    It 'blocks disabled features without attempting OS installation or silently accepting Enabled as modern readiness' {
        $script | Should Match 'Get-WindowsOptionalFeature -Online'
        $script | Should Match 'BLOCKED_INFRASTRUCTURE: Sandbox feature'
        $script | Should Match 'Enabled feature state alone is not readiness'
        $script | Should Not Match '(?m)^\s*(Enable-WindowsOptionalFeature|Restart-Computer|Set-ExecutionPolicy)\b|Start-Process.*-Verb RunAs'
        $testJob | Should Match "eq\(variables\['RunMwbSandbox'\], 'true'\)"
        $backend = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\src\modules\MouseWithoutBorders\MouseWithoutBorders.UITests\WinAppSandbox.cs') -Raw
        $backend | Should Match 'FindPackagesForUser\(string.Empty, SandboxPackageFamily\)'
        $backend | Should Match '\["--version"\]'
        $backend | Should Match 'MicrosoftWindows.WindowsSandbox_cw5n1h2txyewy'
    }

    It 'retains the existing bounded Limited desktop dispatch and recovery' {
        $script | Should Match "\`$suiteTimeoutMinutes = if \(\`$manifest.SandboxBackend -eq 'WinApp'\) \{ 100 \} else \{ 70 \}"
        $script | Should Match '-TimeoutMinutes \$suiteTimeoutMinutes'
        $script | Should Match "\`$task.Principal.RunLevel -ne 'Limited'"
        $script | Should Match "\`$task.Principal.LogonType -ne 'Interactive'"
        $script | Should Match '-MwbRecoveryJournal \$journalPath -TimeoutMinutes 4'
        $script | Should Match 'Wait-MwbProvisioningReady -RunId'
        $script | Should Match 'New-TimeSpan -Minutes 22'
    }

    It 'writes the prerequisite report before any BLOCKED_INFRASTRUCTURE preflight throw or run-root creation' {
        $reportIndex = $script.IndexOf('Write-MwbSandboxPrerequisiteReport')
        $featureThrowIndex = $script.IndexOf('BLOCKED_INFRASTRUCTURE: Sandbox feature')
        $noUserThrowIndex = $script.IndexOf('BLOCKED_INFRASTRUCTURE: no logged-on interactive desktop user')
        $runRootIndex = $script.IndexOf('New-MwbProtectedDirectory $runRoot')
        $reportIndex | Should BeGreaterThan -1
        $reportIndex | Should BeLessThan $featureThrowIndex
        $reportIndex | Should BeLessThan $noUserThrowIndex
        $reportIndex | Should BeLessThan $runRootIndex
        $script | Should Match 'Write-MwbSandboxPrerequisiteReport -ResultsDirectory \$ResultsDirectory -RunId \$RunId'
    }

    It 'always attempts prerequisite recovery and preserves allowlisted evidence without TRX' {
        $testJob | Should Match 'Restore-MwbUiTestPrerequisites -RunId'
        $testJob | Should Match 'displayName: Restore UI-test prerequisites\r?\n\s*condition: always\(\)'
        $testJob | Should Match 'targetPath: ''\$\(Common.TestResultsDirectory\)\\mwb-prerequisites-\$\(System.JobId\)'''
    }
}

Describe 'MWB provisioning progress diagnostics' {
    It 'extracts only known phases and numeric elapsed time' -TestCases @(
        @{ Phase = 'Inspecting public test trust'; Elapsed = '1.2'; Expected = 1.2 }
        @{ Phase = 'Hashing Sandbox runtime archive'; Elapsed = '112.3'; Expected = 112.3 }
        @{ Phase = 'Writing provisioning marker'; Elapsed = '1,234.5'; Expected = 1234.5 }
        @{ Phase = 'Checking staged Sandbox preview path'; Elapsed = '2.0'; Expected = 2.0 }
        @{ Phase = 'Hashing Sandbox preview CLI'; Elapsed = '2.1'; Expected = 2.1 }
        @{ Phase = 'Checking pending image reboot'; Elapsed = '2.2'; Expected = 2.2 }
        @{ Phase = 'Pending image reboot confirmed'; Elapsed = '2.2'; Expected = 2.2 }
        @{ Phase = 'Resolving interactive test identity'; Elapsed = '2.3'; Expected = 2.3 }
        @{ Phase = 'Checking prior provisioning ownership'; Elapsed = '2.4'; Expected = 2.4 }
    ) {
        param($Phase, $Elapsed, $Expected)
        $progress = ConvertTo-MwbProvisioningProgress "MWB provisioning: $Phase (${Elapsed}s)"
        $progress.Phase | Should Be $Phase
        $progress.ElapsedSeconds | Should Be $Expected
    }

    It 'does not export arbitrary text, unknown phases, or malformed timings' -TestCases @(
        @{ Line = 'private-authentication-state' }
        @{ Line = 'MWB provisioning: private-authentication-state (1.0s)' }
        @{ Line = 'MWB provisioning: Hashing MWB assembly (private-authentication-states)' }
        @{ Line = "MWB provisioning: Hashing MWB assembly (1.0s)`nprivate-authentication-state" }
        @{ Line = 'MWB provisioning: Hashing MWB assembly (999999999999999999999.0s)' }
        @{ Line = 'MWB provisioning: Hashing MWB assembly (3600.1s)' }
    ) {
        param($Line)
        ConvertTo-MwbProvisioningProgress $Line | Should Be $null
    }

}

Describe 'MWB image servicing diagnosis' {
    BeforeEach {
        $script:cbsPending = $false
        $script:wuPending = $false
        $script:badPackage = $false
        $script:badHotfix = $false
        $script:servicingStarted = $false
        Mock Test-Path {
            param($LiteralPath)
            if ($LiteralPath -like '*Component Based Servicing*') { return $script:cbsPending }
            if ($LiteralPath -like '*WindowsUpdate*') { return $script:wuPending }
            throw 'Unexpected registry query.'
        }
        Mock Get-CimInstance {
            [pscustomobject]@{ LastBootUpTime = [DateTime]'2026-11-11T01:00:00Z' }
        }
        Mock Get-ItemProperty { [pscustomobject]@{ CurrentBuild = '26200'; UBR = 10000 } }
        Mock Get-HotFix {
            [pscustomobject]@{ HotFixID = $(if ($script:badHotfix) { 'private-provider-output' } else { 'KB5000000' }) }
        }
        Mock Get-WindowsPackage {
            if ($script:servicingStarted) { $script:cbsPending = $true }
            [pscustomobject]@{
                PackageName = $(if ($script:badPackage) { 'private-provider-output' } else {
                    'Package_for_RollupFix~31bf3856ad364e35~amd64~~26200.10000.1.1'
                })
                PackageState = 'InstallPending'
                InstallTime = [DateTime]'2026-11-11T00:00:00Z'
            }
        }
    }

    It 'captures each reboot reason independently with the exact revision and servicing transaction' -TestCases @(
        @{ Reason = 'CBS' }
        @{ Reason = 'WindowsUpdate' }
    ) {
        param($Reason)
        if ($Reason -eq 'CBS') { $script:cbsPending = $true } else { $script:wuPending = $true }
        $report = Get-MwbImageServicingReport
        $report.RebootChecks[$Reason].Required | Should Be $true
        $report.RebootChecksAfterInventory[$Reason].Required | Should Be $true
        $report.OSBuildRevision | Should Be '26200.10000'
        $report.InstalledHotFixes[0] | Should Be 'KB5000000'
        $report.ServicingPackages[0].State | Should Be 'InstallPending'
        ([DateTime]$report.ServicingPackages[0].InstallUtc -lt [DateTime]$report.LastBootUtc) | Should Be $true
        $report.QueryErrors.Count | Should Be 0
    }

    It 'references the job inventory without re-running DISM and reads the current reboot reasons' {
        $baseline = Get-MwbImageServicingReport
        $script:wuPending = $true
        $next = Get-MwbImageServicingReport -UseJobInventory
        $baseline.RebootChecks.WindowsUpdate.Required | Should Be $false
        $next.RebootChecks.WindowsUpdate.Required | Should Be $true
        $next.InventorySource | Should Be 'image-servicing-job-start.json'
        Assert-MockCalled Get-WindowsPackage -Times 1 -Exactly -Scope It
        Assert-MockCalled Get-HotFix -Times 1 -Exactly -Scope It
    }

    It 'preserves the pre-query state when DISM starts pending servicing work' {
        $script:servicingStarted = $true
        $report = Get-MwbImageServicingReport
        $report.RebootChecks.CBS.Required | Should Be $false
        $report.RebootChecksAfterInventory.CBS.Required | Should Be $true
    }

    It 'distinguishes an unreadable reboot key from a clear reboot requirement without exposing the error' {
        Mock Test-Path { throw [UnauthorizedAccessException]::new('private-provider-output') }
        $report = Get-MwbImageServicingReport
        $report.RebootChecks.CBS.Required | Should Be $null
        $report.RebootChecks.CBS.QueryError.Code | Should Be 'RebootRegistryQueryFailed'
        $report.RebootChecks.CBS.QueryError.HResult | Should Match '^0x[0-9A-F]{8}$'
        ($report | ConvertTo-Json -Depth 8) | Should Not Match 'private-provider-output'
    }

    It 'reports failed inventories explicitly without publishing unvalidated provider data' -TestCases @(
        @{ Inventory = 'HotFix'; Code = 'HotFixInventoryFailed' }
        @{ Inventory = 'Package'; Code = 'ServicingPackageInventoryFailed' }
    ) {
        param($Inventory, $Code)
        if ($Inventory -eq 'HotFix') { $script:badHotfix = $true } else { $script:badPackage = $true }
        $report = Get-MwbImageServicingReport
        @($report.QueryErrors | Where-Object Code -EQ $Code).Count | Should Be 1
        ($report | ConvertTo-Json -Depth 8) | Should Not Match 'private-provider-output'
    }

    It 'records a baseline before CI setup and retains the Windows Update reboot rejection' {
        $job = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\v2\templates\job-test-project.yml') -Raw
        $baseline = $job.IndexOf('image-servicing-job-start.json')
        $baseline | Should BeGreaterThan 0
        ($baseline -lt $job.IndexOf('displayName: Remove stale UI-test signing certificates')) | Should Be $true
        $job | Should Not Match 'ImageVersionOverride'
        $common = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\mwb\MwbSandboxCi.Common.ps1') -Raw
        $body = $common.Substring($common.IndexOf('function Get-MwbSandboxPrerequisiteReport'))
        ($body.IndexOf('ImageServicing = Get-MwbImageServicingReport') -lt $body.IndexOf('Get-WindowsOptionalFeature')) | Should Be $true
        $initialize = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\src\modules\MouseWithoutBorders\MouseWithoutBorders.UITests\Scripts\Initialize-AutonomousHost.ps1') -Raw
        $initialize | Should Match "Write-ProvisioningPhase 'Pending image reboot confirmed'\r?\n\s*throw 'BLOCKED_INFRASTRUCTURE: complete the pending image reboot"
    }

    It 'does not block solely on CBS while retaining the Windows Update reboot gate' -TestCases @(
        @{ CBS = $true; WindowsUpdate = $false }
        @{ CBS = $false; WindowsUpdate = $true }
        @{ CBS = $true; WindowsUpdate = $true }
    ) {
        param($CBS, $WindowsUpdate)
        $script:cbsPending = $CBS
        $script:wuPending = $WindowsUpdate
        Mock Test-Path {
            param($Path)
            if ($Path -like '*Component Based Servicing*') { return $script:cbsPending }
            if ($Path -like '*WindowsUpdate*') { return $script:wuPending }
            throw 'Unexpected registry query.'
        }
        $tokens = $null
        $errors = $null
        $path = Join-Path $PSScriptRoot '..\..\src\modules\MouseWithoutBorders\MouseWithoutBorders.UITests\Scripts\Initialize-AutonomousHost.ps1'
        $ast = [Management.Automation.Language.Parser]::ParseFile($path, [ref]$tokens, [ref]$errors)
        if ($errors) { throw 'Initializer contains parse errors.' }
        $guard = $ast.Find({
            param($node)
            $node -is [Management.Automation.Language.IfStatementAst] -and
                $node.Extent.Text -like "*throw 'BLOCKED_INFRASTRUCTURE: complete the pending image reboot*"
        }, $true)
        $condition = [scriptblock]::Create($guard.Clauses[0].Item1.Extent.Text)
        (& $condition) | Should Be $WindowsUpdate
        Assert-MockCalled Test-Path -Times 0 -Exactly -Scope It -ParameterFilter {
            $Path -like '*Component Based Servicing*'
        }
    }
}

Describe 'MWB Sandbox prerequisite diagnostics' {
    BeforeEach {
        Mock Import-MwbAppxCompat {}
        Mock Get-MwbImageServicingReport { @{ SchemaVersion = 1 } }
    }

    Context 'MWB admin inventory conclusions and early failure evidence' {
        BeforeEach {
            $script:allUsersInventory = @{ QueryError = $null; Packages = @() }
            $script:provisionedInventory = @{ QueryError = $null; Packages = @() }
            $script:userInventory = @{
                QueryError = $null; PackageQueryError = $null; PackageCount = 0
                UserSid = 'S-1-5-21-123-456-789-1001'
            }
            Mock Get-MwbSandboxAllUsersPackageReport { $script:allUsersInventory }
            Mock Get-MwbSandboxProvisionedPackageReport { $script:provisionedInventory }
            Mock Get-MwbSandboxInteractiveUserReport { $script:userInventory }
            Mock Get-CimInstance { [pscustomobject]@{ BuildNumber = '26100'; Version = '10.0.26100' } }
            Mock Get-WindowsOptionalFeature { [pscustomobject]@{ State = 'Enabled' } }
        }

        It 'distinguishes absence everywhere, other-user registration, staged-only and provisioned-only inventories' -TestCases @(
            @{ Kind = 'AbsentEverywhere' }
            @{ Kind = 'RegisteredForOtherUser' }
            @{ Kind = 'StagedOnly' }
            @{ Kind = 'ProvisionedOnly' }
            @{ Kind = 'RegisteredForTestUser' }
        ) {
            param($Kind)
            switch ($Kind) {
                'RegisteredForOtherUser' { $script:allUsersInventory.Packages = @(@{ Registrations = @(@{ InstallState = 'Installed' }) }) }
                'StagedOnly' { $script:allUsersInventory.Packages = @(@{ Registrations = @(@{ InstallState = 'Staged' }) }) }
                'ProvisionedOnly' { $script:provisionedInventory.Packages = @(@{ Version = '0.8.107.0' }) }
                'RegisteredForTestUser' { $script:userInventory.PackageCount = 1 }
            }
            $report = Get-MwbSandboxPrerequisiteReport 'x64Win11'
            $report.InventoryConclusion | Should Be $Kind
            $report.InteractiveProbe.Status | Should Be 'NotChecked'
            $report.InteractiveProbe.Reason | Should Be 'PrepareDoesNotExecuteAsTestUser'
        }

        It 'never converts a failed inventory query into confirmed package absence' -TestCases @(
            @{ Query = 'AllUsers' }; @{ Query = 'Provisioned' }; @{ Query = 'Interactive' }
        ) {
            param($Query)
            switch ($Query) {
                'AllUsers' { $script:allUsersInventory.QueryError = @{ Code = 'AllUsersPackageQueryFailed' } }
                'Provisioned' { $script:provisionedInventory.QueryError = @{ Code = 'ProvisionedPackageQueryFailed' } }
                'Interactive' { $script:userInventory.PackageQueryError = @{ Code = 'InteractiveUserPackageQueryFailed' } }
            }
            (Get-MwbSandboxPrerequisiteReport 'x64Win11').InventoryConclusion | Should Be 'UnknownQueryFailure'
        }

        It 'persists allowlisted evidence when a feature query fails before privileged setup or TRX exists' {
            Mock Get-WindowsOptionalFeature { throw 'password=do-not-publish WindowsSandboxClient --secret do-not-publish' }
            $id = [guid]::NewGuid()
            $root = (New-Item -ItemType Directory -Path (Join-Path $TestDrive ([guid]::NewGuid().ToString('N')))).FullName
            Write-MwbSandboxPrerequisiteReport -ResultsDirectory $root -RunId $id -Platform x64Win11
            $path = Join-Path $root "mwb-prerequisites-$id\prerequisite-admin.json"
            Test-Path -LiteralPath $path | Should Be $true
            $raw = Get-Content -LiteralPath $path -Raw
            $raw | Should Not Match 'do-not-publish|WindowsSandboxClient|password|--secret'
            $report = $raw | ConvertFrom-Json
            $report.SandboxFeatureQueryError.Code | Should Be 'SandboxFeatureQueryFailed'
            $report.SandboxFeatureQueryError.HResult | Should Match '^0x[0-9A-F]{8}$'
            $report.InteractiveProbe.Status | Should Be 'NotChecked'
            @(Get-ChildItem -LiteralPath $root -Filter '*.trx' -Recurse).Count | Should Be 0
        }

        It 'never uses the elevated agent to execute the interactive user alias or exposes raw package paths' {
            $common = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\mwb\MwbSandboxCi.Common.ps1') -Raw
            $diagnostics = $common.Substring($common.IndexOf('# Match the trusted family'))
            $diagnostics | Should Not Match 'Start-Process|ProcessStartInfo|Invoke-Expression|InstallLocation|AliasPath'
            $diagnostics | Should Not Match '\.Exception\.Message|Format-List|Out-String'
            $diagnostics | Should Match 'Get-MwbSandboxPackages -UserSid \$userSid.Value'
        }
    }

    It 'distinguishes a confirmed-absent all-users package inventory from a query failure' {
        Mock Get-MwbSandboxPackages { @() }
        $absent = Get-MwbSandboxAllUsersPackageReport
        $absent.QueryError | Should Be $null
        $absent.Packages.Count | Should Be 0

        Mock Get-MwbSandboxPackages { throw 'Access is denied. password=never-public' }
        $failed = Get-MwbSandboxAllUsersPackageReport
        $failed.QueryError.Code | Should Be 'AllUsersPackageQueryFailed'
        $failed.QueryError.HResult | Should Match '^0x[0-9A-F]{8}$'
        ($failed | ConvertTo-Json -Depth 5) | Should Not Match 'never-public|Access is denied'
        $failed.Packages.Count | Should Be 0
    }

    It 'reads native AppxUserSecurityId objects without exporting their account names' {
        Mock Get-MwbSandboxPackages {
            [pscustomobject]@{
                PackageFamilyName = 'MicrosoftWindows.WindowsSandbox_cw5n1h2txyewy'
                PackageFullName = 'MicrosoftWindows.WindowsSandbox_0.8.107.0_x64__cw5n1h2txyewy'
                Version = [version]'0.8.107.0'; Status = 'Ok'
                PackageUserInformation = @([pscustomobject]@{
                    UserSecurityId = [pscustomobject]@{ Sid = 'S-1-5-21-123-456-789-1001'; Username = 'private-account-name' }
                    InstallState = 'Installed'
                })
            }
        }
        $report = Get-MwbSandboxAllUsersPackageReport
        $report.QueryError | Should Be $null
        $report.Packages.Count | Should Be 1
        $report.Packages[0].Registrations[0].UserSid | Should Be 'S-1-5-21-123-456-789-1001'
        $report.Packages[0].Registrations[0].InstallState | Should Be 'Installed'
        ($report | ConvertTo-Json -Depth 6) | Should Not Match 'private-account-name|Username'
    }

    It 'reports a matched all-users package only when the family name matches exactly' {
        Mock Get-MwbSandboxPackages {
            @(
                [pscustomobject]@{
                    PackageFamilyName = 'MicrosoftWindows.WindowsSandbox_cw5n1h2txyewy'
                    PackageFullName = 'MicrosoftWindows.WindowsSandbox_1.0.0.0_x64__cw5n1h2txyewy'
                    Version = [version]'1.0.0.0'; Status = 'Ok'
                    InstallLocation = 'private-path-not-exported'
                    PackageUserInformation = @([pscustomobject]@{ UserSecurityId = 'S-1-5-21-123-456-789-1001'; InstallState = 'Installed' })
                }
                [pscustomobject]@{ PackageFamilyName = 'Unrelated_8wekyb3d8bbwe'; PackageFullName = 'Unrelated'; Version = [version]'1.0.0.0'; Status = 'Ok'; Architecture = 'X64' }
            )
        }
        $report = Get-MwbSandboxAllUsersPackageReport
        $report.QueryError | Should Be $null
        $report.Packages.Count | Should Be 1
        $report.Packages[0].PackageFullName | Should Be 'MicrosoftWindows.WindowsSandbox_1.0.0.0_x64__cw5n1h2txyewy'
        $report.Packages[0].Registrations[0].InstallState | Should Be 'Installed'
        ($report | ConvertTo-Json -Depth 8) | Should Not Match 'InstallLocation|private-path'
    }

    It 'distinguishes a confirmed-absent provisioned package inventory from a query failure' {
        Mock Get-MwbSandboxProvisionedPackages { @() }
        $absent = Get-MwbSandboxProvisionedPackageReport
        $absent.QueryError | Should Be $null
        $absent.Packages.Count | Should Be 0

        Mock Get-MwbSandboxProvisionedPackages { throw 'The requested operation requires elevation.' }
        $failed = Get-MwbSandboxProvisionedPackageReport
        $failed.QueryError.Code | Should Be 'ProvisionedPackageQueryFailed'
    }

    It 'finds provisioned packages by DisplayName and full trusted PackageName rather than a bare name' {
        Mock Get-MwbSandboxProvisionedPackages {
            @(
                [pscustomobject]@{ DisplayName = 'MicrosoftWindows.WindowsSandbox'; PackageName = 'MicrosoftWindows.WindowsSandbox_0.8.107.0_neutral_~_cw5n1h2txyewy'; Version = '0.8.107.0'; Architecture = 'Neutral' }
                [pscustomobject]@{ DisplayName = 'MicrosoftWindows.WindowsSandbox'; PackageName = 'MicrosoftWindows.WindowsSandbox_0.8.107.0_x64__cw5n1h2txyewy'; Version = '0.8.107.0'; Architecture = 'X64' }
                [pscustomobject]@{ DisplayName = 'MicrosoftWindows.WindowsSandbox'; PackageName = 'MicrosoftWindows.WindowsSandbox_0.8.107.0_x64__otherpublisher'; Version = '0.8.107.0'; Architecture = 'X64' }
                [pscustomobject]@{ DisplayName = 'MicrosoftWindows.WindowsSandboxExtra'; PackageName = 'MicrosoftWindows.WindowsSandboxExtra_0.8.107.0_x64__cw5n1h2txyewy'; Version = '0.8.107.0'; Architecture = 'X64' }
            )
        }
        $report = Get-MwbSandboxProvisionedPackageReport
        $report.QueryError | Should Be $null
        $report.Packages.Count | Should Be 2
        $report.Packages[0].PackageFamilyName | Should Be 'MicrosoftWindows.WindowsSandbox_cw5n1h2txyewy'
        $report.Packages[0].PackageFullName | Should Be 'MicrosoftWindows.WindowsSandbox_0.8.107.0_neutral_~_cw5n1h2txyewy'
        $report.Packages[1].PackageFullName | Should Be 'MicrosoftWindows.WindowsSandbox_0.8.107.0_x64__cw5n1h2txyewy'
    }

    It 'inventories the exact user by SID without executing that user alias under the admin token' {
        $realAccount = "$env:USERDOMAIN\$env:USERNAME"
        Mock Get-CimInstance {
            param($ClassName)
            if ($ClassName -ceq 'Win32_ComputerSystem') { return [pscustomobject]@{ UserName = $realAccount } }
            throw "unexpected CIM class $ClassName"
        }
        Mock Get-MwbSandboxPackages { @() }

        $noAlias = Get-MwbSandboxInteractiveUserReport
        $noAlias.QueryScope | Should Be 'ExplicitUserSid'
        $noAlias.QueryError | Should Be $null
        $noAlias.PackageCount | Should Be 0
        $noAlias.PackageAbsent | Should Be $true
        $noAlias.UserName | Should Not Match '\\'
        $noAlias.WsbVersionProbe.Status | Should Be 'NotChecked'
        $noAlias.WsbVersionProbe.Reason | Should Be 'RequiresLimitedInteractiveUser'
        $noAlias.WsbVersionProbe.EvidenceFile | Should Be 'prerequisite-user.json'
        Assert-MockCalled Get-MwbSandboxPackages -Times 1 -Exactly -ParameterFilter { $UserSid -eq $noAlias.UserSid }
    }

    It 'reports a query error, not a false absence, when the interactive user cannot be determined' {
        Mock Get-CimInstance { [pscustomobject]@{ UserName = $null } }
        $report = Get-MwbSandboxInteractiveUserReport
        $report.QueryError.Code | Should Be 'InteractiveUserNotLoggedOn'
        $report.PackageCount | Should Be $null
        $report.PackageAbsent | Should Be $null
        $report.WsbVersionProbe.Status | Should Be 'NotChecked'
    }

    It 'records unreached stages explicitly rather than omitting or reporting them as passing' {
        Mock Get-CimInstance {
            param($ClassName)
            if ($ClassName -ceq 'Win32_OperatingSystem') { return [pscustomobject]@{ OSArchitecture = '64-bit'; BuildNumber = '26200'; Version = '10.0.26200' } }
            [pscustomobject]@{ UserName = $null }
        }
        Mock Get-WindowsOptionalFeature { throw 'The requested operation requires elevation.' }
        Mock Get-MwbSandboxPackages { throw 'Package query failed.' }
        Mock Get-MwbSandboxProvisionedPackages { throw 'Provisioning query failed.' }
        $report = Get-MwbSandboxPrerequisiteReport -Platform 'x64Win11'
        $report.SchemaVersion | Should Be 3
        $report.CollectionContext | Should Be 'ElevatedPrepareInventory'
        $report.SandboxFeatureQueryError.Code | Should Be 'SandboxFeatureQueryFailed'
        $report.InventoryConclusion | Should Be 'UnknownQueryFailure'
        ($report.StagesNotChecked -ccontains 'SandboxFeatureState') | Should Be $true
        ($report.StagesNotChecked -ccontains 'AllUsersPackages') | Should Be $true
        ($report.StagesNotChecked -ccontains 'ProvisionedPackages') | Should Be $true
        ($report.StagesNotChecked -ccontains 'InteractiveUserIdentity') | Should Be $true
        ($report.StagesNotChecked -ccontains 'InteractiveUserPackages') | Should Be $true
        ($report.StagesNotChecked -ccontains 'InteractiveUserAlias') | Should Be $true
        ($report.StagesNotChecked -ccontains 'WsbVersionProbe') | Should Be $true
        # Round-trips without throwing, so a partially-failed report is still an exportable artifact.
        { $report | ConvertTo-Json -Depth 8 } | Should Not Throw
    }
}
