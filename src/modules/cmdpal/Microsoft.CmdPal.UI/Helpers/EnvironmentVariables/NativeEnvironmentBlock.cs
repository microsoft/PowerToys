// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Windows.Win32;

namespace Microsoft.CmdPal.UI.Helpers;

/// <summary>
/// Opt-in alternative for comparing Userenv with shell-style expansion. The two can differ
/// when machine variables reference user or Program Files directories.
/// </summary>
internal static class NativeEnvironmentBlock
{
    public static unsafe EnvironmentSnapshot Read()
    {
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query | TokenAccessLevels.Duplicate);
        if (!PInvoke.CreateEnvironmentBlock(out var block, identity.AccessToken, false))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var entry = (char*)block; *entry != '\0';)
            {
                var text = new string(entry);
                var separator = text.IndexOf('=');
                if (separator > 0)
                {
                    variables[text[..separator]] = text[(separator + 1)..];
                }

                entry += text.Length + 1;
            }

            return new EnvironmentSnapshot(variables);
        }
        finally
        {
            PInvoke.DestroyEnvironmentBlock(block);
        }
    }
}
