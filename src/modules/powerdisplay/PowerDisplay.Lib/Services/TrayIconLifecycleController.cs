// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace PowerDisplay.Common.Services;

/// <summary>
/// Coordinates the Shell notification icon lifecycle so repeated settings updates do not send
/// duplicate <c>NIM_ADD</c> requests, while Explorer restarts (<c>TaskbarCreated</c>), startup
/// retries (<c>WM_WINDOWPOSCHANGING</c>), and show/hide toggles keep icon state and native
/// resources consistent.
/// </summary>
public sealed class TrayIconLifecycleController
{
    private readonly ITrayIconHost _host;

    private bool _shouldShow;
    private bool _isIconAdded;
    private bool _pendingTaskbarRestart;
    private int _transitionDepth;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrayIconLifecycleController"/> class.
    /// </summary>
    /// <param name="host">The platform host executing native tray icon operations.</param>
    public TrayIconLifecycleController(ITrayIconHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    /// <summary>
    /// Gets a value indicating whether the tray icon is currently configured to be shown.
    /// </summary>
    public bool ShouldShow => _shouldShow;

    /// <summary>
    /// Gets a value indicating whether the tray icon is currently registered with the Windows Shell.
    /// </summary>
    public bool IsIconAdded => _isIconAdded;

    /// <summary>
    /// Applies the desired tray icon visibility. When the icon is already registered with the
    /// Shell and <paramref name="shouldShow"/> is <see langword="true"/>, <c>NIM_ADD</c> is not
    /// invoked again.
    /// </summary>
    /// <param name="shouldShow"><see langword="true"/> to show the icon; <see langword="false"/> to destroy it.</param>
    public void Apply(bool shouldShow)
    {
        _transitionDepth++;
        try
        {
            if (shouldShow)
            {
                _shouldShow = true;
                EnsureIconAddedCore();
            }
            else
            {
                DestroyCore();
            }

            DrainPendingTaskbarRestart();
        }
        finally
        {
            _transitionDepth--;
        }
    }

    /// <summary>
    /// Removes the tray icon from the Shell (if registered) and releases all backing native resources.
    /// </summary>
    public void Destroy()
    {
        _transitionDepth++;
        try
        {
            DestroyCore();
        }
        finally
        {
            _transitionDepth--;
        }
    }

    /// <summary>
    /// Retries <c>NIM_ADD</c> on <c>WM_WINDOWPOSCHANGING</c> when the icon should be shown but has
    /// not yet been accepted by the Shell (for example, when Explorer was not ready at startup).
    /// </summary>
    public void HandleWindowPosChanging()
    {
        if (_transitionDepth > 0 || !_shouldShow || _isIconAdded)
        {
            return;
        }

        _transitionDepth++;
        try
        {
            EnsureIconAddedCore();
            DrainPendingTaskbarRestart();
        }
        finally
        {
            _transitionDepth--;
        }
    }

    /// <summary>
    /// Re-adds or refreshes the tray icon when Explorer broadcasts <c>TaskbarCreated</c>,
    /// provided the icon is currently supposed to be shown.
    /// </summary>
    public void HandleTaskbarRestart()
    {
        if (!_shouldShow)
        {
            return;
        }

        if (_transitionDepth > 0)
        {
            _pendingTaskbarRestart = true;
            return;
        }

        _transitionDepth++;
        try
        {
            HandleTaskbarRestartCore();
            DrainPendingTaskbarRestart();
        }
        finally
        {
            _transitionDepth--;
        }
    }

    private void HandleTaskbarRestartCore()
    {
        // Explorer either restarted and discarded the Shell's notification icon table, or broadcast
        // TaskbarCreated after a display/DPI change while retaining existing icons. Clear the added
        // flag and invalidate cached icon bounds before re-adding (with NIM_MODIFY fallback).
        _isIconAdded = false;
        _host.OnTaskbarRestart();
        EnsureIconAddedCore();
    }

    private void DrainPendingTaskbarRestart()
    {
        if (_transitionDepth != 1)
        {
            return;
        }

        while (_pendingTaskbarRestart && _shouldShow)
        {
            _pendingTaskbarRestart = false;
            HandleTaskbarRestartCore();
        }

        _pendingTaskbarRestart = false;
    }

    private void EnsureIconAddedCore()
    {
        if (!_host.EnsureWindow() || !_host.EnsureIconData())
        {
            return;
        }

        if (!_isIconAdded)
        {
            // Clear any TaskbarCreated received while creating the window, since we are about to
            // register the icon now.
            _pendingTaskbarRestart = false;

            if (!_host.TryAddNotifyIcon() && !_host.TryModifyNotifyIcon())
            {
                // Shell_NotifyIcon(NIM_ADD) and NIM_MODIFY can both fail if explorer.exe isn't ready
                // yet (e.g., during system startup). Keep the message window and icon resources alive
                // so WM_WINDOWPOSCHANGING or TaskbarCreated can retry later without leaking handles.
                _host.OnAddNotifyIconFailed();
                return;
            }

            _isIconAdded = true;
        }

        _host.EnsurePopupMenu();
        _host.OnIconReady();
    }

    private void DestroyCore()
    {
        _shouldShow = false;
        _pendingTaskbarRestart = false;
        _host.OnBeforeDestroy();

        if (_isIconAdded)
        {
            _isIconAdded = false;
            if (!_host.TryDeleteNotifyIcon())
            {
                _host.OnDeleteNotifyIconFailed();
            }
        }

        _host.ReleaseResources();
    }
}
