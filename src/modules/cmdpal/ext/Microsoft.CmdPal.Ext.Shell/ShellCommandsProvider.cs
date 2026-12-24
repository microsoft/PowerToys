// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Common;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Run;
using Microsoft.CmdPal.Ext.Shell.Helpers;
using Microsoft.CmdPal.Ext.Shell.Properties;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.Ext.Shell;

public partial class ShellCommandsProvider : CommandProvider, IDisposable
{
    private readonly CommandItem _shellPageItem;

    private readonly SettingsManager _settingsManager;
    private readonly Lock _lifetime = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly RunListPage _runListPage;
    private readonly FallbackExecuteItem _fallbackItem;
    private readonly IRunHistoryService _historyService;
    private readonly ITelemetryService _telemetryService;
    private readonly Func<CancellationToken, Task<RunShellCatalog>> _discover;
    private readonly TimeSpan _discoveryTimeout;

    private bool _discoverySucceeded;
    private bool _disposed;

    internal Task Discovery { get; private set; } = Task.CompletedTask;

    public ShellCommandsProvider(IRunHistoryService runHistoryService, ITelemetryService telemetryService)
        : this(runHistoryService, telemetryService, new SettingsManager(), RunShellCatalog.DetectAsync)
    {
    }

    internal ShellCommandsProvider(
        IRunHistoryService runHistoryService,
        ITelemetryService telemetryService,
        SettingsManager settingsManager,
        Func<CancellationToken, Task<RunShellCatalog>> discover,
        TimeSpan? discoveryTimeout = null)
    {
        _discover = discover;
        _discoveryTimeout = discoveryTimeout ?? TimeSpan.FromSeconds(30);
        _settingsManager = settingsManager;
        _historyService = runHistoryService;
        _telemetryService = telemetryService;

        Id = "com.microsoft.cmdpal.builtin.run";
        DisplayName = Resources.cmd_plugin_name;
        Icon = Icons.RunV2Icon;
        Settings = new RunSettingsPage(settingsManager.Settings, _lifetime, EnsureDiscovery);

        _runListPage = new RunListPage(runHistoryService, telemetryService, true);

        _fallbackItem = new FallbackExecuteItem(_historyService, _telemetryService, _runListPage.AddToHistory);
        ApplySettings();
        _settingsManager.Settings.SettingsChanged += OnSettingsChanged;

        _shellPageItem = new CommandItem(_runListPage)
        {
            Icon = Icons.RunV2Icon,
            Title = Resources.shell_command_name,
            MoreCommands = [
                new CommandContextItem(Settings.SettingsPage),
            ],
        };

        EnsureDiscovery();
    }

    private void EnsureDiscovery()
    {
        lock (_lifetime)
        {
            // The task itself tracks an in-flight attempt, including faults and timeouts.
            if (!_disposed && !_discoverySucceeded && Discovery.IsCompleted)
            {
                Discovery = DiscoverAsync(_stop.Token);
            }
        }
    }

    private async Task DiscoverAsync(CancellationToken token)
    {
        try
        {
            // Bound the wait even if a synchronous file probe or WinRT call ignores cancellation.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(_discoveryTimeout);
            var discoveryToken = timeout.Token;
            var catalog = await Task.Run(() => _discover(discoveryToken), discoveryToken).WaitAsync(discoveryToken).ConfigureAwait(false);

            lock (_lifetime)
            {
                if (_disposed || discoveryToken.IsCancellationRequested)
                {
                    return;
                }

                _settingsManager.UpdateCatalog(catalog);
                ApplySettings();
                _discoverySucceeded = !catalog.IsPartial;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Disposed.
        }
        catch (Exception ex)
        {
            // Keep the last usable choices. Opening settings will start another attempt.
            CoreLogger.LogDebug($"Run discovery failed ({ex.GetType().Name}).");
        }
    }

    private void OnSettingsChanged(object sender, Settings args)
    {
        lock (_lifetime)
        {
            if (!_disposed)
            {
                ApplySettings();
            }
        }
    }

    private void ApplySettings()
    {
        var settings = _settingsManager.GetRunSettings();
        _runListPage.UpdateSettings(settings);
        _fallbackItem.UpdateSettings(settings);
    }

    public override ICommandItem[] TopLevelCommands() => [_shellPageItem];

    public override IFallbackCommandItem[]? FallbackCommands() => [_fallbackItem];

    public static bool SuppressFileFallbackIf(string query) => FallbackExecuteItem.SuppressFileFallbackIf(query);

    public override void Dispose()
    {
        GC.SuppressFinalize(this);
        lock (_lifetime)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _settingsManager.Settings.SettingsChanged -= OnSettingsChanged;
        }

        _stop.Cancel();
        _stop.Dispose();
        base.Dispose();
        _runListPage.Dispose();
        _fallbackItem.Dispose();
    }
}
