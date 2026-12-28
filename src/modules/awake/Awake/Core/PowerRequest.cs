// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.Kernel32;

namespace Awake.Core
{
    /// <summary>
    /// The power request through which Awake keeps the computer awake.
    /// </summary>
    /// <remarks>
    /// <para>A power request is an object that Windows keeps on behalf of Awake. It says what is
    /// asked for, the system or the system and the display, and it says why, in words:
    /// <c>powercfg /requests</c> shows that text to whoever wonders what keeps their computer
    /// from going to sleep. While Awake asks for nothing, there is no request.</para>
    /// <para>Every change makes a new request first and lets go of the previous one after that,
    /// so that Awake never asks for less than it should, not even for a moment. Making a new
    /// request is also how one is renewed: Windows ends power requests when the user puts the
    /// computer to sleep, and on battery power after some time, so Awake asks again when the
    /// computer wakes up or its power source changes.</para>
    /// </remarks>
    internal static unsafe class PowerRequest
    {
        private static nint _request;
        private static PowerRequestTypes _types;

        /// <summary>
        /// Asks Windows for <paramref name="types"/> in place of what Awake asked for until now.
        /// </summary>
        /// <param name="types">What to ask for.</param>
        /// <param name="reason">Why, in the language of the user.</param>
        /// <returns>false when Windows did not accept the request. What Awake asked for until
        /// now then still stands.</returns>
        internal static bool Set(PowerRequestTypes types, string reason)
        {
            nint request = 0;

            if (types != PowerRequestTypes.None)
            {
                request = Create(types, reason);
                if (request == 0)
                {
                    return false;
                }
            }

            Release(_request, _types);

            _request = request;
            _types = types;

            Logger.LogInfo("Power request: " + Describe(types) + ".");
            return true;
        }

        internal static string Describe(PowerRequestTypes types)
        {
            return types switch
            {
                PowerRequestTypes.None => "none",
                PowerRequestTypes.SystemRequired => "system",
                _ => "system, display",
            };
        }

        private static nint Create(PowerRequestTypes types, string reason)
        {
            ReasonContext context = default;
            context.Version = Native.Constants.POWER_REQUEST_CONTEXT_VERSION;
            context.Flags = Native.Constants.POWER_REQUEST_CONTEXT_SIMPLE_STRING;

            nint request;
            int error = 0;

            fixed (char* text = reason)
            {
                context.SimpleReasonString = text;

                request = Bridge.PowerCreateRequest(&context);
                if (request == Native.Constants.INVALID_HANDLE_VALUE || request == 0)
                {
                    error = Marshal.GetLastSystemError();
                    request = 0;
                }
            }

            if (request == 0)
            {
                Logger.LogError("Could not create a power request. Error code: " + error);
                return 0;
            }

            // The system first: a request for the display counts together with one for the system.
            if (Bridge.PowerSetRequest(request, Native.Constants.PowerRequestSystemRequired) == 0 ||
                ((types & PowerRequestTypes.DisplayRequired) != 0 && Bridge.PowerSetRequest(request, Native.Constants.PowerRequestDisplayRequired) == 0))
            {
                error = Marshal.GetLastSystemError();
                _ = Bridge.CloseHandle(request);

                Logger.LogError("Could not set the power request. Error code: " + error);
                return 0;
            }

            return request;
        }

        private static void Release(nint request, PowerRequestTypes types)
        {
            if (request == 0)
            {
                return;
            }

            if ((types & PowerRequestTypes.DisplayRequired) != 0)
            {
                _ = Bridge.PowerClearRequest(request, Native.Constants.PowerRequestDisplayRequired);
            }

            _ = Bridge.PowerClearRequest(request, Native.Constants.PowerRequestSystemRequired);
            _ = Bridge.CloseHandle(request);
        }
    }
}
