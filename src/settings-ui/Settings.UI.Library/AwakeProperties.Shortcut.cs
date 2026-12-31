// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

using Settings.UI.Library.Attributes;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    // Awake is built with AwakeProperties.cs, but without this file: the runner registers the shortcut and tells Awake when somebody presses it.
    public partial class AwakeProperties
    {
        [CmdConfigureIgnore]
        public static HotkeySettings DefaultActivationShortcut => new HotkeySettings(true, true, false, true, 0x41); // Win+Ctrl+Shift+A

        [JsonPropertyName("activationShortcut")]
        public HotkeySettings ActivationShortcut { get; set; } = DefaultActivationShortcut;
    }
}
