// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace Microsoft.CmdPal.UI.Dock;

internal sealed class DockAutoHideRegistration
{
    private readonly DockAppBar.SendAppBarMessage _send;
    private readonly APPBARDATA _edge;
    private readonly bool _useMonitor;
    private bool _wasOccupied;

    internal DockAutoHideRegistration(HWND hwnd, uint edge, RECT? monitorBounds, DockAppBar.SendAppBarMessage send)
    {
        _send = send;
        _useMonitor = monitorBounds.HasValue;
        _edge = new APPBARDATA
        {
            cbSize = (uint)Marshal.SizeOf<APPBARDATA>(),
            hWnd = hwnd,
            uEdge = edge,
            rc = monitorBounds.GetValueOrDefault(),
        };
    }

    internal bool TryRegister(bool taskbarConflict)
    {
        if (!taskbarConflict && SetAutoHide(register: true))
        {
            return true;
        }

        _wasOccupied = IsOccupied(taskbarConflict);
        return false;
    }

    internal bool TryRecover(bool taskbarConflict, RECT pinnedBounds)
    {
        // A rejected registration can report no owner. Wait for a known blocker to leave.
        var wasOccupied = _wasOccupied;
        _wasOccupied = IsOccupied(taskbarConflict);
        if (!wasOccupied || _wasOccupied || !SetAutoHide(register: true))
        {
            return false;
        }

        // Removing and recreating the pinned appbar generates the work area changes that
        // trigger another retry. Only give up its space once the Shell accepts auto-hide.
        var data = _edge;
        data.rc = DockAppBar.ApplyDockThickness(pinnedBounds, data.uEdge, thicknessPixels: 0);
        _ = _send(PInvoke.ABM_SETPOS, ref data);
        return true;
    }

    internal void Unregister()
    {
        _ = SetAutoHide(register: false);
    }

    private bool IsOccupied(bool taskbarConflict)
    {
        var data = _edge;
        var message = _useMonitor ? PInvoke.ABM_GETAUTOHIDEBAREX : PInvoke.ABM_GETAUTOHIDEBAR;
        return taskbarConflict || _send(message, ref data) != 0;
    }

    private bool SetAutoHide(bool register)
    {
        var data = _edge;
        data.lParam = new LPARAM(register ? 1 : 0);
        var message = _useMonitor ? PInvoke.ABM_SETAUTOHIDEBAREX : PInvoke.ABM_SETAUTOHIDEBAR;
        return _send(message, ref data) != 0;
    }
}
