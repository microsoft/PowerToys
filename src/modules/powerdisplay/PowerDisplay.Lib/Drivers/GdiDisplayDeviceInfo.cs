// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace PowerDisplay.Common.Drivers
{
    /// <summary>
    /// Active monitor metadata returned by <c>EnumDisplayDevicesW</c> for a single GDI display source.
    /// Used on duplicated display sources to enrich <see cref="MonitorDisplayInfo"/> targets with GDI
    /// monitor descriptions and enumeration order.
    /// </summary>
    internal readonly record struct GdiDisplayDeviceInfo(
        int DeviceIndex,
        string MonitorId,
        string DeviceString);
}
