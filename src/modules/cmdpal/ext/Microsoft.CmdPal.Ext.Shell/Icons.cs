// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Ext.Run;
using Microsoft.CmdPal.Ext.Shell.Helpers;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.Ext.Shell;

internal sealed class Icons
{
    internal static IconInfo RunV2Icon { get; } = IconHelpers.FromRelativePath("Assets\\Run.svg");

    internal static IconInfo ShellIcon { get; } = new IconInfo("\uE756"); // CommandPrompt

    internal static IconInfo FolderIcon { get; } = new IconInfo("📁");

    internal static IconInfo AdminIcon { get; } = new IconInfo("\xE7EF"); // Admin Icon

    internal static IconInfo UserIcon { get; } = new IconInfo("\xE7EE"); // User Icon

    internal static IconInfo HistoryIcon { get; } = new IconInfo("\uE81C"); // HistoryIcon

    internal static IconInfo OpenUrlIcon { get; } = new IconInfo("\ue8a7"); // Open

    internal static IconInfo ForShell(RunShell shell)
    {
        // Inbox shells launch by name. Give the icon loader an absolute path without searching PATH.
        var path = shell.Kind switch
        {
            ExecutionShell.Cmd => Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            ExecutionShell.Powershell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),

            // The native thumbnail loader needs Windows separators, including for custom templates.
            _ => shell.Executable.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar),
        };

        if (!Path.IsPathFullyQualified(path))
        {
            return ShellIcon;
        }

        // Git's bin\bash.exe has a generic executable icon. Prefer the adjacent Git Bash launcher.
        if (shell.Kind == ExecutionShell.GitBash && Path.GetDirectoryName(Path.GetDirectoryName(path)) is { } git)
        {
            return new IconInfo(AppIconProtocol.Create(Path.Combine(git, "git-bash.exe"), path));
        }

        return new IconInfo(AppIconProtocol.Create(path));
    }
}
