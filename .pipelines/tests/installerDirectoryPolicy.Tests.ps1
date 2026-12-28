# Copyright (c) Microsoft Corporation
# The Microsoft Corporation licenses this file to you under the MIT license.

#Requires -Version 7.0

Describe 'Machine installation directory policy' {
    BeforeAll {
        $script:installer = Join-Path $PSScriptRoot '..\..\installer\PowerToysSetupVNext'
        $packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget\packages' }
        $script:wix = Join-Path $packages 'wixtoolset.sdk\5.0.2\tools\net472\x64\wix.exe'
        if (-not (Test-Path -LiteralPath $script:wix)) {
            throw 'Restore the installer project before running the directory policy tests.'
        }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $compiler = Get-Command cl.exe -ErrorAction Stop
        $header = Join-Path $script:installer '..\PowerToysSetupCustomActionsVNext\InstallFolderState.h'
        $probeSource = Join-Path $TestDrive 'InstallFolderStateProbe.cpp'
        $script:probe = Join-Path $TestDrive 'InstallFolderStateProbe.exe'
        @"
#include "$($header.Replace('\', '\\'))"
int wmain(int argc, wchar_t** argv)
{
    return argc == 2 ? (IsInstallFolderMissing(argv[1]) ? 0 : 1) : 2;
}
"@ | Set-Content -LiteralPath $probeSource
        & $compiler.Source /nologo /EHsc /W4 /WX $probeSource "/Fe:$script:probe" "/Fo:$TestDrive\InstallFolderStateProbe.obj" /link /MANIFEST:EMBED
        if ($LASTEXITCODE -ne 0) { throw 'Installation folder state probe compilation failed.' }
        $script:snapshots = @{}
        Push-Location $script:installer
        try {
            foreach ($platform in 'x64', 'ARM64') {
                foreach ($perUser in 'false', 'true') {
                    $output = Join-Path $TestDrive "$platform-$perUser.wixlib"
                    $architecture = $platform.ToLowerInvariant()
                    & $script:wix build Core.wxs -arch $architecture -d "Platform=$platform" `
                        -d "PerUser=$perUser" -d Configuration=Release -d Version=0.0.0 `
                        -d DscModuleVersion=0.0.0.0 -d "ProjectDir=$script:installer\" -o $output
                    if ($LASTEXITCODE -ne 0) { throw "Core.wxs compilation failed: $platform, PerUser=$perUser." }
                    $archive = [IO.Compression.ZipFile]::OpenRead($output)
                    try {
                        $reader = [IO.StreamReader]::new($archive.GetEntry('wix-ir.json').Open())
                        try { $script:snapshots["$platform-$perUser"] = $reader.ReadToEnd() | ConvertFrom-Json }
                        finally { $reader.Dispose() }
                    }
                    finally { $archive.Dispose() }
                }
            }
        }
        finally { Pop-Location }
    }

    It 'compiles a machine-owned application root for <Platform>' -TestCases @(
        @{ Platform = 'x64' }
        @{ Platform = 'ARM64' }
    ) {
        param($Platform)
        $symbols = @($script:snapshots["$Platform-false"].sections | ForEach-Object { $_.symbols })
        $component = @($symbols | Where-Object { $_.type -eq 'Component' -and $_.id.id -eq 'MachineInstallFolder' })
        $component.Count | Should -Be 1
        $component[0].fields[1].data | Should -Be 'INSTALLFOLDER'
        $component[0].fields[0].data | Should -Not -Be '*'
        $marker = @($symbols | Where-Object {
            $_.type -eq 'Registry' -and $_.fields[6].data -eq 'MachineInstallFolder'
        })
        $marker.Count | Should -Be 1
        $marker[0].fields[0].data | Should -Be 2
        $component[0].fields[12].data | Should -Be $marker[0].id.id
        $folder = @($symbols | Where-Object {
            $_.type -eq 'CreateFolder' -and $_.fields[1].data -eq 'MachineInstallFolder'
        })
        $folder.Count | Should -Be 1
        $folder[0].fields[0].data | Should -Be 'INSTALLFOLDER'
        $permission = @($symbols | Where-Object { $_.type -eq 'MsiLockPermissionsEx' })
        $permission.Count | Should -Be 1
        $permission[0].fields[0].data | Should -Be 'INSTALLFOLDER'
        $permission[0].fields[1].data | Should -Be 'CreateFolder'
        $permission[0].fields[3].data | Should -Be 'PowerToysInstallFolderMissing = "1"'
        $descriptor = [Security.AccessControl.RawSecurityDescriptor]::new($permission[0].fields[2].data)
        $descriptor.Owner.Value | Should -Be 'S-1-5-32-544'
        ($descriptor.ControlFlags -band [Security.AccessControl.ControlFlags]::DiscretionaryAclProtected) |
            Should -Not -Be 0
        @($descriptor.DiscretionaryAcl).Count | Should -Be 3
        foreach ($ace in $descriptor.DiscretionaryAcl) {
            if ($ace.SecurityIdentifier.Value -eq 'S-1-5-32-545') {
                $ace.AccessMask | Should -Be ([int]0xA0000000)
            } else {
                $ace.SecurityIdentifier.Value | Should -BeIn @('S-1-5-18', 'S-1-5-32-544')
                $ace.AccessMask | Should -Be 0x10000000
            }
        }
    }

    It 'leaves per-user application storage unchanged for <Platform>' -TestCases @(
        @{ Platform = 'x64' }
        @{ Platform = 'ARM64' }
    ) {
        param($Platform)
        $symbols = @($script:snapshots["$Platform-true"].sections | ForEach-Object { $_.symbols })
        @($symbols | Where-Object { $_.id.id -eq 'MachineInstallFolder' }).Count | Should -Be 0
        @($symbols | Where-Object { $_.type -eq 'MsiLockPermissionsEx' }).Count | Should -Be 0
    }

    It 'enables the policy only for a missing destination' {
        $root = Join-Path $TestDrive 'new-application'
        & $script:probe $root | Out-Null
        $LASTEXITCODE | Should -Be 0
        New-Item -ItemType Directory -Path $root | Out-Null
        & $script:probe $root | Out-Null
        $LASTEXITCODE | Should -Be 1
    }

    It 'leaves an existing <Kind> destination and its contents unchanged' -TestCases @(
        @{ Kind = 'empty'; Payload = $null }
        @{ Kind = 'shared'; Payload = 'unrelated.txt' }
        @{ Kind = 'installed'; Payload = 'PowerToys.exe' }
    ) {
        param($Kind, $Payload)
        $root = Join-Path $TestDrive $Kind
        New-Item -ItemType Directory -Path $root | Out-Null
        if ($Payload) { Set-Content -LiteralPath (Join-Path $root $Payload) -Value 'inert fixture' }
        $before = (Get-Acl -LiteralPath $root).Sddl
        & $script:probe $root | Out-Null
        $LASTEXITCODE | Should -Be 1
        (Get-Acl -LiteralPath $root).Sddl | Should -Be $before
        if ($Payload) { Get-Content -LiteralPath (Join-Path $root $Payload) | Should -Be 'inert fixture' }
    }

    It 'does not enable the policy for an existing file or an invalid path' {
        $file = Join-Path $TestDrive 'existing-file.txt'
        Set-Content -LiteralPath $file -Value 'inert fixture'
        foreach ($path in @($file, 'invalid|path')) {
            & $script:probe $path | Out-Null
            $LASTEXITCODE | Should -Be 1
        }
    }

    It 'applies the policy to a new inert application folder without changing its parent or sibling' {
        $parent = Join-Path $TestDrive 'custom-location'
        $root = Join-Path $parent 'application'
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
        $sibling = Join-Path $parent 'unrelated.txt'
        Set-Content -LiteralPath $sibling -Value 'inert fixture'
        $parentBefore = (Get-Acl -LiteralPath $parent).Sddl
        $siblingBefore = (Get-Acl -LiteralPath $sibling).Sddl
        & $script:probe $root | Out-Null
        $LASTEXITCODE | Should -Be 0
        New-Item -ItemType Directory -Path $root | Out-Null
        $original = Get-Acl -LiteralPath $root
        $restore = [Security.AccessControl.DirectorySecurity]::new()
        $restore.SetSecurityDescriptorSddlForm(
            $original.GetSecurityDescriptorSddlForm([Security.AccessControl.AccessControlSections]::Access),
            [Security.AccessControl.AccessControlSections]::Access)
        $currentSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        try {
            $initial = [Security.AccessControl.DirectorySecurity]::new()
            $initial.SetSecurityDescriptorSddlForm(
                "D:PAI(A;OICI;GA;;;SY)(A;OICI;GA;;;BA)(A;OICI;GA;;;$currentSid)(A;OICI;GRGWGX;;;AU)",
                [Security.AccessControl.AccessControlSections]::Access)
            [IO.FileSystemAclExtensions]::SetAccessControl([IO.DirectoryInfo]::new($root), $initial)
            $payload = Join-Path $root 'payload.txt'
            Set-Content -LiteralPath $payload -Value 'inert fixture'
            $rulesBefore = (Get-Acl -LiteralPath $payload).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
            @($rulesBefore | Where-Object { $_.IdentityReference.Value -eq 'S-1-5-11' }).Count | Should -Be 1

            $symbols = @($script:snapshots['x64-false'].sections | ForEach-Object { $_.symbols })
            $permission = @($symbols | Where-Object { $_.type -eq 'MsiLockPermissionsEx' })[0]
            $policy = [Security.AccessControl.DirectorySecurity]::new()
            $policy.SetSecurityDescriptorSddlForm($permission.fields[2].data, [Security.AccessControl.AccessControlSections]::Access)
            [IO.FileSystemAclExtensions]::SetAccessControl([IO.DirectoryInfo]::new($root), $policy)
            (Get-Acl -LiteralPath $root).AreAccessRulesProtected | Should -BeTrue
            $rulesAfter = (Get-Acl -LiteralPath $payload).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
            @($rulesAfter | Where-Object { $_.IdentityReference.Value -eq 'S-1-5-11' }).Count | Should -Be 0
            $users = @($rulesAfter | Where-Object { $_.IdentityReference.Value -eq 'S-1-5-32-545' })
            $users.Count | Should -Be 1
            $users[0].IsInherited | Should -BeTrue
            ($users[0].FileSystemRights -band [Security.AccessControl.FileSystemRights]::Modify) |
                Should -Be ([Security.AccessControl.FileSystemRights]::ReadAndExecute)
            (Get-Acl -LiteralPath $parent).Sddl | Should -Be $parentBefore
            (Get-Acl -LiteralPath $sibling).Sddl | Should -Be $siblingBefore
        }
        finally {
            [IO.FileSystemAclExtensions]::SetAccessControl([IO.DirectoryInfo]::new($root), $restore)
            $restored = Get-Acl -LiteralPath $root
            $restored.AreAccessRulesProtected | Should -Be $original.AreAccessRulesProtected
            $restored.AccessToString | Should -Be $original.AccessToString
        }
    }
}
