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
#include <string_view>
int wmain(int argc, wchar_t** argv)
{
    if (argc < 3) { return 2; }
    if (std::wstring_view(argv[1]) == L"compare" && argc == 4)
    {
        PSECURITY_DESCRIPTOR current = nullptr;
        PSECURITY_DESCRIPTOR expected = nullptr;
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(argv[2], SDDL_REVISION_1, &current, nullptr) ||
            !ConvertStringSecurityDescriptorToSecurityDescriptorW(argv[3], SDDL_REVISION_1, &expected, nullptr))
        {
            LocalFree(current);
            LocalFree(expected);
            return 2;
        }
        const bool matches = InstallFolderPolicyMatches(current, expected);
        LocalFree(current);
        LocalFree(expected);
        return matches ? 0 : 1;
    }
    const auto state = GetInstallFolderState(argv[1], argv[2]);
    return ShouldApplyInstallFolderPolicy(state, argc == 4 && std::wstring_view(argv[3]) == L"1") ? 0 : 1;
}
"@ | Set-Content -LiteralPath $probeSource
        & $compiler.Source /nologo /std:c++17 /EHsc /W4 /WX $probeSource "/Fe:$script:probe" "/Fo:$TestDrive\InstallFolderStateProbe.obj" /link /MANIFEST:EMBED advapi32.lib
        if ($LASTEXITCODE -ne 0) { throw 'Installation folder state probe compilation failed.' }
        $actionSource = Get-Content -LiteralPath (Join-Path $script:installer '..\PowerToysSetupCustomActionsVNext\CustomAction.cpp') -Raw
        $action = [regex]::Match($actionSource, '(?s)UINT __stdcall DetectInstallFolderStateCA\(MSIHANDLE hInstall\).*?(?=\r?\nUINT __stdcall DetectPrevInstallPathCA)')
        if (-not $action.Success) { throw 'Installation folder custom action was not found.' }
        $wrapperSource = Join-Path $TestDrive 'FolderActionProbe.cpp'
        $script:wrapper = Join-Path $TestDrive 'FolderActionProbe.exe'
        @"
