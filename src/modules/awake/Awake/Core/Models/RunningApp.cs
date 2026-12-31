// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

using Awake.Core.Native;

namespace Awake.Core.Models;

/// <summary>
/// A program with a window. The process is a handle to wait for its end, the title is that of the window,
/// and there may be no icons.
/// </summary>
internal sealed record RunningApp(nint Process, string Name, string Title, nint Icon, nint LargeIcon) : IDisposable
{
    public void Dispose()
    {
        Bridge.CloseHandle(Process);
        Bridge.DestroyIcon(Icon);
        Bridge.DestroyIcon(LargeIcon);
    }
}
