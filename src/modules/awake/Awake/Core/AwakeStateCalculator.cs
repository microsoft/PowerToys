// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Awake.Core.Native.Kernel32;

namespace Awake.Core;

internal static class AwakeStateCalculator
{
    internal static ExecutionState ComputeAwakeState(bool keepDisplayOn,     bool isScreenLocked, bool allowDisplayOffWhileLocked = true)
    {
            return keepDisplayOn && !(isScreenLocked && allowDisplayOffWhileLocked)
            ? ExecutionState.ES_SYSTEM_REQUIRED | ExecutionState.ES_DISPLAY_REQUIRED | ExecutionState.ES_CONTINUOUS
            : ExecutionState.ES_SYSTEM_REQUIRED | ExecutionState.ES_CONTINUOUS;
    }
}
