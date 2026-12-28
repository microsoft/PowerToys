// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.User32
{
    /// <summary>
    /// TPMPARAMS: the part of the screen a menu is to stay clear of.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct TrackPopupMenuParameters
    {
        public uint CbSize;
        public Rect Exclude;
    }
}
