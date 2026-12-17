// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;
using Settings.UI.Library.Attributes;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class WordCountProperties
    {
        [JsonIgnore]
        [CmdConfigureIgnore]
        public HotkeySettings DefaultActivationShortcut => new HotkeySettings(false, true, true, true, 0x43);

        private HotkeySettings _activationShortcut;

        [JsonPropertyName("ActivationShortcut")]
        public HotkeySettings ActivationShortcut
        {
            get => _activationShortcut;
            set => _activationShortcut = value ?? DefaultActivationShortcut;
        }

        public WordCountProperties()
        {
            ActivationShortcut = DefaultActivationShortcut;
        }
    }
}
