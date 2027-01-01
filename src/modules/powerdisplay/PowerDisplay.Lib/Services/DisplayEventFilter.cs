// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace PowerDisplay.Common.Services
{
    /// <summary>
    /// Classifies Win32 display, device, and session messages that should trigger a
    /// debounced monitor rescan. Kept free of HWND / P/Invoke so it can be unit tested.
    /// </summary>
    public static class DisplayEventFilter
    {
        /// <summary>WM_DISPLAYCHANGE</summary>
        public const uint WmDisplayChange = 0x007E;

        /// <summary>WM_DEVICECHANGE</summary>
        public const uint WmDeviceChange = 0x0219;

        /// <summary>WM_WTSSESSION_CHANGE</summary>
        public const uint WmWtsSessionChange = 0x02B1;

        /// <summary>DBT_DEVICEARRIVAL</summary>
        public const uint DbtDeviceArrival = 0x8000;

        /// <summary>DBT_DEVICEREMOVECOMPLETE</summary>
        public const uint DbtDeviceRemoveComplete = 0x8004;

        /// <summary>DBT_DEVNODES_CHANGED</summary>
        public const uint DbtDevNodesChanged = 0x0007;

        /// <summary>WTS_CONSOLE_CONNECT</summary>
        public const uint WtsConsoleConnect = 0x1;

        /// <summary>WTS_SESSION_UNLOCK</summary>
        public const uint WtsSessionUnlock = 0x8;

        /// <summary>
        /// Returns whether <paramref name="message"/> / <paramref name="wParam"/> should
        /// start a debounced monitor rescan.
        /// </summary>
        public static bool ShouldRescan(uint message, nuint wParam)
        {
            if (message == WmDisplayChange)
            {
                return true;
            }

            if (message == WmDeviceChange)
            {
                return wParam == DbtDeviceArrival
                    || wParam == DbtDeviceRemoveComplete
                    || wParam == DbtDevNodesChanged;
            }

            if (message == WmWtsSessionChange)
            {
                return wParam == WtsConsoleConnect
                    || wParam == WtsSessionUnlock;
            }

            return false;
        }

        /// <summary>
        /// Returns a short diagnostic label for logs.
        /// </summary>
        public static string Describe(uint message, nuint wParam)
        {
            if (message == WmDisplayChange)
            {
                return "WM_DISPLAYCHANGE";
            }

            if (message == WmDeviceChange)
            {
                var device = wParam switch
                {
                    DbtDeviceArrival => "DBT_DEVICEARRIVAL",
                    DbtDeviceRemoveComplete => "DBT_DEVICEREMOVECOMPLETE",
                    DbtDevNodesChanged => "DBT_DEVNODES_CHANGED",
                    _ => $"wParam=0x{wParam:X}",
                };
                return $"WM_DEVICECHANGE ({device})";
            }

            if (message == WmWtsSessionChange)
            {
                var session = wParam switch
                {
                    WtsConsoleConnect => "WTS_CONSOLE_CONNECT",
                    WtsSessionUnlock => "WTS_SESSION_UNLOCK",
                    _ => $"wParam=0x{wParam:X}",
                };
                return $"WM_WTSSESSION_CHANGE ({session})";
            }

            return $"message=0x{message:X} wParam=0x{wParam:X}";
        }
    }
}
