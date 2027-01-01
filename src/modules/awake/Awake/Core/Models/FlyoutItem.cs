// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Awake.Core.Native.User32;

namespace Awake.Core.Models;

internal enum FlyoutLook
{
    // How things stand, and what ends that.
    Status,

    // The time that is left, the app that has to end, or a large sign in their place.
    Time,
    App,
    Sign,

    // The round button on the horizon.
    Sun,
    Heading,

    // A line in the middle.
    Text,
    Button,
    AccentButton,
    Icon,
    Tile,
    Row,

    // A row that leads to another page.
    Link,

    // It is on or off, with the text below.
    Toggle,
    Wheel,

    // It colors the footer while Awake is on. Without a text, there is nothing to see.
    Warning,
}

/// <summary>
/// Something to read or to choose in the flyout. Its place is in pixels at a scaling of 100%. The icon is a
/// character of the icon font, and the image goes before it. What cannot be checked has no value for that. The
/// detail goes below the text of a row, and to the right of a state. The name is for screen readers, if the text
/// and the detail do not say it all. The hint explains more while the mouse rests on it.
/// </summary>
internal readonly record struct FlyoutItem(FlyoutLook Look, Rect Area, string Text, uint Command = 0, char Icon = '\0', bool? IsChecked = null, bool IsEnabled = true, nint Image = 0, string? Name = null, string? Detail = null, string? Hint = null, TimeWheel? Wheel = null)
{
    /// <summary>
    /// Gets what screen readers say.
    /// </summary>
    internal string FullName => Name ?? (Detail == null ? Text : $"{Text}, {Detail}");
}
