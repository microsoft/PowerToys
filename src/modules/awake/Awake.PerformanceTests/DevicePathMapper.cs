// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Translates NT device paths (\Device\HarddiskVolume3\...) to drive-letter paths.
    /// </summary>
    internal static unsafe class DevicePathMapper
    {
        private static List<KeyValuePair<string, string>>? _devices;

        internal static string? ToDosPath(string devicePath)
        {
            _devices ??= LoadDevices();
            foreach (KeyValuePair<string, string> device in _devices)
            {
                if (devicePath.StartsWith(device.Key, StringComparison.OrdinalIgnoreCase))
                {
                    return string.Concat(device.Value, devicePath.AsSpan(device.Key.Length));
                }
            }

            return null;
        }

        private static List<KeyValuePair<string, string>> LoadDevices()
        {
            List<KeyValuePair<string, string>> devices = new List<KeyValuePair<string, string>>();
            char* target = stackalloc char[512];
            foreach (string drive in Environment.GetLogicalDrives())
            {
                string letter = drive.Substring(0, 2);
                uint length = Native.QueryDosDeviceW(letter, target, 512);
                if (length > 0)
                {
                    string device = new string(target);
                    devices.Add(new KeyValuePair<string, string>(device + "\\", letter + "\\"));
                }
            }

            return devices;
        }
    }
}
