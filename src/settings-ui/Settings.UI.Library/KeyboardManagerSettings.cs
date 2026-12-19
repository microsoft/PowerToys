// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class KeyboardManagerSettings : BasePTModuleSettings, ISettingsConfig
    {
        public const string ModuleName = "Keyboard Manager";

        [JsonPropertyName("properties")]
        public KeyboardManagerProperties Properties { get; set; }

        public KeyboardManagerSettings()
        {
            Properties = new KeyboardManagerProperties();
            Version = "1";
            Name = ModuleName;
        }

        public string GetModuleName()
        {
            return Name;
        }

        /// <summary>
        /// Whether "{stem}.json" in the Keyboard Manager folder is one of the module's own files
        /// and not a remapping profile: the module settings, the editor's stores
        /// ("editorSettings*"), the keyboard assignments ("deviceProfiles"), the profile display
        /// names ("profileMetadata"), and dotted names such as backups and files being deleted.
        /// The editor, backup and restore, and the DSC profile resource all use this one rule, so
        /// that none of them treats such a file as a profile.
        /// </summary>
        /// <param name="stem">A file name without its ".json" extension.</param>
        /// <returns>True when the name is reserved and can't be a profile.</returns>
        public static bool IsReservedProfileFileStem(string stem)
        {
            ArgumentNullException.ThrowIfNull(stem);
            return stem.Contains('.') ||
                stem.Equals("settings", StringComparison.OrdinalIgnoreCase) ||
                stem.StartsWith("editorSettings", StringComparison.OrdinalIgnoreCase) ||
                stem.Equals("deviceProfiles", StringComparison.OrdinalIgnoreCase) ||
                stem.Equals("profileMetadata", StringComparison.OrdinalIgnoreCase);
        }

        // This can be utilized in the future if the settings.json file is to be modified/deleted.
        public bool UpgradeSettingsConfiguration()
        {
            return false;
        }

        public HotkeyAccessor[] GetAllHotkeyAccessors()
        {
            var hotkeyAccessors = new List<HotkeyAccessor>
            {
                new HotkeyAccessor(
                    () => Properties.EditorShortcut,
                    value => Properties.EditorShortcut = value ?? Properties.DefaultEditorShortcut,
                    "Editor_Shortcut"),
            };

            return hotkeyAccessors.ToArray();
        }
    }
}
