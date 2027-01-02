// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.Ext.ClipboardHistory.Helpers;

/// <summary>
/// Removes image previews that earlier versions cached in the temp folder.
/// </summary>
internal static class LegacyImageCache
{
    private static int _removalStarted;

    /// <summary>Gets the folder earlier versions wrote image previews to.</summary>
    internal static string CacheDirectory => Path.Combine(Path.GetTempPath(), "PowerToys", "CmdPal", "ClipboardHistory");

    /// <summary>Removes the cached previews once per process, off the calling thread.</summary>
    public static void RemoveInBackground()
    {
        if (Interlocked.Exchange(ref _removalStarted, 1) == 0)
        {
            _ = Task.Run(() => Remove(CacheDirectory));
        }
    }

    /// <summary>Deletes the cached previews, then the folder if nothing else is left in it.</summary>
    /// <param name="directory">The cache folder.</param>
    internal static void Remove(string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
            {
                return;
            }

            foreach (var path in Directory.EnumerateFiles(directory, "*.png"))
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    TryLogMessage($"Failed to remove cached clipboard image: {ex.Message}");
                }
            }

            if (!Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryLogMessage($"Failed to remove the clipboard image cache: {ex.Message}");
        }
    }

    private static void TryLogMessage(string message)
    {
        try
        {
            ExtensionHost.LogMessage(message);
        }
        catch (Exception)
        {
            // Logging must not fault the background cleanup.
        }
    }
}
