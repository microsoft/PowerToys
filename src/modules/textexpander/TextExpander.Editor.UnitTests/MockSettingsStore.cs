// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.IO;
using System.IO.Abstractions.TestingHelpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.TextExpander.Storage;

namespace Microsoft.PowerToys.TextExpander.Editor.UnitTests;

/// <summary>
/// Text Expander's settings storage on a mock file system, with hooks to observe staged writes
/// and inject atomic publication failures.
/// </summary>
internal sealed class MockSettingsStore : TextExpanderSettingsUtils
{
    public MockSettingsStore(MockFileSystem fileSystem = null)
        : base(fileSystem ??= new MockFileSystem())
    {
        FileSystem = fileSystem;
    }

    public MockFileSystem FileSystem { get; }

    /// <summary>Gets or sets a value indicating whether publishing a staged save throws before replacing the file.</summary>
    public bool FailPublication { get; set; }

    public int PublishCount { get; private set; }

    public string StagedContents { get; private set; }

    /// <summary>Writes the settings file as it was before the test, without the injected save faults.</summary>
    public void WriteExistingSettings(string json, string powertoy = TextExpanderSettings.ModuleName)
    {
        string path = GetSettingsFilePath(powertoy);
        FileSystem.Directory.CreateDirectory(Path.GetDirectoryName(path));
        FileSystem.File.WriteAllText(path, json);
    }

    protected override void PublishStagedSettingsFile(string stagingPath, string settingsPath)
    {
        PublishCount++;
        StagedContents = FileSystem.File.ReadAllText(stagingPath);
        if (FailPublication)
        {
            throw new IOException("Injected atomic settings publication failure.");
        }

        base.PublishStagedSettingsFile(stagingPath, settingsPath);
    }
}
