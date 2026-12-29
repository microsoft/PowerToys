// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;
using System.Linq;

using Awake.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class LoggerTests
{
    private static readonly DirectoryInfo Folder = Directory.CreateDirectory(Path.Combine(Core.Constants.DataFolder, "Logs"));

    [TestMethod]
    public void Message_GoesIntoTheFileThatPowerToysHasOpen()
    {
        string path = Path.Combine(Folder.FullName, string.Create(CultureInfo.InvariantCulture, $"awake-log_{DateTime.Now:yyyy-MM-dd}.log"));
        string message = $"{Guid.NewGuid()}";

        using FileStream powerToys = new(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);

        Logger.LogInfo(message);

        using StreamReader log = new(path, new FileStreamOptions { Share = FileShare.ReadWrite });
        StringAssert.Matches(
            log.ReadToEnd().Split(Environment.NewLine).Single(line => line.EndsWith(message, StringComparison.Ordinal)),
            new(@"^\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{6}\] \[p-\d+\] \[t-\d+\] \[info\] LoggerTests\.cs::Message_GoesIntoTheFileThatPowerToysHasOpen::\d+ "));
    }

    [TestMethod]
    public void OldLogs_AreDeletedAfterThirtyDays()
    {
        FileInfo old = CreateFile("awake-log_old.log", days: 31);
        FileInfo recent = CreateFile("awake-log_recent.log", days: 29);
        DirectoryInfo earlierVersion = Folder.CreateSubdirectory("0.0.0.0");
        File.WriteAllText(Path.Combine(earlierVersion.FullName, "Log.log"), string.Empty);
        earlierVersion.LastWriteTime = old.LastWriteTime;

        Logger.DeleteOldLogs();

        Assert.IsFalse(File.Exists(old.FullName));
        Assert.IsTrue(File.Exists(recent.FullName));
        Assert.IsFalse(Directory.Exists(earlierVersion.FullName));
        recent.Delete();

        static FileInfo CreateFile(string name, int days)
        {
            FileInfo file = new(Path.Combine(Folder.FullName, name));
            file.Create().Dispose();
            file.LastWriteTime = DateTime.Now.AddDays(-days);
            return file;
        }
    }
}
