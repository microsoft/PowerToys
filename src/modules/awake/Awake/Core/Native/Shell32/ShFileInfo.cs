// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.Shell32
{
    /// <summary>
    /// SHFILEINFOW: the name and the icon of a file or an app.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct ShFileInfo
    {
        public nint HIcon;
        public int IIcon;
        public uint DwAttributes;
        public fixed char SzDisplayName[260];
        public fixed char SzTypeName[80];
    }
}
