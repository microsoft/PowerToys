// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

#pragma once

#include <Windows.h>
#include <AclAPI.h>
#include <sddl.h>
#include <memory>

enum class InstallFolderState
{
    Missing,
    Matching,
    Different,
    Unknown
};

inline bool InstallFolderPolicyMatches(PSECURITY_DESCRIPTOR current, PSECURITY_DESCRIPTOR expected)
{
    PSID currentOwner = nullptr;
    PSID expectedOwner = nullptr;
    PACL currentAcl = nullptr;
    PACL expectedAcl = nullptr;
    BOOL defaulted = FALSE;
    BOOL currentPresent = FALSE;
    BOOL expectedPresent = FALSE;
    SECURITY_DESCRIPTOR_CONTROL currentControl = 0;
    SECURITY_DESCRIPTOR_CONTROL expectedControl = 0;
    DWORD revision = 0;
    if (!GetSecurityDescriptorOwner(current, &currentOwner, &defaulted) ||
        !GetSecurityDescriptorOwner(expected, &expectedOwner, &defaulted) ||
        !currentOwner || !expectedOwner || !EqualSid(currentOwner, expectedOwner) ||
        !GetSecurityDescriptorControl(current, &currentControl, &revision) ||
        !GetSecurityDescriptorControl(expected, &expectedControl, &revision) ||
        (currentControl & SE_DACL_PROTECTED) != (expectedControl & SE_DACL_PROTECTED) ||
        !GetSecurityDescriptorDacl(current, &currentPresent, &currentAcl, &defaulted) ||
        !GetSecurityDescriptorDacl(expected, &expectedPresent, &expectedAcl, &defaulted) ||
        !currentPresent || !expectedPresent || !currentAcl || !expectedAcl ||
        currentAcl->AceCount != expectedAcl->AceCount)
    {
        return false;
    }

    GENERIC_MAPPING mapping{ FILE_GENERIC_READ, FILE_GENERIC_WRITE, FILE_GENERIC_EXECUTE, FILE_ALL_ACCESS };
    for (DWORD i = 0; i < expectedAcl->AceCount; ++i)
    {
        ACCESS_ALLOWED_ACE* expectedAce = nullptr;
        if (!GetAce(expectedAcl, i, reinterpret_cast<void**>(&expectedAce)) ||
            expectedAce->Header.AceType != ACCESS_ALLOWED_ACE_TYPE)
        {
            return false;
        }
        DWORD expectedMask = expectedAce->Mask;
        MapGenericMask(&expectedMask, &mapping);
        DWORD matches = 0;
        for (DWORD j = 0; j < currentAcl->AceCount; ++j)
        {
            ACCESS_ALLOWED_ACE* currentAce = nullptr;
            if (!GetAce(currentAcl, j, reinterpret_cast<void**>(&currentAce)) ||
                currentAce->Header.AceType != ACCESS_ALLOWED_ACE_TYPE)
            {
                return false;
            }
            DWORD currentMask = currentAce->Mask;
            MapGenericMask(&currentMask, &mapping);
            if (currentAce->Header.AceFlags == expectedAce->Header.AceFlags &&
                currentMask == expectedMask &&
                EqualSid(&currentAce->SidStart, &expectedAce->SidStart))
            {
                ++matches;
            }
        }
        if (matches != 1)
        {
            return false;
        }
    }
    return true;
}

inline InstallFolderState GetInstallFolderState(PCWSTR path, PCWSTR expectedSddl)
{
    if (!path || !*path)
    {
        return InstallFolderState::Unknown;
    }
    const DWORD attributes = GetFileAttributesW(path);
    if (attributes == INVALID_FILE_ATTRIBUTES)
    {
        const DWORD error = GetLastError();
        return error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND ?
                   InstallFolderState::Missing :
                   InstallFolderState::Unknown;
    }
    if (!(attributes & FILE_ATTRIBUTE_DIRECTORY))
    {
        return InstallFolderState::Unknown;
    }

    PSECURITY_DESCRIPTOR current = nullptr;
    PSECURITY_DESCRIPTOR expected = nullptr;
    const DWORD error = GetNamedSecurityInfoW(path, SE_FILE_OBJECT, OWNER_SECURITY_INFORMATION | DACL_SECURITY_INFORMATION, nullptr, nullptr, nullptr, nullptr, &current);
    std::unique_ptr<void, decltype(&LocalFree)> currentGuard{ current, LocalFree };
    if (error != ERROR_SUCCESS)
    {
        return InstallFolderState::Unknown;
    }
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(expectedSddl, SDDL_REVISION_1, &expected, nullptr))
    {
        return InstallFolderState::Unknown;
    }
    std::unique_ptr<void, decltype(&LocalFree)> expectedGuard{ expected, LocalFree };
    return InstallFolderPolicyMatches(current, expected) ? InstallFolderState::Matching : InstallFolderState::Different;
}

inline constexpr bool ShouldApplyInstallFolderPolicy(InstallFolderState state, bool force)
{
    return state == InstallFolderState::Missing || (state == InstallFolderState::Different && force);
}
