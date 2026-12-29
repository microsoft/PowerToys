// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.Gdiplus
{
    /// <summary>
    /// GdiplusStartupInput: what GDI+ starts with.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct StartupInput
    {
        public uint GdiplusVersion;
        public nint DebugEventCallback;
        public int SuppressBackgroundThread;
        public int SuppressExternalCodecs;
    }
}
