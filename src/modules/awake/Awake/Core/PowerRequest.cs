// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Awake.Core.Native;
using Awake.Core.Native.Kernel32;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// The request that keeps the computer awake. "powercfg /requests" shows it with its reason.
/// </summary>
internal static unsafe class PowerRequest
{
    private static nint _request;

    internal static bool IsSet => _request != 0;

    /// <summary>
    /// Replaces the request, and returns whether Windows granted the new one.
    /// </summary>
    internal static bool Set(string reason, bool keepDisplayOn)
    {
        nint request;

        fixed (char* reasonText = reason)
        {
            request = Bridge.PowerCreateRequest(new ReasonContext { Flags = POWER_REQUEST_CONTEXT_SIMPLE_STRING, SimpleReasonString = reasonText });
        }

        bool isGranted = Bridge.PowerSetRequest(request, PowerRequestSystemRequired) &&
            (!keepDisplayOn || Bridge.PowerSetRequest(request, PowerRequestDisplayRequired));

        // The previous request goes last, so that the computer is kept awake throughout.
        Clear();
        _request = request;
        return isGranted;
    }

    internal static void Clear()
    {
        if (_request != 0)
        {
            Bridge.CloseHandle(_request);
            _request = 0;
        }
    }
}
