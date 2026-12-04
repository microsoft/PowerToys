// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;
using System.Threading;
using global::PowerToys.GPOWrapper;
using ManagedCommon;

namespace KeyboardManagerEditorUI.Helpers
{
    /// <summary>
    /// Pure, unit-testable helpers for Keyboard Manager editor startup and lifecycle coordination.
    /// </summary>
    internal static class EditorLifecycleHelper
    {
        internal static bool IsDisabledByGpo(Func<GpoRuleConfigured> getConfiguredValue)
        {
            ArgumentNullException.ThrowIfNull(getConfiguredValue);
            return getConfiguredValue() == GpoRuleConfigured.Disabled;
        }

        internal static bool TryParseLaunchArguments(string[]? args, out int parentPid, out string? shutdownEventName)
        {
            parentPid = -1;
            shutdownEventName = null;

            if (args is null ||
                args.Length == 0 ||
                !int.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out int parsedPid) ||
                parsedPid <= 0)
            {
                return false;
            }

            parentPid = parsedPid;

            if (args.Length > 1 && IsValidShutdownEventName(args[1]))
            {
                shutdownEventName = args[1];
            }

            return true;
        }

        internal static bool IsValidShutdownEventName(string? candidate)
        {
            if (string.IsNullOrEmpty(candidate) ||
                !candidate.StartsWith(EditorConstants.ShutdownEventPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            ReadOnlySpan<char> guidSuffix = candidate.AsSpan(EditorConstants.ShutdownEventPrefix.Length);
            return Guid.TryParseExact(guidSuffix, "B", out _);
        }

        internal static EventWaitHandle? TryOpenShutdownEvent(string? shutdownEventName)
        {
            if (!IsValidShutdownEventName(shutdownEventName))
            {
                return null;
            }

            try
            {
                return EventWaitHandle.TryOpenExisting(shutdownEventName!, out EventWaitHandle? handle)
                    ? handle
                    : null;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
            {
                Logger.LogWarning($"Unable to open Keyboard Manager editor shutdown event: {ex.Message}");
                return null;
            }
        }
    }
}
