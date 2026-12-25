// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Text;
using Microsoft.Win32;
using Windows.Win32;

namespace Microsoft.CmdPal.UI.Helpers;

/// <summary>
/// Rebuilds the interactive user's environment in shell order, following Windows Terminal's til::env.
/// https://github.com/microsoft/terminal/blob/105bb39c99541ebe0e3a52ba4e8815b6d2bac2b9/src/inc/til/env.h
/// </summary>
internal static class RegistryEnvironment
{
    private static readonly string[] SessionVariables =
    [
        "SystemRoot", "SystemDrive", "ALLUSERSPROFILE", "PUBLIC", "ProgramData", "COMPUTERNAME",
        "USERNAME", "USERDOMAIN", "USERDNSDOMAIN", "HOMEDRIVE", "HOMESHARE", "HOMEPATH",
        "USERPROFILE", "APPDATA", "LOCALAPPDATA",
    ];

    public static Dictionary<string, string> Read()
    {
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in SessionVariables)
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
            {
                variables[name] = value;
            }
        }

        // These paths must already be available when expanding machine values such as PSModulePath.
        using var version = Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion")
            ?? throw new IOException("Missing Windows version key.");
        ReadDirectory("ProgramFilesDir", "ProgramFiles");
        ReadDirectory("CommonFilesDir", "CommonProgramFiles");
        ReadDirectory("ProgramFilesDir (x86)", "ProgramFiles(x86)");
        ReadDirectory("CommonFilesDir (x86)", "CommonProgramFiles(x86)");
        ReadDirectory("ProgramW6432Dir", "ProgramW6432");
        ReadDirectory("CommonW6432Dir", "CommonProgramW6432");
        ReadDirectory("ProgramFilesDir (Arm)", "ProgramFiles(Arm)");
        ReadDirectory("CommonFilesDir (Arm)", "CommonProgramFiles(Arm)");

        using var machine = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Environment")
            ?? throw new IOException("Missing machine environment key.");
        using var user = Registry.CurrentUser.OpenSubKey("Environment");
        using var volatileUser = Registry.CurrentUser.OpenSubKey("Volatile Environment");
        using var process = Process.GetCurrentProcess();
        using var session = volatileUser?.OpenSubKey(process.SessionId.ToString(System.Globalization.CultureInfo.InvariantCulture));

        ReadLayer(variables, machine);
        ReadLayer(variables, user);
        ReadLayer(variables, volatileUser);
        ReadLayer(variables, session);
        return variables;

        void ReadDirectory(string key, string name)
        {
            if (version.GetValue(key) is string directory && directory.Length > 0)
            {
                variables[name] = directory;
            }
        }
    }

    internal static void ReadLayer(Dictionary<string, string> variables, RegistryKey? key)
    {
        if (key is null)
        {
            return;
        }

        // Expand against this snapshot, never the stale process environment. Read plain strings first.
        List<(string Name, string Value, bool IsPath)> expandable = [];
        foreach (var name in key.GetValueNames())
        {
            if (name.Length == 0 || name.Contains('='))
            {
                continue;
            }

            var kind = key.GetValueKind(name);
            if (kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString))
            {
                continue;
            }

            var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string
                ?? throw new IOException("Environment changed while reading a registry value.");
            var terminator = value.IndexOf('\0');
            if (terminator >= 0)
            {
                value = value[..terminator];
            }

            if (value.Length == 0)
            {
                continue;
            }

            // Some installers write PATH as REG_SZ even when it contains references.
            var isPath = name.Equals("Path", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LibPath", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Os2LibPath", StringComparison.OrdinalIgnoreCase);
            if (isPath || kind == RegistryValueKind.ExpandString)
            {
                expandable.Add((name, value, isPath));
            }
            else
            {
                SetVariable(variables, name, value);
            }
        }

        foreach (var (name, value, isPath) in expandable)
        {
            var expanded = Expand(variables, value);
            if (!isPath)
            {
                SetVariable(variables, name, expanded);
            }
            else if (variables.TryGetValue(name, out var existing))
            {
                variables[name] = existing.EndsWith(';') ? existing + expanded : existing + ';' + expanded;
            }
            else
            {
                variables[name] = expanded;
            }
        }
    }

    private static void SetVariable(Dictionary<string, string> variables, string name, string value)
    {
        var expanded = Expand(variables, value);
        if (name.Equals("TEMP", StringComparison.OrdinalIgnoreCase) || name.Equals("TMP", StringComparison.OrdinalIgnoreCase))
        {
            Span<char> buffer = stackalloc char[260];
            var length = PInvoke.GetShortPathName(expanded, buffer);
            if (length > buffer.Length)
            {
                buffer = new char[length];
                length = PInvoke.GetShortPathName(expanded, buffer);
            }

            if (length > 0 && length < buffer.Length)
            {
                expanded = buffer[..(int)length].ToString();
            }
        }

        variables[name] = expanded;
    }

    private static string Expand(Dictionary<string, string> variables, string value)
    {
        var start = value.IndexOf('%');
        if (start < 0)
        {
            return value;
        }

        var result = new StringBuilder(value.Length);
        var offset = 0;
        while (start >= 0)
        {
            var end = value.IndexOf('%', start + 1);
            if (end < 0)
            {
                break;
            }

            if (variables.TryGetValue(value[(start + 1)..end], out var replacement))
            {
                result.Append(value, offset, start - offset).Append(replacement);
                offset = end + 1;
            }

            start = value.IndexOf('%', end + 1);
        }

        return result.Append(value, offset, value.Length - offset).ToString();
    }
}
