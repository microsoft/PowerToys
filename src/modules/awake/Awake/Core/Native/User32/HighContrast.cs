// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.User32
{
    /// <summary>
    /// HIGHCONTRASTW: whether a contrast theme is on.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct HighContrast
    {
        public uint CbSize;
        public uint DwFlags;
        public nint LpszDefaultScheme;
    }
}
