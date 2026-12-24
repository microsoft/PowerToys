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
    private readonly RunSettingsPage _settingsPage;
    private readonly Func<RunShellSelection, CancellationToken, RunShellCatalog>? _verifySelection;
    private readonly Func<CancellationToken, RunShellCatalog> _detectLocal;
    private readonly Func<CancellationToken, Task<RunShellCatalog>> _detectRegistered;
    private readonly TimeSpan _discoveryTimeout;

    private bool _disposed;

    internal Task Discovery { get; private set; } = Task.CompletedTask;

    public ShellCommandsProvider(IRunHistoryService runHistoryService, ITelemetryService telemetryService)
        : this(runHistoryService, telemetryService, new SettingsManager(), RunShellCatalog.DetectLocal, RunShellCatalog.DetectRegisteredAsync, verifySelection: RunShellCatalog.DetectLocal)
    {
    }

    internal ShellCommandsProvider(
        IRunHistoryService runHistoryService,
        ITelemetryService telemetryService,
        SettingsManager settingsManager,
        Func<CancellationToken, RunShellCatalog> detectLocal,
        Func<CancellationToken, Task<RunShellCatalog>> detectRegistered,
        TimeSpan? discoveryTimeout = null,
        Func<RunShellSelection, CancellationToken, RunShellCatalog>? verifySelection = null)
    {
        _verifySelection = verifySelection;
        _detectLocal = detectLocal;
        _detectRegistered = detectRegistered;
        _discoveryTimeout = discoveryTimeout ?? TimeSpan.FromSeconds(30);
        _settingsManager = settingsManager;
        _historyService = runHistoryService;
        _telemetryService = telemetryService;

        Id = "com.microsoft.cmdpal.builtin.run";
        DisplayName = Resources.cmd_plugin_name;
        Icon = Icons.RunV2Icon;
        _settingsPage = new RunSettingsPage(settingsManager.Settings, _lifetime, EnsureDiscovery);
        Settings = _settingsPage;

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
            if (_disposed || _settingsPage.State is RunDiscoveryState.Searching or RunDiscoveryState.Complete)
            {
                return;
            }

            _settingsPage.SetState(RunDiscoveryState.Searching);
            Discovery = DiscoverAsync(_stop.Token);
        }
    }

    private async Task DiscoverAsync(CancellationToken token)
    {
        var state = RunDiscoveryState.Failed;
        try
        {
            // Neither optional Windows registration nor a stalled file probe should block the other.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(_discoveryTimeout);
            var selection = _settingsManager.GetSelection();
            var local = ProbeAsync(ct => Task.FromResult(DetectLocal(selection, ct)), timeout.Token);
            var registered = ProbeAsync(_detectRegistered, timeout.Token);
            var first = await Task.WhenAny(local, registered).ConfigureAwait(false);
            var published = false;
            if ((!local.IsCompleted || !registered.IsCompleted) && await first.ConfigureAwait(false) is { } available)
            {
                PublishCatalog(available with { IsPartial = true }, token);
                published = true;
            }

            var localResult = await local.ConfigureAwait(false);
            var registeredResult = await registered.ConfigureAwait(false);
            if (localResult is not null && registeredResult is not null)
            {
                var combined = localResult.Merge(registeredResult);
                PublishCatalog(combined, token);
                state = combined.IsPartial ? RunDiscoveryState.Partial : RunDiscoveryState.Complete;
            }
            else if ((localResult ?? registeredResult) is { } partial)
            {
                if (!published)
                {
                    PublishCatalog(partial with { IsPartial = true }, token);
                }

                state = RunDiscoveryState.Partial;
            }

            if (timeout.IsCancellationRequested)
            {
                state = RunDiscoveryState.TimedOut;
            }
        }
        catch (Exception ex)
        {
            CoreLogger.LogDebug($"Run discovery failed ({ex.GetType().Name}).");
        }
        finally
        {
            lock (_lifetime)
            {
                if (!_disposed)
                {
                    _settingsPage.SetState(state);
                }
            }
        }
    }

    private RunShellCatalog DetectLocal(RunShellSelection selection, CancellationToken token)
    {
        if (_verifySelection is not null && (selection.Shell.Executable.Length == 0 ||
            (selection.Host.Kind != TerminalHost.System && selection.Host.Executable is null)))
        {
            try
            {
                var verified = _verifySelection(selection, token);
                PublishCatalog(verified with { IsPartial = true }, token);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                // A stale or unreadable cache should never prevent the full scan.
                CoreLogger.LogDebug($"Run selection check failed ({ex.GetType().Name}).");
            }
        }

        token.ThrowIfCancellationRequested();
        return _detectLocal(token);
    }

    private static async Task<RunShellCatalog?> ProbeAsync(Func<CancellationToken, Task<RunShellCatalog>> probe, CancellationToken token)
    {
        try
        {
            // Stop waiting even when the underlying API ignores cancellation.
            var result = await Task.Run(() => probe(token), token).WaitAsync(token).ConfigureAwait(false);
            return token.IsCancellationRequested ? null : result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            CoreLogger.LogDebug($"Run discovery probe failed ({ex.GetType().Name}).");
            return null;
        }
    }

    private void PublishCatalog(RunShellCatalog catalog, CancellationToken cancellationToken)
    {
        lock (_lifetime)
        {
            if (!_disposed && !cancellationToken.IsCancellationRequested)
            {
                _settingsManager.UpdateCatalog(catalog);
                ApplySettings();
            }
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