#include "$($header.Replace('\', '\\'))"
#include <msiquery.h>
#include <string>
#include <cwchar>
#include <cstdlib>
#include <cstdarg>
static PCWSTR folder;
static PCWSTR policy;
static PCWSTR force;
static std::wstring applicationState = L"stale";
static std::string warning;
static std::wstring warningPath;
static bool standardLog = false;
static bool uiMessage = false;
static constexpr int LOGMSG_STANDARD = 0;
HRESULT WcaInitialize(MSIHANDLE, PCSTR) { return S_OK; }
UINT WcaFinalize(UINT result) { return result; }
HRESULT WcaSetProperty(PCWSTR name, PCWSTR value)
{
    if (wcscmp(name, L"PowerToysApplyInstallFolderPolicy") != 0) { return E_INVALIDARG; }
    applicationState = value;
    return S_OK;
}
HRESULT WcaGetProperty(PCWSTR name, PWSTR* value)
{
    PCWSTR source = wcscmp(name, L"INSTALLFOLDER") == 0 ? folder :
        wcscmp(name, L"PowerToysInstallFolderSddl") == 0 ? policy :
        wcscmp(name, L"FORCEFOLDERPERMISSIONS") == 0 ? force : nullptr;
    if (!source) { return E_INVALIDARG; }
    *value = _wcsdup(source);
    return *value ? S_OK : E_OUTOFMEMORY;
}
void WcaLog(int level, PCSTR format, ...)
{
    warning = format;
    standardLog = level == LOGMSG_STANDARD;
    va_list args;
    va_start(args, format);
    warningPath = va_arg(args, PCWSTR);
    va_end(args);
}
int CaptureMessage(MSIHANDLE, INSTALLMESSAGE, MSIHANDLE)
{
    uiMessage = true;
    return IDOK;
}
#define MsiProcessMessage CaptureMessage
#define ReleaseStr(value) std::free(value)
#define ExitOnFailure(result, ...) if (FAILED(result)) { goto LExit; }
$($action.Value)
int wmain(int argc, wchar_t** argv)
{
    if (argc != 6) { return 2; }
    folder = argv[1];
    policy = argv[2];
    force = argv[3];
    const std::wstring expected = wcscmp(argv[4], L"1") == 0 ? L"1" : L"";
    const std::wstring expectedWarning = argv[5];
    if (DetectInstallFolderStateCA(0) != ERROR_SUCCESS || applicationState != expected || uiMessage) { return 1; }
    if (expectedWarning == L"none") { return warning.empty() ? 0 : 1; }
    if (!standardLog || warningPath != folder || warning.find("Warning: ") != 0 ||
        warning.find("'%ls'") == std::string::npos) { return 1; }
    if (expectedWarning == L"different")
    {
        return warning.find("existing installation folder") != std::string::npos &&
            warning.find("ForceFolderPermissions=1") != std::string::npos &&
            warning.find("FORCEFOLDERPERMISSIONS=1") != std::string::npos &&
            warning.find("/repair") != std::string::npos ? 0 : 1;
    }
    return expectedWarning == L"unknown" && warning.find("could not inspect") != std::string::npos &&
        warning.find("Installation will continue.") != std::string::npos ? 0 : 1;
}
"@ | Set-Content -LiteralPath $wrapperSource
        & $compiler.Source /nologo /std:c++17 /EHsc /W4 /WX $wrapperSource "/Fe:$script:wrapper" "/Fo:$TestDrive\FolderActionProbe.obj" /link /MANIFEST:EMBED advapi32.lib msi.lib
        if ($LASTEXITCODE -ne 0) { throw 'Installation folder action probe compilation failed.' }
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
        $machineSymbols = @($script:snapshots['x64-false'].sections | ForEach-Object { $_.symbols })
        $script:policySddl = @($machineSymbols | Where-Object { $_.type -eq 'MsiLockPermissionsEx' })[0].fields[2].data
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
        $permission[0].fields[3].data | Should -Be 'PowerToysApplyInstallFolderPolicy = "1"'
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
        & $script:probe $root $script:policySddl | Out-Null
        $LASTEXITCODE | Should -Be 0
        New-Item -ItemType Directory -Path $root | Out-Null
        & $script:probe $root $script:policySddl | Out-Null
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
        & $script:probe $root $script:policySddl | Out-Null
        $LASTEXITCODE | Should -Be 1
        (Get-Acl -LiteralPath $root).Sddl | Should -Be $before
        if ($Payload) { Get-Content -LiteralPath (Join-Path $root $Payload) | Should -Be 'inert fixture' }
    }

    It 'does not enable the policy for an existing file or an invalid path' {
        $file = Join-Path $TestDrive 'existing-file.txt'
        Set-Content -LiteralPath $file -Value 'inert fixture'
        foreach ($path in @($file, 'invalid|path')) {
            & $script:probe $path $script:policySddl | Out-Null
            $LASTEXITCODE | Should -Be 1
            & $script:probe $path $script:policySddl '1' | Out-Null
            $LASTEXITCODE | Should -Be 1
        }
    }

    It 'requires explicit opt-in for a differing existing folder without changing the fixture' {
        $root = Join-Path $TestDrive 'force-existing'
        New-Item -ItemType Directory -Path $root | Out-Null
        $before = (Get-Acl -LiteralPath $root).Sddl
        & $script:probe $root $script:policySddl | Out-Null
        $LASTEXITCODE | Should -Be 1
        & $script:probe $root $script:policySddl '1' | Out-Null
        $LASTEXITCODE | Should -Be 0
        (Get-Acl -LiteralPath $root).Sddl | Should -Be $before
    }

    It 'leaves matching folder settings alone even with explicit opt-in' {
        $root = Join-Path $TestDrive 'matching-existing'
        New-Item -ItemType Directory -Path $root | Out-Null
        $expected = (Get-Acl -LiteralPath $root).Sddl
        & $script:probe $root $expected '1' | Out-Null
        $LASTEXITCODE | Should -Be 1
    }

    It 'logs without displaying a message and returns the expected application state for <Kind>' -TestCases @(
        @{ Kind = 'new folder'; Exists = $false; Force = '0'; Apply = '1'; Warning = 'none' }
        @{ Kind = 'existing folder without force'; Exists = $true; Force = '0'; Apply = '0'; Warning = 'different' }
        @{ Kind = 'existing folder with force'; Exists = $true; Force = '1'; Apply = '1'; Warning = 'none' }
        @{ Kind = 'non-opt-in value'; Exists = $true; Force = 'true'; Apply = '0'; Warning = 'different' }
    ) {
        param($Kind, $Exists, $Force, $Apply, $Warning)
        $root = Join-Path $TestDrive ($Kind.Replace(' ', '-'))
        if ($Exists) { New-Item -ItemType Directory -Path $root | Out-Null }
        & $script:wrapper $root $script:policySddl $Force $Apply $Warning | Out-Null
        $LASTEXITCODE | Should -Be 0
    }

    It 'returns success without a warning for matching settings' {
        $root = Join-Path $TestDrive 'matching-action'
        New-Item -ItemType Directory -Path $root | Out-Null
        & $script:wrapper $root (Get-Acl -LiteralPath $root).Sddl '1' '0' 'none' | Out-Null
        $LASTEXITCODE | Should -Be 0
    }

    It 'logs without displaying a message or applying settings to an unknown target' {
        & $script:wrapper 'invalid|path' $script:policySddl '1' '0' 'unknown' | Out-Null
        $LASTEXITCODE | Should -Be 0
    }

    It 'recognizes equivalent masks and reordered allow entries' {
        $equivalent = 'O:BAD:PAI(A;OICI;0x1200a9;;;BU)(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)'
        & $script:probe 'compare' $equivalent $script:policySddl | Out-Null
        $LASTEXITCODE | Should -Be 0
    }

    It 'detects different <Part>' -TestCases @(
        @{ Part = 'owner'; Sddl = 'O:SYD:PAI(A;OICI;GA;;;SY)(A;OICI;GA;;;BA)(A;OICI;GRGX;;;BU)' }
        @{ Part = 'access'; Sddl = 'O:BAD:PAI(A;OICI;GA;;;SY)(A;OICI;GA;;;BA)(A;OICI;GA;;;BU)' }
        @{ Part = 'inheritance'; Sddl = 'O:BAD:AI(A;OICI;GA;;;SY)(A;OICI;GA;;;BA)(A;OICI;GRGX;;;BU)' }
        @{ Part = 'extra access'; Sddl = 'O:BAD:PAI(A;OICI;GA;;;SY)(A;OICI;GA;;;BA)(A;OICI;GRGX;;;BU)(A;OICI;GA;;;AU)' }
        @{ Part = 'duplicate entries'; Sddl = 'O:BAD:PAI(A;OICI;GA;;;SY)(A;OICI;GA;;;SY)(A;OICI;GRGX;;;BU)' }
    ) {
        param($Part, $Sddl)
        & $script:probe 'compare' $Sddl $script:policySddl | Out-Null
        $LASTEXITCODE | Should -Be 1
    }

    It 'applies the policy to a new inert application folder without changing its parent or sibling' {
        $parent = Join-Path $TestDrive 'custom-location'
        $root = Join-Path $parent 'application'
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
        $sibling = Join-Path $parent 'unrelated.txt'
        Set-Content -LiteralPath $sibling -Value 'inert fixture'
        $parentBefore = (Get-Acl -LiteralPath $parent).Sddl
        $siblingBefore = (Get-Acl -LiteralPath $sibling).Sddl
        & $script:probe $root $script:policySddl | Out-Null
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
