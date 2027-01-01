// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;

using Settings.UI.Library.Attributes;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class PeekProperties
    {
        [CmdConfigureIgnore]
        public HotkeySettings DefaultActivationShortcut => new HotkeySettings(false, true, false, false, 0x20);

        public PeekProperties()
        {
            ActivationShortcut = DefaultActivationShortcut;
            AlwaysRunNotElevated = new BoolProperty(true);
            AlwaysOnTop = new BoolProperty(false);
            ShowTaskbarIcon = new BoolProperty(true);
            CloseAfterLosingFocus = new BoolProperty(false);
            ConfirmFileDelete = new BoolProperty(true);
            EnableSpaceToActivate = new BoolProperty(true); // Toggle is ON by default for new users. No impact on existing users.
            ShowFilePreviewTooltip = new BoolProperty(true);
        }

        public HotkeySettings ActivationShortcut { get; set; }

        public BoolProperty AlwaysRunNotElevated { get; set; }

        public BoolProperty AlwaysOnTop { get; set; }

        public BoolProperty ShowTaskbarIcon { get; set; }

        public BoolProperty CloseAfterLosingFocus { get; set; }

        public BoolProperty ConfirmFileDelete { get; set; }

        public BoolProperty EnableSpaceToActivate { get; set; }

        public BoolProperty ShowFilePreviewTooltip { get; set; }

        /// <summary>
        /// Gets the shortcut that opens Peek. When EnableSpaceToActivate is on, Peek opens with the Space key alone,
        /// whatever ActivationShortcut holds (the default settings still hold Ctrl+Space there).
        /// </summary>
        public HotkeySettings GetEffectiveActivationShortcut()
        {
            return EnableSpaceToActivate.Value ? new HotkeySettings(false, false, false, false, 0x20) : ActivationShortcut;
        }

        public override string ToString() => JsonSerializer.Serialize(this, SettingsSerializationContext.Default.PeekProperties);
    }
}
