// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.AccessControl;

namespace Awake.Core;

/// <summary>
/// Writes to the log that PowerToys keeps about starting and stopping Awake, in the same format. ManagedCommon.Logger
/// writes to another file, and loads the PowerToys interop library, which takes a tenth of the time Awake needs to start.
/// </summary>
internal static class Logger
{
    // LogSettings in src/common/logger/logger_settings.h has the same path, and the same number of days.
    private const int DaysToKeep = 30;

    private const int BufferSize = 4096;

    private static readonly DirectoryInfo Folder = new(Path.Combine(Constants.DataFolder, "Logs"));

    internal static void LogInfo(string message, [CallerMemberName] string member = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) =>
        Log("info", message, member, file, line);

    internal static void LogError(string message, [CallerMemberName] string member = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) =>
        Log("error", message, member, file, line);

    internal static void LogError(string message, Exception exception, [CallerMemberName] string member = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) =>
        Log("error", $"{message}{Environment.NewLine}{exception}", member, file, line);

    /// <summary>
    /// Deletes old logs, and the folders that earlier versions had for theirs.
    /// </summary>
    internal static void DeleteOldLogs()
    {
        DateTime oldest = DateTime.Now.AddDays(-DaysToKeep);

        try
        {
            foreach (FileSystemInfo item in Folder.GetFileSystemInfos().Where(item => item.LastWriteTime < oldest))
            {
                if (item is DirectoryInfo folder)
                {
                    folder.Delete(recursive: true);
                }
                else
                {
                    item.Delete();
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogError("Could not delete the old logs.", e);
        }
    }

    private static void Log(string level, string message, string member, string file, int line)
    {
        DateTime now = DateTime.Now;

        try
        {
            Folder.Create();
            FileInfo today = new(Path.Combine(Folder.FullName, string.Create(CultureInfo.InvariantCulture, $"awake-log_{now:yyyy-MM-dd}.log")));

            // PowerToys may write at the same time. Without the right to do more than append, this cannot overwrite it.
            using StreamWriter log = new(today.Create(FileMode.Append, FileSystemRights.AppendData, FileShare.ReadWrite, BufferSize, FileOptions.None, null));
            log.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"[{now:yyyy-MM-dd HH:mm:ss.ffffff}] [p-{Environment.ProcessId}] [t-{Environment.CurrentManagedThreadId}] [{level}] {Path.GetFileName(file)}::{member}::{line} {message}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Awake works without a log as well.
        }
    }
}
