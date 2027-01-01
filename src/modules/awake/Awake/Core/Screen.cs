// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

using Awake.Core.Native;
using Awake.Core.Native.User32;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// Turns the screen off right away, instead of when Windows would do it.
/// </summary>
internal static unsafe class Screen
{
    internal const uint TimerId = 3;

    /// <summary>
    /// Turns the screen off once the mouse and the keyboard have rested for a second. Any input turns it on again, even
    /// the end of the click that has chosen this.
    /// </summary>
    internal static void TurnOff()
    {
        LastInputInfo input = new() { CbSize = (uint)sizeof(LastInputInfo) };
        Bridge.GetLastInputInfo(ref input);
        int wait = 1000 - (Environment.TickCount - (int)input.DwTime);

        if (wait > 0)
        {
            Bridge.SetTimer(MessageLoop.Window, TimerId, (uint)wait, 0);
            return;
        }

        Bridge.KillTimer(MessageLoop.Window, TimerId);
        Bridge.DefWindowProcW(MessageLoop.Window, WM_SYSCOMMAND, SC_MONITORPOWER, 2);
    }
}
