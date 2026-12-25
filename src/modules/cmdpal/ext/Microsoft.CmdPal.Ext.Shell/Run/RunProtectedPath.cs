// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Security.AccessControl;
using System.Security.Principal;

namespace Microsoft.CmdPal.Ext.Run;

internal static class RunProtectedPath
{
    private const FileSystemRights WriteRights = FileSystemRights.Write | FileSystemRights.Delete |
        FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    // GENERIC_WRITE and GENERIC_ALL can also appear on an unexpanded access rule.
    private const int WriteMask = (int)WriteRights | 0x40000000 | 0x10000000;
    private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    internal static bool IsProtected(string path, FileStream file)
    {
        var root = FindRoot(
            path,
            Environment.SystemDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        if (root is null)
        {
            return false;
        }

        try
        {
            if (!IsProtected(file.GetAccessControl()))
            {
                return false;
            }

            // Installers can grant write access to subdirectories under Program Files.
            for (var directory = Directory.GetParent(path); directory is not null; directory = directory.Parent)
            {
                if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint) || !IsProtected(directory.GetAccessControl()))
                {
                    return false;
                }

                if (directory.FullName.Equals(root, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
        {
            // Unreadable permissions require explicit approval.
        }

        return false;
    }

    internal static string? FindRoot(string path, params ReadOnlySpan<string> roots)
    {
        foreach (var root in roots)
        {
            if (!string.IsNullOrEmpty(root) && path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return root;
            }
        }

        return null;
    }

    private static bool IsProtected(FileSystemSecurity security)
    {
        return IsProtected(new RawSecurityDescriptor(security.GetSecurityDescriptorBinaryForm(), 0));
    }

    internal static bool IsProtected(RawSecurityDescriptor descriptor)
    {
        if (!IsPrivileged(descriptor.Owner) || descriptor.DiscretionaryAcl is not { } acl)
        {
            return false;
        }

        foreach (GenericAce ace in acl)
        {
            if ((ace.AceFlags & AceFlags.InheritOnly) != 0)
            {
                continue;
            }

            // Be conservative about unfamiliar rules and grants restricted by deny entries.
            if (ace is not QualifiedAce entry ||
                (entry.AceQualifier == AceQualifier.AccessAllowed && (entry.AccessMask & WriteMask) != 0 && !IsPrivileged(entry.SecurityIdentifier)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPrivileged(SecurityIdentifier? sid)
    {
        return sid is not null && (sid.IsWellKnown(WellKnownSidType.LocalSystemSid) ||
            sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.Value == TrustedInstaller);
    }
}
