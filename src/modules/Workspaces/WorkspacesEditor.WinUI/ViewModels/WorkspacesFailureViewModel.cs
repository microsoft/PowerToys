// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Security.Principal;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PowerToys.ProtectedStorage;
using WorkspacesCsharpLibrary.Data;
using WorkspacesEditor.Helpers;
using WorkspacesEditor.Utils;

namespace WorkspacesEditor.ViewModels;

internal sealed class WorkspacesFailureViewModel(Func<XamlRoot> root, Func<bool> isActive, Action<string> reportFailureMessage = null)
{
    private readonly ProtectedStorageSetupClient _setup = new();
    private readonly AsyncOperationQueue _dialogs = new();

    internal async Task<bool> ExecuteAsync(Func<Task> operation, bool allowSetup, bool allowRetry)
    {
        bool cleanupPending = false;
        while (isActive())
        {
            try
            {
                await operation();
                if (cleanupPending)
                {
                    await ShowAsync("ProtectedStorageMaintenanceCleanup");
                }

                return true;
            }
            catch (Exception exception)
            {
                var storage = exception as ProtectedStorageException;
                string code = storage?.ErrorCode ?? "InvalidPayload";
                var presentation = WorkspacesFailurePresentation.For(code, allowSetup, allowRetry);
                bool setupFailure = code.StartsWith("Setup", StringComparison.Ordinal);
                bool knownBusy = code == "SetupBusy" && storage != null && storage.OperationId != Guid.Empty && storage.NativeCode is 1618 or 170;
                var choice = await ShowAsync(
                    presentation.MessageKey,
                    presentation.CanRetry ? setupFailure && !knownBusy ? "ProtectedStorageInspect" : "ProtectedStorageRetry" : null,
                    presentation.CanSetup ? code == "NotProvisioned" ? "ProtectedStorageSetUpOnly" : "ProtectedStorageSetup" : null);
                if (choice == ContentDialogResult.None || !isActive())
                {
                    return false;
                }

                try
                {
                    MaintenanceResult maintenance = null;
                    if (choice == ContentDialogResult.Primary && setupFailure)
                    {
                        maintenance = knownBusy ? await _setup.RetryFailedOperationAsync(storage.OperationId) : await _setup.InspectAsync();
                    }
                    else if (choice == ContentDialogResult.Secondary)
                    {
                        using var identity = WindowsIdentity.GetCurrent();
                        if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                        {
                            await ShowAsync("ProtectedStorageRunNormally");
                            return false;
                        }

                        // Administrator authorization is only requested by this explicit owner action.
                        if (code == "RecoveryRequired" &&
                            await ShowAsync("ProtectedStorageConfirmBootstrapRepair", "ProtectedStorageSetup") != ContentDialogResult.Primary)
                        {
                            return false;
                        }

                        maintenance = code == "RecoveryRequired" ? await _setup.RepairBootstrapWithAuthorizationAsync() : await _setup.EnsureReadyAsync();
                    }

                    if (maintenance != null)
                    {
                        maintenance.ThrowIfFailed();
                        if (maintenance.RequiresRestart)
                        {
                            await ShowAsync("ProtectedStorageRestart");
                            return false;
                        }

                        cleanupPending |= maintenance.CleanupPending;
                        Logger.LogInfo($"Workspaces maintenance completed: {maintenance.OperationId}, cleanup pending: {maintenance.CleanupPending}.");
                    }
                }
                catch (Exception maintenanceError)
                {
                    Logger.LogError("Workspaces protected storage maintenance failed", maintenanceError);
                    string formatted = WorkspacesFailurePresentation.FormatMaintenanceFailure(maintenanceError, Text);
                    reportFailureMessage?.Invoke(formatted);
                    await ShowMessageAsync(formatted);
                    return false;
                }
            }
        }

        return false;
    }

    private Task<ContentDialogResult> ShowAsync(string message, string primary = null, string secondary = null) =>
        ShowMessageAsync(Text(message), primary, secondary);

    private Task<ContentDialogResult> ShowMessageAsync(string messageText, string primary = null, string secondary = null) => _dialogs.RunAsync(async () =>
    {
        try
        {
            if (!isActive() || root() is not XamlRoot xamlRoot)
            {
                return ContentDialogResult.None;
            }

            return await new ContentDialog
            {
                XamlRoot = xamlRoot,
                Title = Text("ProtectedStorageTitle"),
                Content = new TextBlock { Text = messageText, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = primary == null ? string.Empty : Text(primary),
                SecondaryButtonText = secondary == null ? string.Empty : Text(secondary),
                CloseButtonText = Text("Cancel"),
                DefaultButton = ContentDialogButton.Close,
            }.ShowAsync();
        }
        catch (Exception exception)
        {
            // Closing the window or another ContentDialog can invalidate this presentation.
            // The view model retains its error banner and draft for a later retry.
            Logger.LogError("Could not show the Workspaces storage dialog", exception);
            return ContentDialogResult.None;
        }
    });

    private static string Text(string key) => ResourceLoaderInstance.ResourceLoader?.GetString(key) ?? key;
}
