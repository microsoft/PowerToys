// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using PowerToys.ProtectedStorage;

namespace WorkspacesCsharpLibrary.Data;

public sealed record WorkspacesFailurePresentation(string MessageKey, string RetryKind, bool CanSetup, bool CanRetry)
{
    public static WorkspacesFailurePresentation For(string code, bool allowSetup, bool allowRetry)
    {
        string message = code switch
        {
            "NotProvisioned" => "ProtectedStorageNotProvisioned",
            "ServiceUnavailable" => "ProtectedStorageServiceUnavailable",
            "LaunchFailed" => "ProtectedStorageLaunchFailed",
            "LaunchBusy" => "ProtectedStorageLaunchBusy",
            "CaptureFailed" => "ProtectedStorageCaptureFailed",
            "ConnectionClosed" => "ProtectedStorageConnectionClosed",
            "Timeout" => "ProtectedStorageTimedOut",
            "Unauthorized" or "TargetDenied" => "ProtectedStorageAccessDenied",
            "RevisionConflict" => "ProtectedStorageConflict",
            "OutcomeUnknown" => "ProtectedStorageUnknown",
            "CleanupPending" => "ProtectedStorageCleanupPending",
            "OwnerContextRequired" => "ProtectedStorageRunNormally",
            "IncompatibleVersion" => "ProtectedStorageIncompatible",
            "SetupRestartRequired" => "ProtectedStorageRestart",
            "SetupOutcomeUnknown" => "ProtectedStorageSetupUnknown",
            "InvalidPayload" => "ProtectedStorageInvalid",
            _ => "ProtectedStorageUnavailable",
        };
        string retry = code switch
        {
            "OutcomeUnknown" or "SetupOutcomeUnknown" => "InspectUnknownOutcome",
            "SetupRestartRequired" => "RetryAfterRestart",
            "IncompatibleVersion" => "RetryAfterUpdate",
            "ServiceUnavailable" => "RetryAfterServiceRecovery",
            "Unauthorized" or "TargetDenied" => "RetryAfterComponentRecovery",
            "NotProvisioned" or "OwnerContextRequired" or "SetupAuthorizationRequired" => "RetryAfterAuthorization",
            "InvalidPayload" or "SetupFailed" => "RetryAfterInputFix",
            "RevisionConflict" => "RetryAfterReload",
            _ => "RetryNow",
        };
        return new(
            message,
            retry,
            allowSetup && code is "NotProvisioned" or "AuthorizationRequired" or "RecoveryRequired" or "SetupAuthorizationRequired",
            allowRetry && retry is not ("RetryAfterRestart" or "RetryAfterUpdate" or "RetryAfterAuthorization" or "RetryAfterServiceRecovery" or "RetryAfterComponentRecovery" or "RetryAfterReload"));
    }

    public static string MaintenanceFailureMessageKey(Exception exception) => exception switch
    {
        ProtectedStorageException { ErrorCode: "OwnerContextRequired" } => "ProtectedStorageRunNormally",
        ProtectedStorageException { ErrorCode: "IncompatibleVersion", Detail.Length: > 0 } => "ProtectedStorageVersionRequiredFormat",
        ProtectedStorageException { ErrorCode: "IncompatibleVersion" } => "ProtectedStorageVersionRequired",
        ProtectedStorageException { ErrorCode: "SetupAuthorizationRequired" } => "ProtectedStorageSetupAuthorizationRequired",
        ProtectedStorageException { ErrorCode: "SetupFailed" } => "ProtectedStorageSetupFailed",
        _ => "ProtectedStorageSetupUnknown",
    };

    public static string FormatMaintenanceFailure(Exception exception, Func<string, string> lookup)
    {
        string key = MaintenanceFailureMessageKey(exception);
        string template = lookup(key);
        if (key == "ProtectedStorageVersionRequiredFormat" &&
            exception is ProtectedStorageException { Detail.Length: > 0 } storage)
        {
            return string.Format(System.Globalization.CultureInfo.CurrentCulture, template, storage.Detail);
        }

        return template;
    }
}
