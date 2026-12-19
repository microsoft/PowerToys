// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Peek.UI.Helpers
{
    /// <summary>
    /// Tracks the invoking window handle across initialization so a delayed initial
    /// preview resize targets the launch monitor instead of the previously closed one.
    /// </summary>
    internal sealed class LaunchMonitorTarget
    {
        private nint _pendingLaunchWindowHandle;

        public void BeginInitialization(nint launchWindowHandle)
        {
            _pendingLaunchWindowHandle = launchWindowHandle;
        }

        public void Clear()
        {
            _pendingLaunchWindowHandle = 0;
        }

        public nint ResolveForSizeUpdate(
            bool isPinned, nint fallbackWindowHandle, Func<nint, bool> isValidWindow)
        {
            var pending = _pendingLaunchWindowHandle;
            _pendingLaunchWindowHandle = 0;

            if (!isPinned && pending != 0 && isValidWindow(pending))
            {
                return pending;
            }

            return fallbackWindowHandle;
        }
    }
}
