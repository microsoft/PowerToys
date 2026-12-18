// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Common.UI;
using ManagedCommon;
using Microsoft.PowerToys.QuickAccess.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.UI.Dispatching;
using PowerToys.Interop;

namespace Microsoft.PowerToys.QuickAccess.Services;

internal sealed class QuickAccessCoordinator : IQuickAccessCoordinator, IDisposable
{
    private readonly Action _hideFlyout;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly QuickAccessLaunchContext _launchContext;
    private readonly SettingsUtils _settingsUtils = SettingsUtils.Default;
    private readonly object _generalSettingsLock = new();
    private readonly object _ipcLock = new();
    private TwoWayPipeMessageIPCManaged? _ipcManager;
    private bool _ipcUnavailableLogged;

    public QuickAccessCoordinator(QuickAccessLaunchContext launchContext, Action hideFlyout)
    {
        _hideFlyout = hideFlyout;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _launchContext = launchContext;
        InitializeIpc();
    }

    public bool IsRunnerElevated => false; // TODO: wire up real elevation state.

    public void HideFlyout()
    {
        _hideFlyout();
    }

    public void OpenSettings()
    {
        SettingsDeepLink.OpenSettings(SettingsDeepLink.SettingsWindow.Dashboard);
        _hideFlyout();
    }

    public void OpenGeneralSettingsForUpdates()
    {
        SettingsDeepLink.OpenSettings(SettingsDeepLink.SettingsWindow.Overview);
        _hideFlyout();
    }

    public Task<bool> ShowDocumentationAsync()
    {
        Logger.LogInfo("QuickAccessCoordinator.ShowDocumentationAsync is not yet connected.");
        return Task.FromResult(false);
    }

    public bool UpdateModuleEnabled(ModuleType moduleType, bool isEnabled)
        => TrySendIpcMessage($"{{\"module_status\": {{\"{ModuleHelper.GetModuleKey(moduleType)}\": {isEnabled.ToString().ToLowerInvariant()}}}}}", "module status update");

    public int SendMessage(string payload)
    {
        return TrySendIpcMessage(payload, "action message") ? 0 : -1;
    }

    public void ReportBug()
    {
        if (!TrySendIpcMessage("{\"bugreport\": 0 }", "bug report request"))
        {
            Logger.LogWarning("QuickAccessCoordinator: failed to dispatch bug report request; IPC unavailable.");
        }
    }

    public void OnModuleLaunched(ModuleType moduleType)
    {
        Logger.LogInfo($"QuickAccessLauncher invoked module {moduleType}.");
    }

    public void Dispose()
    {
        DisposeIpc();
    }

    private void InitializeIpc()
    {
        if (string.IsNullOrEmpty(_launchContext.RunnerPipeName) || string.IsNullOrEmpty(_launchContext.AppPipeName))
        {
            Logger.LogWarning("QuickAccessCoordinator: IPC pipe names not provided. Runner will not receive updates.");
            return;
        }

        try
        {
            _ipcManager = new TwoWayPipeMessageIPCManaged(_launchContext.AppPipeName, _launchContext.RunnerPipeName, OnIpcMessageReceived);
            _ipcManager.Start();
            _ipcUnavailableLogged = false;
        }
        catch (Exception ex)
        {
            Logger.LogError("QuickAccessCoordinator: failed to start IPC channel to runner.", ex);
            DisposeIpc();
        }
    }

    private void OnIpcMessageReceived(string message)
    {
        Logger.LogDebug($"QuickAccessCoordinator received IPC payload: {message}");
        try
        {
            if (JsonNode.Parse(message) is JsonObject response &&
                response["settings_applied"] is JsonValue applied && applied.TryGetValue<string>(out var requestId))
            {
                _dispatcherQueue.TryEnqueue(() =>
                {
                    var repository = SettingsRepository<GeneralSettings>.GetInstance(_settingsUtils);
                    if (repository.AcknowledgeGeneralSettingsMessage(requestId))
                    {
                        repository.ReloadSettingsAndNotify();
                    }
                });
            }
        }
        catch (JsonException ex)
        {
            Logger.LogError("QuickAccessCoordinator: invalid IPC response.", ex);
        }
    }

    public void SendSortOrderUpdate(GeneralSettings generalSettings)
    {
        var repository = SettingsRepository<GeneralSettings>.GetInstance(_settingsUtils);
        TrySendIpcMessage(repository.PrepareGeneralSettingsMessage($"{{\"quick_access_sort_order\": {(int)generalSettings.DashboardSortOrder}}}"), "sort order update");
    }

    private bool TrySendIpcMessage(string payload, string operationDescription)
    {
        lock (_ipcLock)
        {
            if (_ipcManager == null)
            {
                if (!_ipcUnavailableLogged)
                {
                    _ipcUnavailableLogged = true;
                    Logger.LogWarning($"QuickAccessCoordinator: unable to send {operationDescription} because IPC is not available.");
                }

                return false;
            }

            try
            {
                _ipcManager.Send(payload);
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogError($"QuickAccessCoordinator: failed to send {operationDescription}.", ex);
                return false;
            }
        }
    }

    private void DisposeIpc()
    {
        lock (_ipcLock)
        {
            if (_ipcManager == null)
            {
                return;
            }

            try
            {
                _ipcManager.End();
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"QuickAccessCoordinator: exception while shutting down IPC. {ex.Message}");
            }

            _ipcManager.Dispose();
            _ipcManager = null;
            _ipcUnavailableLogged = false;
        }
    }
}
