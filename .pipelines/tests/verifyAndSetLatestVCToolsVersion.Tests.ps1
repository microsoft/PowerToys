# Copyright (c) Microsoft Corporation
# The Microsoft Corporation licenses this file to you under the MIT license.

Describe 'VC tools fallback when the package version is not installed' {
    It 'selects the installed toolset <Version>' -TestCases @(
        @{ Version = '14.53'; Override = $false }
        @{ Version = '14.53.36930'; Override = $false }
        @{ Version = '14.44.35207'; Override = $true }
    ) {
        param($Version, $Override)
        $installationPath = Join-Path $TestDrive $Version
        New-Item -ItemType Directory -Path "$installationPath\VC\Tools\MSVC\$Version" -Force | Out-Null
        function Get-TestVSWhere {
            if ($args -contains '-property') { return $installationPath }
            '<instances><instance><packages><package id="Microsoft.VisualCpp.Tools.Core" version="14.52.37029" /></packages></instance></instances>'
        }
        Set-Alias -Name 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe' -Value Get-TestVSWhere

        $output = & (Join-Path $PSScriptRoot '..\verifyAndSetLatestVCToolsVersion.ps1')

        ($output -contains "Latest VCToolsVersion: $Version") | Should Be $true
        $variables = @($output -like '##vso*')
        if ($Override) {
            ($variables -contains "##vso[task.setvariable variable=VCToolsVersion]$Version") | Should Be $true
        } else {
            $variables.Count | Should Be 0
        }
    }
}
