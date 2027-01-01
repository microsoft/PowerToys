// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace PowerDisplay.Common.Services;

/// <summary>
/// Platform hooks used by <see cref="TrayIconLifecycleController"/> to manage the
/// notification icon and its backing native resources without depending on WinUI or Win32
/// directly in unit tests.
/// </summary>
public interface ITrayIconHost
{
    bool EnsureWindow();

    bool EnsureIconData();

    bool TryAddNotifyIcon();

    bool TryModifyNotifyIcon();

    void OnAddNotifyIconFailed();

    void EnsurePopupMenu();

    void OnIconReady();

    void OnTaskbarRestart();

    void OnBeforeDestroy();

    bool TryDeleteNotifyIcon();

    void OnDeleteNotifyIconFailed();

    void ReleaseResources();
}
