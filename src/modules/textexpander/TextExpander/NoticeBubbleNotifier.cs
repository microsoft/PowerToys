// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.InputEngine;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Adapts <see cref="NoticeBubble"/> to <see cref="IUserNotifier"/> so the engine depends on the neutral InputEngine seam
/// without coupling the linked NoticeBubble source files to InputEngine.
/// </summary>
internal sealed class NoticeBubbleNotifier : IUserNotifier
{
    public static NoticeBubbleNotifier Instance { get; } = new();

    public void Show(IntPtr targetWindow, string heading, string message)
        => NoticeBubble.Show(targetWindow, heading, message);

    public void NotifyUserInput()
        => NoticeBubble.OnUserInput();

    public bool IsNoticeWindow(IntPtr window)
        => NoticeBubble.IsNoticeWindow(window);

    public void Shutdown(TimeSpan timeout)
        => NoticeBubble.Shutdown(timeout);
}
