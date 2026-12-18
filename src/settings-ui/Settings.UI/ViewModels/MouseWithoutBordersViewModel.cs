// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::PowerToys.GPOWrapper;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.Library.Utilities;
using Microsoft.PowerToys.Settings.UI.Library.ViewModels.Commands;
using Microsoft.PowerToys.Settings.UI.SerializationContext;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using MouseWithoutBorders.Class;
using Windows.ApplicationModel.DataTransfer;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    public partial class MouseWithoutBordersViewModel : PageViewModelBase
    {
        protected override string ModuleName => MouseWithoutBordersSettings.ModuleName;

        // These should be in the same order as the ComboBoxItems in MouseWithoutBordersPage.xaml switch machine shortcut options
        private readonly int[] _switchBetweenMachineShortcutOptions =
        {
            112,
            49,
            0,
        };

        private readonly Lock _machineMatrixStringLock = new();

        private bool _disposed;

        private static readonly Lazy<Dictionary<SocketStatus, Brush>> StatusColors = new(() => new Dictionary<SocketStatus, Brush>()
        {
            { SocketStatus.NA, new SolidColorBrush(ColorHelper.FromArgb(0, 0x71, 0x71, 0x71)) },
            { SocketStatus.Resolving, new SolidColorBrush(Colors.Yellow) },
            { SocketStatus.Connecting, new SolidColorBrush(Colors.Orange) },
            { SocketStatus.Handshaking, new SolidColorBrush(Colors.Blue) },
            { SocketStatus.Error, new SolidColorBrush(Colors.Red) },
            { SocketStatus.ForceClosed, new SolidColorBrush(Colors.Purple) },
            { SocketStatus.InvalidKey, new SolidColorBrush(Colors.Brown) },
            { SocketStatus.Timeout, new SolidColorBrush(Colors.Pink) },
            { SocketStatus.SendError, new SolidColorBrush(Colors.Maroon) },
            { SocketStatus.Connected, new SolidColorBrush(Colors.Green) },
        });

        private string _servicePairingKey;
        private bool _connectFieldsVisible;
        private bool _isPairingPending;
        private bool _hasPairingError;
        private bool _isPairingKeyLoading;
        private bool _pairingKeyRefreshRequested;
        private int _pairingUiVersion;
        private bool _isServiceModeChanging;
        private bool _hasServiceModeError;

        public bool IsElevated { get => GeneralSettingsConfig.IsElevated; }

        public bool CanManagePairing => !_isPairingPending && !_isServiceModeChanging && !_hasServiceModeError && (!UseService || IsElevated);

        public bool PairingSetupRequired => UseService
            ? !PairingKeyCodec.IsEncryptedValue(Settings.Properties.SecurityKey.Value)
            : string.IsNullOrWhiteSpace(Settings.Properties.SecurityKey.Value) ||
                PairingKeyCodec.IsEncryptedValue(Settings.Properties.SecurityKey.Value) ||
                Settings.Properties.SecurityKey.Value == MouseWithoutBordersIpc.PairingConfiguredIndicator;

        public bool ShowPairingSetupRequired => PairingSetupRequired;

        public bool CanConnectPairing => CanManagePairing;

        public bool CanUninstallService { get => GeneralSettingsConfig.IsElevated && !UseService; }

        public ButtonClickCommand AddFirewallRuleEventHandler => new ButtonClickCommand(AddFirewallRule);

        public ButtonClickCommand UninstallServiceEventHandler => new ButtonClickCommand(UninstallService);

        public bool ShowOriginalUI
        {
            get
            {
                if (_useOriginalUserInterfaceGpoConfiguration == GpoRuleConfigured.Disabled)
                {
                    return false;
                }

                return Settings.Properties.ShowOriginalUI;
            }

            set
            {
                if (!_useOriginalUserInterfaceIsGPOConfigured && (Settings.Properties.ShowOriginalUI != value))
                {
                    Settings.Properties.ShowOriginalUI = value;
                    NotifyPropertyChanged(nameof(ShowOriginalUI));
                }
            }
        }

        public bool CardForOriginalUiSettingIsEnabled => _useOriginalUserInterfaceIsGPOConfigured == false;

        public bool ShowPolicyConfiguredInfoForOriginalUiSetting => IsEnabled && _useOriginalUserInterfaceIsGPOConfigured;

        public bool UseService
        {
            get
            {
                if (_allowServiceModeGpoConfiguration == GpoRuleConfigured.Disabled)
                {
                    return false;
                }

                return Settings.Properties.UseService;
            }

            set
            {
                if (_allowServiceModeIsGPOConfigured || _isServiceModeChanging)
                {
                    return;
                }

                if (Settings.Properties.UseService != value)
                {
                    _ = ChangeServiceModeAsync(value, SubmitShutdownRequestAsync, () => WaitForRestartAsync(value));
                }
            }
        }

        public bool UseServiceSettingIsEnabled => !_isServiceModeChanging && !_allowServiceModeIsGPOConfigured;

        public bool HasServiceModeError => _hasServiceModeError;

        public bool CanReconnect => IsEnabled && !_isServiceModeChanging && !_hasServiceModeError;

        private async Task ChangeServiceModeAsync(bool useService, Func<Task> shutdown, Func<Task> waitForRestart)
        {
            _isServiceModeChanging = true;
            _hasServiceModeError = false;
            ResetPairingUiState();
            NotifyUpdatedSettings();
            try
            {
                await shutdown();
                Settings.Properties.UseService = useService;
                NotifyPropertyChanged(nameof(UseService));
                await waitForRestart();
            }
            catch (Exception ex)
            {
                _hasServiceModeError = true;
                Logger.LogError($"Couldn't change Mouse Without Borders service mode: {ex}");
            }
            finally
            {
                _isServiceModeChanging = false;
                NotifyUpdatedSettings();
            }

            if (!_hasServiceModeError)
            {
                await LoadPairingKeyAsync();
            }
        }

        private async Task WaitForRestartAsync(bool useService)
        {
            using (await SettingsSyncRequests.Semaphore.EnterAsync())
            using (var syncHelper = await GetSettingsSyncHelperAsync())
            {
                var endpoint = syncHelper?.Endpoint ?? throw new InvalidOperationException("Restarted Mouse Without Borders is unavailable.");
                using var identity = WindowsIdentity.GetCurrent();
                var expectedSid = useService
                    ? new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)
                    : identity.User ?? throw new InvalidOperationException("Settings process has no user SID.");
                if (!NamedPipePeerVerification.TryVerifyServer(
                        syncHelper.Stream,
                        MouseWithoutBordersIpc.MouseWithoutBordersExecutableFileName,
                        expectedSid.Value,
                        Process.GetCurrentProcess().SessionId,
                        allowLocalSystem: false,
                        out var rejectionReason))
                {
                    throw new InvalidOperationException($"Restarted Mouse Without Borders has an unexpected identity: {rejectionReason}");
                }

                await endpoint.RequestMachineSocketStateAsync().WaitAsync(SettingsSyncRequests.Timeout);
            }
        }

        public bool ConnectFieldsVisible
        {
            get => _connectFieldsVisible;

            set
            {
                if (_connectFieldsVisible != value)
                {
                    _connectFieldsVisible = value;
                    OnPropertyChanged(nameof(ConnectFieldsVisible));
                }
            }
        }

        private SettingsUtils SettingsUtils { get; set; }

        private GeneralSettings GeneralSettingsConfig { get; set; }

        private GpoRuleConfigured _enabledGpoRuleConfiguration;
        private bool _enabledStateIsGPOConfigured;
        private bool _isEnabled;

        // Configuration policy variables
        private GpoRuleConfigured _clipboardSharingEnabledGpoConfiguration;
        private bool _clipboardSharingEnabledIsGPOConfigured;
        private GpoRuleConfigured _fileTransferEnabledGpoConfiguration;
        private bool _fileTransferEnabledIsGPOConfigured;
        private GpoRuleConfigured _useOriginalUserInterfaceGpoConfiguration;
        private bool _useOriginalUserInterfaceIsGPOConfigured;
        private GpoRuleConfigured _disallowBlockingScreensaverGpoConfiguration;
        private bool _disallowBlockingScreensaverIsGPOConfigured;
        private GpoRuleConfigured _allowServiceModeGpoConfiguration;
        private bool _allowServiceModeIsGPOConfigured;
        private GpoRuleConfigured _sameSubnetOnlyGpoConfiguration;
        private bool _sameSubnetOnlyIsGPOConfigured;
        private GpoRuleConfigured _validateRemoteIpGpoConfiguration;
        private bool _validateRemoteIpIsGPOConfigured;
        private GpoRuleConfigured _disableUserDefinedIpMappingRulesGpoConfiguration;
        private bool _disableUserDefinedIpMappingRulesIsGPOConfigured;
        private string _policyDefinedIpMappingRulesGPOData;
        private bool _policyDefinedIpMappingRulesIsGPOConfigured;

        public string MachineHostName
        {
            get
            {
                try
                {
                    return Dns.GetHostName();
                }
                catch
                {
                    return string.Empty;
                }
            }
        }

        public bool IsEnabledGpoConfigured
        {
            get => _enabledStateIsGPOConfigured;
        }

        private enum SocketStatus : int
        {
            NA = 0,
            Resolving = 1,
            Connecting = 2,
            Handshaking = 3,
            Error = 4,
            ForceClosed = 5,
            InvalidKey = 6,
            Timeout = 7,
            SendError = 8,
            Connected = 9,
        }

        private interface ISettingsSyncHelper
        {
            public struct MachineSocketState
            {
                public string Name;

                public SocketStatus Status;
            }

            // Shutdown can terminate the process before it replies.
            void Shutdown();

            // Await server completion before disposing the per-request RPC channel.
            Task Reconnect();

            Task<string> GenerateNewKey();

            Task<string> GetCurrentPairingKey();

            Task ConnectToMachine(string machineName, string securityKey);

            Task<MachineSocketState[]> RequestMachineSocketStateAsync();
        }

        private static CancellationTokenSource _cancellationTokenSource;

        private static Task _machinePollingThreadTask;

        // Tracks whether the machine-status polling loop should be running. Kept separate
        // from the task's completion state so a reload during an in-flight poll still
        // restarts cleanly. Written only on the UI thread; read by the polling loop via token.
        private static bool _machineStatusPollingActive;

        internal static class SettingsSyncRequests
        {
            internal static readonly AsyncSemaphore Semaphore = new(1);
            internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

            internal static async Task ExecuteAsync<TConnection>(
                Func<Task<TConnection>> connect,
                Func<TConnection, Task> command,
                TimeSpan timeout)
                where TConnection : IDisposable
            {
                using (await Semaphore.EnterAsync())
                {
                    using (var connection = await connect())
                    {
                        await command(connection).WaitAsync(timeout);
                    }
                }
            }
        }

        private sealed partial class SyncHelper : IDisposable
        {
            private readonly JsonRpcPipeClient _rpcClient;

            public SyncHelper(NamedPipeClientStream stream)
            {
                Stream = stream;
                _rpcClient = new JsonRpcPipeClient(Stream, leaveOpen: true);
                Endpoint = new SettingsSyncEndpoint(_rpcClient);
            }

            public NamedPipeClientStream Stream { get; }

            public ISettingsSyncHelper Endpoint { get; }

            public static async Task<SyncHelper> ConnectAsync(string pipeName, string expectedServerExecutableFileName, string expectedUserSid, int expectedSessionId)
            {
                var stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                try
                {
                    await stream.ConnectAsync(10000);
                    if (!NamedPipePeerVerification.TryVerifyServer(
                            stream,
                            expectedServerExecutableFileName,
                            expectedUserSid,
                            expectedSessionId,
                            allowLocalSystem: true,
                            out var rejectionReason))
                    {
                        throw new UnauthorizedAccessException($"Rejected SettingsSync server: {rejectionReason}");
                    }

                    return new SyncHelper(stream);
                }
                catch
                {
                    await stream.DisposeAsync();
                    throw;
                }
            }

            public Task ShutdownAsync()
            {
                // Await notification delivery, not a reply from the terminating process.
                return _rpcClient.NotifyAsync(nameof(ISettingsSyncHelper.Shutdown));
            }

            public void Dispose()
            {
                try
                {
                    _rpcClient.Dispose();
                }
                finally
                {
                    Stream.Dispose();
                }
            }

            private static ISettingsSyncHelper.MachineSocketState[] ParseMachineSocketStates(JsonElement result)
            {
                if (result.ValueKind == JsonValueKind.Null)
                {
                    return null;
                }

                if (result.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidDataException("Expected a JSON array result for RequestMachineSocketStateAsync.");
                }

                var count = result.GetArrayLength();
                if (count == 0)
                {
                    return Array.Empty<ISettingsSyncHelper.MachineSocketState>();
                }

                var states = new ISettingsSyncHelper.MachineSocketState[count];
                var index = 0;
                foreach (var item in result.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        throw new InvalidDataException("Expected a JSON object item for MachineSocketState.");
                    }

                    string name = null;
                    if (item.TryGetProperty("Name", out var nameElement))
                    {
                        if (nameElement.ValueKind == JsonValueKind.String)
                        {
                            name = nameElement.GetString();
                        }
                        else if (nameElement.ValueKind != JsonValueKind.Null)
                        {
                            throw new InvalidDataException("Expected a JSON string for MachineSocketState.Name.");
                        }
                    }

                    SocketStatus status = SocketStatus.NA;
                    if (item.TryGetProperty("Status", out var statusElement))
                    {
                        if (statusElement.ValueKind == JsonValueKind.Number && statusElement.TryGetInt32(out var statusValue))
                        {
                            status = (SocketStatus)statusValue;
                        }
                        else
                        {
                            throw new InvalidDataException("Expected a JSON integer for MachineSocketState.Status.");
                        }
                    }

                    states[index++] = new ISettingsSyncHelper.MachineSocketState
                    {
                        Name = name,
                        Status = status,
                    };
                }

                return states;
            }

            private sealed class SettingsSyncEndpoint : ISettingsSyncHelper
            {
                private readonly JsonRpcPipeClient _rpcClient;

                public SettingsSyncEndpoint(JsonRpcPipeClient rpcClient)
                {
                    _rpcClient = rpcClient;
                }

                public void Shutdown()
                {
                    _rpcClient.Notify(nameof(ISettingsSyncHelper.Shutdown));
                }

                public Task Reconnect()
                {
                    return _rpcClient.InvokeVoidAsync(nameof(ISettingsSyncHelper.Reconnect));
                }

                public Task<string> GenerateNewKey()
                {
                    return _rpcClient.InvokeStringAsync(nameof(ISettingsSyncHelper.GenerateNewKey));
                }

                public Task<string> GetCurrentPairingKey()
                {
                    return _rpcClient.InvokeStringAsync(nameof(ISettingsSyncHelper.GetCurrentPairingKey));
                }

                public Task ConnectToMachine(string machineName, string securityKey)
                {
                    return _rpcClient.InvokeVoidAsync(
                        nameof(ISettingsSyncHelper.ConnectToMachine),
                        new[] { machineName, securityKey });
                }

                public Task<ISettingsSyncHelper.MachineSocketState[]> RequestMachineSocketStateAsync()
                {
                    return _rpcClient.InvokeAsync(
                        nameof(ISettingsSyncHelper.RequestMachineSocketStateAsync),
                        ParseMachineSocketStates);
                }
            }
        }

        private static async Task<SyncHelper> ConnectSettingsSyncHelperAsync(string pipeName, string executableName)
        {
            var sessionId = Process.GetCurrentProcess().SessionId;
            using var currentIdentity = WindowsIdentity.GetCurrent();
            var currentUserSid = currentIdentity.User?.Value ?? throw new InvalidOperationException("Settings process has no user SID.");
            return await SyncHelper.ConnectAsync(pipeName, executableName, currentUserSid, sessionId);
        }

        private async Task<SyncHelper> GetSettingsSyncHelperAsync(bool requireConnection = false)
        {
            try
            {
                return await ConnectSettingsSyncHelperAsync(
                    MouseWithoutBordersIpc.GetSettingsSyncPipeName(Process.GetCurrentProcess().SessionId),
                    MouseWithoutBordersIpc.MouseWithoutBordersExecutableFileName);
            }
            catch (Exception ex)
            {
                if (IsEnabled)
                {
                    Logger.LogError($"Couldn't create SettingsSync: {ex}");
                }

                if (requireConnection)
                {
                    throw;
                }

                return null;
            }
        }

        public async Task SubmitShutdownRequestAsync()
        {
            using (await SettingsSyncRequests.Semaphore.EnterAsync())
            {
                using (var syncHelper = await GetSettingsSyncHelperAsync())
                {
                    var endpoint = syncHelper?.Endpoint ?? throw new InvalidOperationException("Mouse Without Borders shutdown endpoint is unavailable.");
                    await MouseWithoutBordersIpc.ShutdownAndWaitForServerExitAsync(
                        syncHelper.Stream,
                        endpoint.Shutdown,
                        TimeSpan.FromSeconds(10));
                }
            }
        }

        public Task SubmitReconnectRequestAsync()
        {
            if (_isServiceModeChanging)
            {
                return Task.CompletedTask;
            }

            return SettingsSyncRequests.ExecuteAsync(
                () => GetSettingsSyncHelperAsync(requireConnection: true),
                helper => _isServiceModeChanging ? Task.CompletedTask : helper.Endpoint.Reconnect(),
                SettingsSyncRequests.Timeout);
        }

        public async Task SubmitNewKeyRequestAsync()
        {
            if (!CanManagePairing)
            {
                return;
            }

            var useService = UseService;
            var pairingUiVersion = _pairingUiVersion;
            _isPairingPending = true;
            _hasPairingError = false;
            OnPropertyChanged(nameof(CanManagePairing));
            OnPropertyChanged(nameof(CanConnectPairing));
            OnPropertyChanged(nameof(HasPairingError));
            try
            {
                using (await SettingsSyncRequests.Semaphore.EnterAsync())
                using (var syncHelper = await GetSettingsSyncHelperAsync(requireConnection: true))
                {
                    var endpoint = syncHelper?.Endpoint ?? throw new InvalidOperationException("Pairing endpoint is unavailable.");
                    var generatedKey = await endpoint.GenerateNewKey().WaitAsync(SettingsSyncRequests.Timeout);
                    if (string.IsNullOrWhiteSpace(generatedKey) || PairingKeyCodec.IsEncryptedValue(generatedKey))
                    {
                        throw new InvalidOperationException("Pairing key was not returned.");
                    }

                    if (_disposed || pairingUiVersion != _pairingUiVersion || UseService != useService || (useService && !IsElevated))
                    {
                        return;
                    }

                    _servicePairingKey = useService ? generatedKey : null;
                    OnPropertyChanged(nameof(SecurityKey));
                }
            }
            catch (Exception ex)
            {
                if (pairingUiVersion == _pairingUiVersion)
                {
                    _hasPairingError = true;
                }

                Logger.LogError($"Couldn't update Mouse Without Borders pairing ({ex.GetType().Name}).");
            }
            finally
            {
                _isPairingPending = false;
                OnPropertyChanged(nameof(CanManagePairing));
                OnPropertyChanged(nameof(CanConnectPairing));
                OnPropertyChanged(nameof(HasPairingError));
            }
        }

        public bool HasPairingError => _hasPairingError;

        public async Task LoadPairingKeyAsync()
        {
            await LoadPairingKeyAsync(ReadCurrentPairingKeyAsync);
        }

        private async Task LoadPairingKeyAsync(Func<Task<string>> readPairingKey)
        {
            if (_isPairingKeyLoading)
            {
                _pairingKeyRefreshRequested = true;
                return;
            }

            _isPairingKeyLoading = true;
            try
            {
                do
                {
                    _pairingKeyRefreshRequested = false;
                    await LoadPairingKeyCoreAsync(readPairingKey);
                }
                while (_pairingKeyRefreshRequested);
            }
            finally
            {
                _isPairingKeyLoading = false;
            }
        }

        private async Task<string> ReadCurrentPairingKeyAsync()
        {
            using var syncHelper = await GetSettingsSyncHelperAsync();
            var endpoint = syncHelper?.Endpoint ?? throw new InvalidOperationException("Pairing endpoint is unavailable.");
            return await endpoint.GetCurrentPairingKey().WaitAsync(SettingsSyncRequests.Timeout);
        }

        private async Task LoadPairingKeyCoreAsync(Func<Task<string>> readPairingKey)
        {
            if (_disposed || _isServiceModeChanging || !IsEnabled || !UseService || !IsElevated || PairingSetupRequired)
            {
                return;
            }

            var useService = UseService;
            var pairingUiVersion = _pairingUiVersion;
            try
            {
                using (await SettingsSyncRequests.Semaphore.EnterAsync())
                {
                    if (pairingUiVersion != _pairingUiVersion)
                    {
                        return;
                    }

                    if (_disposed || _isServiceModeChanging || !IsEnabled || !UseService || !IsElevated || PairingSetupRequired)
                    {
                        return;
                    }

                    var key = await readPairingKey();
                    if (pairingUiVersion != _pairingUiVersion)
                    {
                        return;
                    }

                    if (_disposed || !IsEnabled || UseService != useService || !IsElevated)
                    {
                        return;
                    }

                    if (string.IsNullOrWhiteSpace(key) || PairingKeyCodec.IsEncryptedValue(key))
                    {
                        throw new InvalidOperationException("Pairing key was not returned.");
                    }

                    if (_servicePairingKey != key)
                    {
                        _servicePairingKey = key;
                        OnPropertyChanged(nameof(SecurityKey));
                    }

                    _hasPairingError = false;
                    OnPropertyChanged(nameof(HasPairingError));
                }
            }
            catch (Exception ex)
            {
                if (pairingUiVersion != _pairingUiVersion)
                {
                    return;
                }

                if (!_disposed && IsEnabled && UseService == useService && IsElevated)
                {
                    if (_servicePairingKey != null)
                    {
                        _servicePairingKey = null;
                        OnPropertyChanged(nameof(SecurityKey));
                    }

                    _hasPairingError = true;
                    OnPropertyChanged(nameof(HasPairingError));
                }

                Logger.LogError($"Couldn't load Mouse Without Borders pairing ({ex.GetType().Name}).");
            }
        }

        public async Task<bool> SubmitConnectionRequestAsync(string pcName, string securityKey)
        {
            if (!CanConnectPairing)
            {
                return false;
            }

            pcName = pcName?.Trim();
            securityKey = securityKey?.Trim();
            if (string.IsNullOrWhiteSpace(pcName) || string.IsNullOrWhiteSpace(securityKey) ||
                PairingKeyCodec.IsEncryptedValue(securityKey) ||
                securityKey == MouseWithoutBordersIpc.PairingConfiguredIndicator)
            {
                _hasPairingError = true;
                OnPropertyChanged(nameof(HasPairingError));
                return false;
            }

            var useService = UseService;
            var pairingUiVersion = _pairingUiVersion;
            _isPairingPending = true;
            _hasPairingError = false;
            OnPropertyChanged(nameof(CanManagePairing));
            OnPropertyChanged(nameof(CanConnectPairing));
            OnPropertyChanged(nameof(HasPairingError));
            try
            {
                using (await SettingsSyncRequests.Semaphore.EnterAsync())
                using (var syncHelper = await GetSettingsSyncHelperAsync(requireConnection: true))
                {
                    var endpoint = syncHelper?.Endpoint ?? throw new InvalidOperationException("Pairing endpoint is unavailable.");
                    await endpoint.ConnectToMachine(pcName, securityKey).WaitAsync(SettingsSyncRequests.Timeout);
                    if (_disposed || pairingUiVersion != _pairingUiVersion || UseService != useService || (useService && !IsElevated))
                    {
                        return false;
                    }

                    _servicePairingKey = useService ? securityKey : null;
                    OnPropertyChanged(nameof(SecurityKey));
                }

                return true;
            }
            catch (Exception ex)
            {
                if (pairingUiVersion == _pairingUiVersion)
                {
                    _hasPairingError = true;
                }

                Logger.LogError($"Couldn't update Mouse Without Borders pairing ({ex.GetType().Name}).");
                return false;
            }
            finally
            {
                _isPairingPending = false;
                OnPropertyChanged(nameof(CanManagePairing));
                OnPropertyChanged(nameof(CanConnectPairing));
                OnPropertyChanged(nameof(HasPairingError));
            }
        }

        private async Task<ISettingsSyncHelper.MachineSocketState[]> PollMachineSocketStateAsync()
        {
            using (await SettingsSyncRequests.Semaphore.EnterAsync())
            {
                if (_isServiceModeChanging)
                {
                    return null;
                }

                using (var syncHelper = await GetSettingsSyncHelperAsync())
                {
                    var task = syncHelper?.Endpoint?.RequestMachineSocketStateAsync();
                    if (task != null)
                    {
                        return await task.WaitAsync(SettingsSyncRequests.Timeout);
                    }
                    else
                    {
                        return null;
                    }
                }
            }
        }

        private MouseWithoutBordersSettings Settings { get; set; }

        private DispatcherQueue _uiDispatcherQueue;

        public MouseWithoutBordersViewModel(SettingsUtils settingsUtils, ISettingsRepository<GeneralSettings> settingsRepository, Func<string, int> ipcMSGCallBackFunc, DispatcherQueue uiDispatcherQueue)
        {
            SettingsUtils = settingsUtils;

            _uiDispatcherQueue = uiDispatcherQueue;

            // To obtain the general settings configurations of PowerToys Settings.
            ArgumentNullException.ThrowIfNull(settingsRepository);

            GeneralSettingsConfig = settingsRepository.SettingsConfig;

            InitializeEnabledValue();
            InitializePolicyValues();

            // MouseWithoutBorders settings may be changed by the logic in the utility as machines connect. We need to get a fresh version every time instead of using a repository.
            MouseWithoutBordersSettings moduleSettings;
            moduleSettings = SettingsUtils.GetSettingsOrDefault<MouseWithoutBordersSettings>("MouseWithoutBorders");

            LoadViewModelFromSettings(moduleSettings);

            // set the callback functions value to handle outgoing IPC message.
            SendConfigMSG = ipcMSGCallBackFunc;

            // Polling is (re)started by OnPageLoaded when the page is visible. Starting it
            // here too keeps the earlier constructor behavior for non-UI callers, but the
            // idempotent guard prevents a duplicate loop when OnPageLoaded follows.
            StartMachineStatusPolling();
        }

        /// <summary>
        /// Starts the machine-status polling loop if it is not already active.
        /// Idempotent and safe to call on every page load; a new loop is chained after the
        /// previous one so requests in flight are allowed to finish and never two loops run.
        /// </summary>
        internal void StartMachineStatusPolling()
        {
            if (_machineStatusPollingActive)
            {
                return;
            }

            _machineStatusPollingActive = true;
            _cancellationTokenSource?.Dispose();
            _cancellationTokenSource = new CancellationTokenSource();
            _machinePollingThreadTask = StartMachineStatusPollingThread(_machinePollingThreadTask, _cancellationTokenSource.Token);
        }

        /// <summary>
        /// Cancels the machine-status polling loop without disposing the ViewModel, so the
        /// page can be reused. The current in-flight request unwinds through its own timeout
        /// and cancellation, and the loop is not restarted until StartMachineStatusPolling.
        /// </summary>
        internal void StopMachineStatusPolling()
        {
            if (!_machineStatusPollingActive)
            {
                return;
            }

            _machineStatusPollingActive = false;
            _cancellationTokenSource?.Cancel();
        }

        private Task StartMachineStatusPollingThread(Task previousThreadTask, CancellationToken token)
        {
            return Task.Run(
                async () =>
                {
                    if (previousThreadTask != null)
                    {
                        try
                        {
                            await previousThreadTask;
                        }
                        catch (Exception)
                        {
                            // The previous loop may have faulted for reasons other than
                            // cancellation. Do not let that prevent this loop from starting.
                        }
                    }

                    while (!token.IsCancellationRequested)
                    {
                        Dictionary<string, ISettingsSyncHelper.MachineSocketState> states = null;
                        try
                        {
                            states = (await PollMachineSocketStateAsync())?.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
                        }
                        catch (Exception ex)
                        {
                            Logger.LogInfo($"Poll ISettingsSyncHelper.MachineSocketState error: {ex}");
                        }

                        if (states != null)
                        {
                            lock (_machineMatrixStringLock)
                            {
                                foreach (var machine in machineMatrixString)
                                {
                                    if (states.TryGetValue(machine.Item.Name, out var state))
                                    {
                                        _uiDispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
                                        {
                                            try
                                            {
                                                machine.Item.StatusBrush = StatusColors.Value[state.Status];
                                            }
                                            catch (Exception)
                                            {
                                            }
                                        });
                                    }
                                }
                            }
                        }

                        try
                        {
                            await Task.Delay(TimeSpan.FromSeconds(2), token);
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        {
                            break;
                        }
                    }
                },
                token);
        }

        private void InitializeEnabledValue()
        {
            _enabledGpoRuleConfiguration = GPOWrapper.GetConfiguredMouseWithoutBordersEnabledValue();
            if (_enabledGpoRuleConfiguration == GpoRuleConfigured.Disabled || _enabledGpoRuleConfiguration == GpoRuleConfigured.Enabled)
            {
                // Get the enabled state from GPO.
                _enabledStateIsGPOConfigured = true;
                _isEnabled = _enabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            }
            else
            {
                _isEnabled = GeneralSettingsConfig.Enabled.MouseWithoutBorders;
            }
        }

        private void InitializePolicyValues()
        {
            // Policies supporting only enabled state
            _disallowBlockingScreensaverGpoConfiguration = GPOWrapper.GetConfiguredMwbDisallowBlockingScreensaverValue();
            _disallowBlockingScreensaverIsGPOConfigured = _disallowBlockingScreensaverGpoConfiguration == GpoRuleConfigured.Enabled;
            _disableUserDefinedIpMappingRulesGpoConfiguration = GPOWrapper.GetConfiguredMwbDisableUserDefinedIpMappingRulesValue();
            _disableUserDefinedIpMappingRulesIsGPOConfigured = _disableUserDefinedIpMappingRulesGpoConfiguration == GpoRuleConfigured.Enabled;

            // Policies supporting only disabled state
            _allowServiceModeGpoConfiguration = GPOWrapper.GetConfiguredMwbAllowServiceModeValue();
            _allowServiceModeIsGPOConfigured = _allowServiceModeGpoConfiguration == GpoRuleConfigured.Disabled;
            _clipboardSharingEnabledGpoConfiguration = GPOWrapper.GetConfiguredMwbClipboardSharingEnabledValue();
            _clipboardSharingEnabledIsGPOConfigured = _clipboardSharingEnabledGpoConfiguration == GpoRuleConfigured.Disabled;
            _fileTransferEnabledGpoConfiguration = GPOWrapper.GetConfiguredMwbFileTransferEnabledValue();
            _fileTransferEnabledIsGPOConfigured = _fileTransferEnabledGpoConfiguration == GpoRuleConfigured.Disabled;
            _useOriginalUserInterfaceGpoConfiguration = GPOWrapper.GetConfiguredMwbUseOriginalUserInterfaceValue();
            _useOriginalUserInterfaceIsGPOConfigured = _useOriginalUserInterfaceGpoConfiguration == GpoRuleConfigured.Disabled;

            // Policies supporting enabled and disabled state
            _sameSubnetOnlyGpoConfiguration = GPOWrapper.GetConfiguredMwbSameSubnetOnlyValue();
            _sameSubnetOnlyIsGPOConfigured = _sameSubnetOnlyGpoConfiguration == GpoRuleConfigured.Enabled || _sameSubnetOnlyGpoConfiguration == GpoRuleConfigured.Disabled;
            _validateRemoteIpGpoConfiguration = GPOWrapper.GetConfiguredMwbValidateRemoteIpValue();
            _validateRemoteIpIsGPOConfigured = _validateRemoteIpGpoConfiguration == GpoRuleConfigured.Enabled || _validateRemoteIpGpoConfiguration == GpoRuleConfigured.Disabled;

            // Special policies
            _policyDefinedIpMappingRulesGPOData = GPOWrapper.GetConfiguredMwbPolicyDefinedIpMappingRules();
            _policyDefinedIpMappingRulesIsGPOConfigured = !string.IsNullOrWhiteSpace(_policyDefinedIpMappingRulesGPOData);
        }

        public override Dictionary<string, HotkeySettings[]> GetAllHotkeySettings()
        {
            var hotkeysDict = new Dictionary<string, HotkeySettings[]>
            {
                [ModuleName] = [
                    ToggleEasyMouseShortcut,
                    LockMachinesShortcut,
                    HotKeySwitch2AllPC,
                    ReconnectShortcut],
            };

            return hotkeysDict;
        }

        private void LoadViewModelFromSettings(MouseWithoutBordersSettings moduleSettings)
        {
            ArgumentNullException.ThrowIfNull(moduleSettings);

            Settings = moduleSettings;
            /* TODO: Error handling */
            _selectedSwitchBetweenMachineShortcutOptionsIndex = Array.IndexOf(_switchBetweenMachineShortcutOptions, moduleSettings.Properties.HotKeySwitchMachine.Value);
            _easyMouseOptionIndex = (EasyMouseOption)moduleSettings.Properties.EasyMouse.Value;

            LoadMachineMatrixString();
        }

        // Loads the machine matrix, taking into account changes to the machine pool.
        private void LoadMachineMatrixString()
        {
            List<string> loadMachineMatrixString = Settings.Properties.MachineMatrixString ?? new List<string>() { string.Empty, string.Empty, string.Empty, string.Empty };

            if (loadMachineMatrixString.Count < 4)
            {
                // Current logic of MWB assumes there are always 4 slots. Any other configuration means data corruption here.
                loadMachineMatrixString = new List<string>() { string.Empty, string.Empty, string.Empty, string.Empty };
            }

            bool editedTheMatrix = false; // keep track of changes to the matrix because of changes to the available machine pool.

            if (!string.IsNullOrEmpty(Settings.Properties.MachinePool?.Value))
            {
                List<string> availableMachines = new List<string>();

                // Format of this field is "NAME1:ID1,NAME2:ID2,..."
                // Load the available machines
                foreach (string availableMachineIdPair in Settings.Properties.MachinePool.Value.Split(","))
                {
                    string availableMachineName = availableMachineIdPair.Split(':')[0];
                    availableMachines.Add(availableMachineName);
                }

                editedTheMatrix = MouseWithoutBordersMachineMatrix.Reconcile(loadMachineMatrixString, availableMachines);
            }

            // Dragging while elevated crashes on WinUI3: https://github.com/microsoft/microsoft-ui-xaml/issues/7690
            machineMatrixString = new IndexedObservableCollection<DeviceViewModel>(loadMachineMatrixString.Select(name => new DeviceViewModel { Name = name, CanDragDrop = !IsElevated }));

            if (editedTheMatrix)
            {
                // Set the property directly to save the new matrix right away with the new available machines.
                ReplaceMachineMatrix(machineMatrixString);
            }
        }

        public bool CanBeEnabled
        {
            get => !_isServiceModeChanging && !_enabledStateIsGPOConfigured;
        }

        public bool CanToggleUseService
        {
            get
            {
                return !_isServiceModeChanging && IsEnabled && !(!IsElevated && !UseService);
            }
        }

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_enabledStateIsGPOConfigured)
                {
                    // If it's GPO configured, shouldn't be able to change this state.
                    return;
                }

                if (_isEnabled != value)
                {
                    _isEnabled = value;
                    GeneralSettingsConfig.Enabled.MouseWithoutBorders = value;
                    OnPropertyChanged(nameof(IsEnabled));
                    OnPropertyChanged(nameof(ShowInfobarRunAsAdminText));
                    OnPropertyChanged(nameof(ShowInfobarCannotDragDropAsAdmin));
                    OnPropertyChanged(nameof(ShowPolicyConfiguredInfoForBehaviorSettings));
                    OnPropertyChanged(nameof(ShowPolicyConfiguredInfoForName2IPSetting));
                    OnPropertyChanged(nameof(ShowPolicyConfiguredInfoForOriginalUiSetting));
                    OnPropertyChanged(nameof(Name2IpListPolicyIsConfigured));

                    Task.Run(async () =>
                    {
                        if (!value)
                        {
                            try
                            {
                                await SubmitShutdownRequestAsync();
                            }
                            catch (Exception ex)
                            {
                                Logger.LogError($"Failed to shutdown MWB via SettingsSync: {ex}");
                            }
                        }

                        _uiDispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
                        {
                            OutGoingGeneralSettings outgoing = new OutGoingGeneralSettings(GeneralSettingsConfig);
                            SendConfigMSG(outgoing.ToString());

                            NotifyPropertyChanged();

                            // Disable service mode if we're not elevated, because we cannot register service in that case
                            if (value == true && !IsElevated && UseService)
                            {
                                UseService = false;
                            }
                        });
                    });
                }
            }
        }

        public string SecurityKey => UseService
            ? IsElevated
                ? _servicePairingKey ?? string.Empty
                : PairingKeyCodec.IsEncryptedValue(Settings.Properties.SecurityKey.Value) ? MouseWithoutBordersIpc.PairingConfiguredIndicator : string.Empty
            : PairingSetupRequired ? string.Empty : Settings.Properties.SecurityKey.Value;

        public bool WrapMouse
        {
            get
            {
                return Settings.Properties.WrapMouse;
            }

            set
            {
                if (Settings.Properties.WrapMouse != value)
                {
                    Settings.Properties.WrapMouse = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool MatrixOneRow
        {
            get
            {
                return Settings.Properties.MatrixOneRow;
            }

            set
            {
                if (Settings.Properties.MatrixOneRow != value)
                {
                    Settings.Properties.MatrixOneRow = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool ShareClipboard
        {
            get
            {
                if (_clipboardSharingEnabledGpoConfiguration == GpoRuleConfigured.Disabled)
                {
                    return false;
                }

                return Settings.Properties.ShareClipboard;
            }

            set
            {
                if (!_clipboardSharingEnabledIsGPOConfigured && (Settings.Properties.ShareClipboard != value))
                {
                    Settings.Properties.ShareClipboard = value;
                    NotifyPropertyChanged();
                    OnPropertyChanged(nameof(TransferFile));
                    OnPropertyChanged(nameof(CardForTransferFileSettingIsEnabled));
                }
            }
        }

        public bool CardForShareClipboardSettingIsEnabled => _clipboardSharingEnabledIsGPOConfigured == false;

        public bool TransferFile
        {
            get
            {
                if (_fileTransferEnabledGpoConfiguration == GpoRuleConfigured.Disabled)
                {
                    return false;
                }

                return Settings.Properties.TransferFile && Settings.Properties.ShareClipboard;
            }

            set
            {
                // If ShareClipboard is disabled the file transfer does not work and the setting is disabled. => Don't save toggle state.
                // If FileTransferGpo is configured the file transfer does not work and the setting is disabled. => Don't save toggle state.
                if (!ShareClipboard || _fileTransferEnabledIsGPOConfigured)
                {
                    return;
                }

                if (Settings.Properties.TransferFile != value)
                {
                    Settings.Properties.TransferFile = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool CardForTransferFileSettingIsEnabled
        {
            get => ShareClipboard && !_fileTransferEnabledIsGPOConfigured;
        }

        public bool HideMouseAtScreenEdge
        {
            get
            {
                return Settings.Properties.HideMouseAtScreenEdge;
            }

            set
            {
                if (Settings.Properties.HideMouseAtScreenEdge != value)
                {
                    Settings.Properties.HideMouseAtScreenEdge = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool DrawMouseCursor
        {
            get
            {
                return Settings.Properties.DrawMouseCursor;
            }

            set
            {
                if (Settings.Properties.DrawMouseCursor != value)
                {
                    Settings.Properties.DrawMouseCursor = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool ValidateRemoteMachineIP
        {
            get
            {
                if (_validateRemoteIpGpoConfiguration == GpoRuleConfigured.Enabled)
                {
                    return true;
                }
                else if (_validateRemoteIpGpoConfiguration == GpoRuleConfigured.Disabled)
                {
                    return false;
                }

                return Settings.Properties.ValidateRemoteMachineIP;
            }

            set
            {
                if (!_validateRemoteIpIsGPOConfigured && (Settings.Properties.ValidateRemoteMachineIP != value))
                {
                    Settings.Properties.ValidateRemoteMachineIP = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool CardForValidateRemoteIpSettingIsEnabled => _validateRemoteIpIsGPOConfigured == false;

        public string Name2IP
        {
            // Due to https://github.com/microsoft/microsoft-ui-xaml/issues/1826, we must
            // add back \n chars on set and remove them on get for the widget
            // to make its behavior consistent with the old UI and MWB internal code.
            get
            {
                if (_disableUserDefinedIpMappingRulesGpoConfiguration == GpoRuleConfigured.Enabled)
                {
                    return string.Empty;
                }

                return Settings.Properties.Name2IP.Value.Replace("\r\n", "\r");
            }

            set
            {
                if (_disableUserDefinedIpMappingRulesIsGPOConfigured)
                {
                    return;
                }

                var newValue = value.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");

                if (Settings.Properties.Name2IP.Value != newValue)
                {
                    Settings.Properties.Name2IP.Value = newValue;
                    NotifyPropertyChanged();
                }
            }
        }

        private string _easyMouseIgnoredFullscreenAppsString;

        public string EasyMouseFullscreenSwitchBlockExcludedApps
        {
            // Convert the list of excluded apps retrieved from the settings
            // to a single string that can be displayed in the bound textbox
            get
            {
                if (_easyMouseIgnoredFullscreenAppsString == null)
                {
                    var excludedApps = Settings.Properties.EasyMouseFullscreenSwitchBlockExcludedApps.Value;
                    _easyMouseIgnoredFullscreenAppsString = excludedApps.Count == 0 ? string.Empty : string.Join('\r', excludedApps);
                }

                return _easyMouseIgnoredFullscreenAppsString;
            }

            set
            {
                if (EasyMouseFullscreenSwitchBlockExcludedApps == value)
                {
                    return;
                }

                _easyMouseIgnoredFullscreenAppsString = value;

                var ignoredAppsSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (value != string.Empty)
                {
                    ignoredAppsSet.UnionWith(value.Split('\r', StringSplitOptions.RemoveEmptyEntries));
                }

                Settings.Properties.EasyMouseFullscreenSwitchBlockExcludedApps.Value = ignoredAppsSet;
                NotifyPropertyChanged();
            }
        }

        public bool CardForName2IpSettingIsEnabled => _disableUserDefinedIpMappingRulesIsGPOConfigured == false;

        public bool ShowPolicyConfiguredInfoForName2IPSetting => _disableUserDefinedIpMappingRulesIsGPOConfigured && IsEnabled;

        public string Name2IpListPolicyData
        {
            // Due to https://github.com/microsoft/microsoft-ui-xaml/issues/1826, we must
            // add back \n chars on set and remove them on get for the widget
            // to make its behavior consistent with the old UI and MWB internal code.
            // get => GPOWrapper.GetConfiguredMwbPolicyDefinedIpMappingRules().Replace("\r\n", "\r");
            get => _policyDefinedIpMappingRulesGPOData.Replace("\r\n", "\r");
        }

        public bool Name2IpListPolicyIsConfigured => _policyDefinedIpMappingRulesIsGPOConfigured && IsEnabled;

        public bool SameSubnetOnly
        {
            get
            {
                if (_sameSubnetOnlyGpoConfiguration == GpoRuleConfigured.Enabled)
                {
                    return true;
                }
                else if (_sameSubnetOnlyGpoConfiguration == GpoRuleConfigured.Disabled)
                {
                    return false;
                }

                return Settings.Properties.SameSubnetOnly;
            }

            set
            {
                if (!_sameSubnetOnlyIsGPOConfigured && (Settings.Properties.SameSubnetOnly != value))
                {
                    Settings.Properties.SameSubnetOnly = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool CardForSameSubnetOnlySettingIsEnabled => _sameSubnetOnlyIsGPOConfigured == false;

        public bool BlockScreenSaverOnOtherMachines
        {
            get
            {
                if (_disallowBlockingScreensaverGpoConfiguration == GpoRuleConfigured.Enabled)
                {
                    return false;
                }

                return Settings.Properties.BlockScreenSaverOnOtherMachines;
            }

            set
            {
                if (_disallowBlockingScreensaverIsGPOConfigured)
                {
                    return;
                }

                if (Settings.Properties.BlockScreenSaverOnOtherMachines != value)
                {
                    Settings.Properties.BlockScreenSaverOnOtherMachines = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool CardForBlockScreensaverSettingIsEnabled => _disallowBlockingScreensaverIsGPOConfigured == false;

        // Should match EasyMouseOption enum from MouseWithoutBorders and the ComboBox in the MouseWithoutBordersView.cs
        private enum EasyMouseOption
        {
            Disable = 0,
            Enable = 1,
            Ctrl = 2,
            Shift = 3,
        }

        private EasyMouseOption _easyMouseOptionIndex;

        public int EasyMouseOptionIndex
        {
            get
            {
                return (int)_easyMouseOptionIndex;
            }

            set
            {
                if (value != (int)_easyMouseOptionIndex)
                {
                    _easyMouseOptionIndex = (EasyMouseOption)value;
                    Settings.Properties.EasyMouse.Value = value;
                    NotifyPropertyChanged(nameof(EasyMouseOptionIndex));
                }
            }
        }

        public bool EasyMouseEnabled => (EasyMouseOption)EasyMouseOptionIndex != EasyMouseOption.Disable;

        public bool IsEasyMouseBlockingOnFullscreenEnabled =>
            EasyMouseEnabled && DisableEasyMouseWhenForegroundWindowIsFullscreen;

        public bool DisableEasyMouseWhenForegroundWindowIsFullscreen
        {
            get
            {
                return Settings.Properties.DisableEasyMouseWhenForegroundWindowIsFullscreen;
            }

            set
            {
                if (Settings.Properties.DisableEasyMouseWhenForegroundWindowIsFullscreen == value)
                {
                    return;
                }

                Settings.Properties.DisableEasyMouseWhenForegroundWindowIsFullscreen = value;
                NotifyPropertyChanged();
            }
        }

        public HotkeySettings ToggleEasyMouseShortcut
        {
            get => Settings.Properties.ToggleEasyMouseShortcut;

            set
            {
                if (Settings.Properties.ToggleEasyMouseShortcut != value)
                {
                    Settings.Properties.ToggleEasyMouseShortcut = value ?? MouseWithoutBordersProperties.DefaultHotKeyToggleEasyMouse;
                    NotifyPropertyChanged();
                    NotifyModuleUpdatedSettings();
                }
            }
        }

        public HotkeySettings LockMachinesShortcut
        {
            get => Settings.Properties.LockMachineShortcut;

            set
            {
                if (Settings.Properties.LockMachineShortcut != value)
                {
                    Settings.Properties.LockMachineShortcut = value;
                    Settings.Properties.LockMachineShortcut = value ?? MouseWithoutBordersProperties.DefaultHotKeyLockMachine;
                    NotifyPropertyChanged();
                    NotifyModuleUpdatedSettings();
                }
            }
        }

        public HotkeySettings ReconnectShortcut
        {
            get => Settings.Properties.ReconnectShortcut;

            set
            {
                if (Settings.Properties.ReconnectShortcut != value)
                {
                    Settings.Properties.ReconnectShortcut = value;
                    Settings.Properties.ReconnectShortcut = value ?? MouseWithoutBordersProperties.DefaultHotKeyReconnect;
                    NotifyPropertyChanged();
                    NotifyModuleUpdatedSettings();
                }
            }
        }

        public HotkeySettings HotKeySwitch2AllPC
        {
            get => Settings.Properties.Switch2AllPCShortcut;

            set
            {
                if (Settings.Properties.Switch2AllPCShortcut != value)
                {
                    Settings.Properties.Switch2AllPCShortcut = value;
                    Settings.Properties.Switch2AllPCShortcut = value ?? MouseWithoutBordersProperties.DefaultHotKeySwitch2AllPC;
                    NotifyPropertyChanged();
                    NotifyModuleUpdatedSettings();
                }
            }
        }

        private int _selectedSwitchBetweenMachineShortcutOptionsIndex;

        public int SelectedSwitchBetweenMachineShortcutOptionsIndex
        {
            get
            {
                return _selectedSwitchBetweenMachineShortcutOptionsIndex;
            }

            set
            {
                if (_selectedSwitchBetweenMachineShortcutOptionsIndex != value)
                {
                    _selectedSwitchBetweenMachineShortcutOptionsIndex = value;
                    Settings.Properties.HotKeySwitchMachine.Value = _switchBetweenMachineShortcutOptions[value];
                    NotifyPropertyChanged();
                }
            }
        }

        public bool MoveMouseRelatively
        {
            get
            {
                return Settings.Properties.MoveMouseRelatively;
            }

            set
            {
                if (Settings.Properties.MoveMouseRelatively != value)
                {
                    Settings.Properties.MoveMouseRelatively = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool BlockMouseAtScreenCorners
        {
            get
            {
                return Settings.Properties.BlockMouseAtScreenCorners;
            }

            set
            {
                if (Settings.Properties.BlockMouseAtScreenCorners != value)
                {
                    Settings.Properties.BlockMouseAtScreenCorners = value;
                    NotifyPropertyChanged();
                }
            }
        }

        private IndexedObservableCollection<DeviceViewModel> machineMatrixString;

        public partial class DeviceViewModel : Observable
        {
            public string Name { get; set; }

            public bool CanDragDrop { get; set; }

            private Brush _statusBrush = StatusColors.Value[SocketStatus.NA];

            public Brush StatusBrush
            {
                get
                {
                    return _statusBrush;
                }

                set
                {
                    if (_statusBrush != value)
                    {
                        _statusBrush = value;
                        OnPropertyChanged(nameof(StatusBrush));
                    }
                }
            }
        }

        public IndexedObservableCollection<DeviceViewModel> MachineMatrixString
        {
            get
            {
                lock (_machineMatrixStringLock)
                {
                    return machineMatrixString;
                }
            }
        }

        private void ReplaceMachineMatrix(IndexedObservableCollection<DeviceViewModel> value)
        {
            lock (_machineMatrixStringLock)
            {
                machineMatrixString = value;
            }

            SaveMachineMatrix();
        }

        internal void SaveMachineMatrix()
        {
            List<DeviceViewModel> machines;
            lock (_machineMatrixStringLock)
            {
                machines = machineMatrixString.ToEnumerable().ToList();
            }

            MouseWithoutBordersMachineMatrixPersistence.Save(SettingsUtils, Settings, machines, static machine => machine.Name);
            OnPropertyChanged(nameof(MachineMatrixString));
        }

        public bool ShowClipboardAndNetworkStatusMessages
        {
            get
            {
                return Settings.Properties.ShowClipboardAndNetworkStatusMessages;
            }

            set
            {
                if (Settings.Properties.ShowClipboardAndNetworkStatusMessages != value)
                {
                    Settings.Properties.ShowClipboardAndNetworkStatusMessages = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool LoadUpdatedSettings()
        {
            try
            {
                var useService = UseService;
                var displayedKey = SecurityKey;
                LoadViewModelFromSettings(SettingsUtils.GetSettings<MouseWithoutBordersSettings>("MouseWithoutBorders"));
                if (UseService != useService || PairingSetupRequired || !IsEnabled)
                {
                    _servicePairingKey = null;
                }

                if (SecurityKey != displayedKey)
                {
                    OnPropertyChanged(nameof(SecurityKey));
                }

                return true;
            }
            catch (System.Exception ex)
            {
                Logger.LogError(ex.Message);
                return false;
            }
        }

        private void SendCustomAction(string actionName)
        {
            SendConfigMSG("{\"action\":{\"MouseWithoutBorders\":{\"action_name\":\"" + actionName + "\", \"value\":\"\"}}}");
        }

        public void AddFirewallRule()
        {
            SendCustomAction("add_firewall");
        }

        public void RefreshEnabledState()
        {
            InitializeEnabledValue();
            OnPropertyChanged(nameof(IsEnabled));
        }

        private void NotifyModuleUpdatedSettings()
        {
            SendConfigMSG(
                string.Format(
                CultureInfo.InvariantCulture,
                "{{ \"powertoys\": {{ \"{0}\": {1} }} }}",
                MouseWithoutBordersSettings.ModuleName,
                JsonSerializer.Serialize(Settings, SourceGenerationContextContext.Default.MouseWithoutBordersSettings)));
        }

        public void NotifyUpdatedSettings()
        {
            OnPropertyChanged(null); // Notify all properties might have changed.
        }

        public override void OnPageLoaded()
        {
            ResetPairingUiState();
            StartMachineStatusPolling();
            base.OnPageLoaded();
        }

        public void ResetPairingUiState()
        {
            _pairingUiVersion++;
            _servicePairingKey = null;
            _hasPairingError = false;
            ConnectFieldsVisible = false;
            OnPropertyChanged(nameof(CanManagePairing));
            OnPropertyChanged(nameof(HasPairingError));
            OnPropertyChanged(nameof(ConnectFieldsVisible));
            OnPropertyChanged(nameof(SecurityKey));
            OnPropertyChanged(nameof(PairingSetupRequired));
            OnPropertyChanged(nameof(ShowPairingSetupRequired));
            OnPropertyChanged(nameof(CanConnectPairing));
        }

        public void NotifyPropertyChanged([CallerMemberName] string propertyName = null)
        {
            OnPropertyChanged(propertyName);

            // Skip saving settings for UI properties
            if (propertyName == nameof(ShowInfobarCannotDragDropAsAdmin) ||
                propertyName == nameof(ShowInfobarRunAsAdminText))
            {
                return;
            }

            SettingsUtils.SaveSettings(Settings.ToJsonString(), MouseWithoutBordersSettings.ModuleName);

            if (propertyName == nameof(UseService))
            {
                NotifyModuleUpdatedSettings();
            }
        }

        private Func<string, int> SendConfigMSG { get; }

        public void CopyMachineNameToClipboard()
        {
            var data = new DataPackage();
            data.SetText(Dns.GetHostName());
            Clipboard.SetContent(data);
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    // Stop the polling loop (idempotent) and let the in-flight poll unwind
                    // before disposing its resources.
                    StopMachineStatusPolling();
                    _machineStatusPollingActive = false;
                    try
                    {
                        _machinePollingThreadTask?.Wait(TimeSpan.FromSeconds(1));
                    }
                    catch (AggregateException)
                    {
                        // Task was cancelled, which is expected
                    }

                    _cancellationTokenSource?.Dispose();
                    _cancellationTokenSource = null;
                    _machinePollingThreadTask = null;
                }

                _disposed = true;
            }

            base.Dispose(disposing);
        }

        internal void UninstallService()
        {
            SendCustomAction("uninstall_service");
        }

        public bool ShowPolicyConfiguredInfoForServiceSettings
        {
            get
            {
                return IsEnabled && _allowServiceModeIsGPOConfigured;
            }
        }

        public bool ShowPolicyConfiguredInfoForBehaviorSettings
        {
            get
            {
                return IsEnabled && (_disallowBlockingScreensaverIsGPOConfigured
                    || _clipboardSharingEnabledIsGPOConfigured || _fileTransferEnabledIsGPOConfigured
                    || _sameSubnetOnlyIsGPOConfigured || _validateRemoteIpIsGPOConfigured);
            }
        }

        public bool ShowInfobarCannotDragDropAsAdmin
        {
            get { return IsElevated && IsEnabled; }
        }

        public bool ShowInfobarRunAsAdminText
        {
            get { return !_isServiceModeChanging && !CanToggleUseService && IsEnabled && !ShowPolicyConfiguredInfoForServiceSettings; }
        }

        public bool ShowPairingRequiresAdministrator => IsEnabled && UseService && !IsElevated;
    }
}
