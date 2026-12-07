// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using Microsoft.PowerToys.Settings.UI.Library;

namespace Microsoft.PowerToys.TextExpander.Editor.UnitTests;

/// <summary>
/// Text Expander's settings storage on a mock file system, tracking how many saves are published.
/// </summary>
internal sealed class MockSettingsStore : TextExpanderSettingsUtils
{
    public MockSettingsStore()
        : this(new MockFileSystem())
    {
    }

    private MockSettingsStore(MockFileSystem fileSystem)
        : base(fileSystem)
    {
        FileSystem = fileSystem;
    }

    public MockFileSystem FileSystem { get; }

    public int PublishCount { get; private set; }

    /// <summary>Writes the settings file as it was before the test.</summary>
    public void WriteExistingSettings(string json)
    {
        string path = GetSettingsFilePath(TextExpanderSettings.ModuleName);
        FileSystem.Directory.CreateDirectory(Path.GetDirectoryName(path));
        FileSystem.File.WriteAllText(path, json);
    }

    public override TextExpanderSettings UpdateOptions(Action<TextExpanderProperties> update)
    {
        PublishCount++;
        return base.UpdateOptions(update);
    }

    public override TextExpanderSettings UpdateSnippetsPath(string snippetsPath)
    {
        PublishCount++;
        return base.UpdateSnippetsPath(snippetsPath);
    }
}
