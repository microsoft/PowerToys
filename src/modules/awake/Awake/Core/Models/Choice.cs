// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Models;

/// <summary>
/// Something users can choose, in the tray menu as well as in the console. It may open further choices.
/// </summary>
internal readonly record struct Choice(TrayCommands Command, string Text, bool? IsChecked = null, bool IsEnabled = true, params Choice[] Choices)
{
    /// <summary>
    /// Gets a value indicating whether the choice is on or off by itself. Of the others, only one is checked at a time.
    /// </summary>
    internal bool IsSwitch => Command is TrayCommands.TC_DISPLAY_SETTING or TrayCommands.TC_ALLOW_DISPLAY_OFF_LOCKED or TrayCommands.TC_ALLOW_SLEEP_ON_BATTERY or TrayCommands.TC_KEEP_AWAKE_LID_CLOSED or TrayCommands.TC_OFF_AT_RESTART;
}
