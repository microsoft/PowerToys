// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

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

    private bool _disposed;

    internal Task Discovery { get; }

    public ShellCommandsProvider(IRunHistoryService runHistoryService, ITelemetryService telemetryService)
        : this(runHistoryService, telemetryService, new SettingsManager(), RunShellCatalog.DetectAsync)
    {
    }

    internal ShellCommandsProvider(
        IRunHistoryService runHistoryService,
        ITelemetryService telemetryService,
        SettingsManager settingsManager,
        Func<CancellationToken, Task<RunShellCatalog>> discover)
    {
        _settingsManager = settingsManager;
        _historyService = runHistoryService;
        _telemetryService = telemetryService;

        Id = "com.microsoft.cmdpal.builtin.run";
        DisplayName = Resources.cmd_plugin_name;
        Icon = Icons.RunV2Icon;
        var settingsPage = new RunSettingsPage(settingsManager.Settings);
        Settings = settingsPage;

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

        Discovery = DiscoverAsync(settingsPage, discover, _stop.Token);
    }

    private async Task DiscoverAsync(RunSettingsPage page, Func<CancellationToken, Task<RunShellCatalog>> discover, CancellationToken token)
    {
        RunShellCatalog catalog;
        try
        {
            // Both the WinRT calls and the synchronous PATH and registry probes run off the caller's thread.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var discoveryToken = timeout.Token;
            catalog = await Task.Run(() => discover(discoveryToken), discoveryToken).WaitAsync(discoveryToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            // Even if a file probe stalls, keep the built-in choices and custom templates usable.
            catalog = RunShellCatalog.Initial;
        }

        lock (_lifetime)
        {
            if (_disposed)
            {
                return;
            }

            _settingsManager.UpdateCatalog(catalog);
            ApplySettings();
        }

        page.CompleteDiscovery();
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
