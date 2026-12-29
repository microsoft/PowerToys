// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.Dwmapi
{
    /// <summary>
    /// MARGINS: how far the frame of a window reaches into it.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Margins
    {
        public int CxLeftWidth;
        public int CxRightWidth;
        public int CyTopHeight;
        public int CyBottomHeight;
    }
}
