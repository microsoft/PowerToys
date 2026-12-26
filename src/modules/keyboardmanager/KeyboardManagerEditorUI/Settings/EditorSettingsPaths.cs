// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;

namespace KeyboardManagerEditorUI.Settings
{
    internal sealed class EditorSettingsPaths
    {
        internal EditorSettingsPaths(string directoryPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
            DirectoryPath = Path.GetFullPath(directoryPath);
            SettingsFilePath = Path.Combine(DirectoryPath, "editorSettings.json");
            TransactionLockFilePath = Path.Combine(DirectoryPath, "editorTransaction.lock");
        }

        internal string DirectoryPath { get; }

        internal string SettingsFilePath { get; }

        internal string TransactionLockFilePath { get; }
    }
}
