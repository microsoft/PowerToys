// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.InputEngine;

/// <summary>
/// Displays non-activating transient user notices associated with a target window.
/// </summary>
public interface IUserNotifier
{
    /// <summary>
    /// Displays a transient notice with <paramref name="heading"/> and <paramref name="message"/> near <paramref name="targetWindow"/>.
    /// </summary>
    /// <param name="targetWindow">The foreground window associated with the notice.</param>
    /// <param name="heading">The short heading text for the notice.</param>
    /// <param name="message">The body text for the notice.</param>
    void Show(IntPtr targetWindow, string heading, string message);

    /// <summary>
    /// Notifies the UI that the user generated new keyboard or mouse input so any visible notice can dismiss promptly.
    /// </summary>
    void NotifyUserInput();

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="window"/> belongs to this notifier's notice surface.
    /// </summary>
    /// <param name="window">The window handle to inspect.</param>
    /// <returns><see langword="true"/> if <paramref name="window"/> is a notice window; otherwise <see langword="false"/>.</returns>
    bool IsNoticeWindow(IntPtr window);

    /// <summary>
    /// Shuts down the notifier and waits up to <paramref name="timeout"/> for its UI thread to exit cleanly.
    /// </summary>
    /// <param name="timeout">Maximum time to wait for clean shutdown.</param>
    void Shutdown(TimeSpan timeout);
}
