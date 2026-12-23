// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace PowerDisplay.Common.Drivers
{
    /// <summary>
    /// Win32 DISPLAY_DEVICEW structure used with EnumDisplayDevicesW.
    /// Fixed buffers keep the layout blittable for LibraryImport and Native AOT.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public unsafe struct DisplayDevice
    {
        public uint Cb;

        public fixed ushort DeviceName[32];

        public fixed ushort DeviceString[128];

        public uint StateFlags;

        public fixed ushort DeviceId[128];

        public fixed ushort DeviceKey[128];

        public readonly string GetDeviceName()
        {
            fixed (ushort* ptr = DeviceName)
            {
                return new string((char*)ptr);
            }
        }

        public readonly string GetDeviceString()
        {
            fixed (ushort* ptr = DeviceString)
            {
                return new string((char*)ptr);
            }
        }

        public readonly string GetDeviceId()
        {
            fixed (ushort* ptr = DeviceId)
            {
                return new string((char*)ptr);
            }
        }
    }
}
