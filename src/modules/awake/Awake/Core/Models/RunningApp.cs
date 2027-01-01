// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

using Awake.Core.Native;

namespace Awake.Core.Models;

/// <summary>
/// A program that runs. The process is a handle to wait for its end, and the title is that of its window.
/// There may be no window and no icons.
/// </summary>
internal sealed record RunningApp(nint Process, string Name, string Title, string FileName, nint Icon, nint LargeIcon) : IDisposable
{
    public void Dispose()
    {
        Bridge.CloseHandle(Process);
        Bridge.DestroyIcon(Icon);
        Bridge.DestroyIcon(LargeIcon);
    }
}
