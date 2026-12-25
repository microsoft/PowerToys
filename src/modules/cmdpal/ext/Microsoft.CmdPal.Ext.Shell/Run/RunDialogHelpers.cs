// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using Microsoft.CmdPal.Common;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Shell;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Foundation.Collections;
using Windows.Win32.Foundation;

namespace Microsoft.CmdPal.Ext.Run;

internal static class RunDialogHelpers
{
#pragma warning disable SA1310 // Field names should not contain underscore
    internal const int E_WAITTIMEOUT = unchecked((int)0x80070102);
#pragma warning restore SA1310 // Field names should not contain underscore

    internal readonly record struct Resolution(ParseCommandlineResult? Parsed, bool? IsDirectory = null, bool IsFile = false, bool TimedOut = false)
    {
        internal int Result => TimedOut ? E_WAITTIMEOUT : Parsed?.Result ?? HRESULT.E_UNEXPECTED;
    }

    // Parsing and file system checks share one time budget. Keep the executable and
    // arguments if parsing succeeded but checking a slow path did not finish.
    internal static async Task<Resolution> ResolveCommandLineAsync(
        string text,
        IRunHistoryService history,
        bool forPathSuggestions = false,
        Func<string, bool>? directoryExists = null,
        CancellationToken cancellationToken = default)
    {
        // The Run page owns its deadline so a late resolution can still supply folder suggestions.
        using var timeout = forPathSuggestions ? null : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout?.CancelAfter(TimeSpan.FromMilliseconds(200));
        var token = timeout?.Token ?? cancellationToken;
        ParseCommandlineResult? parsed = null;
        try
        {
            var command = await Task.Run(() => history.ParseCommandline(text, string.Empty), token).WaitAsync(token).ConfigureAwait(false);
            parsed = command;
            if (!command.Success || command.IsUri)
            {
                return new Resolution(command);
            }

            return await Task.Run(
                () =>
                {
                    var isDirectory = (directoryExists ?? Directory.Exists)(command.FilePath);
                    var isFile = forPathSuggestions && !isDirectory && !token.IsCancellationRequested && File.Exists(command.FilePath);
                    return new Resolution(command, isDirectory, isFile);
                },
                token).WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Callers discard a superseded query without reporting a timeout.
            return default;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new Resolution(parsed, TimedOut: true);
        }
        catch (Exception)
        {
            // A shell can still run the original text if parsing fails.
            return new Resolution(parsed);
        }
    }

    public static ListItem? CreateListItemForCommandString(
        string query,
        IRunHistoryService nativeService,
        ITelemetryService? telemetryService,
        Action<string> addToHistory,
        RunSettings settings)
    {
        var itemTimer = new Stopwatch();
        itemTimer.Start();

        var searchText = RunHistory.ExpandCommandLine(query);
        if (string.IsNullOrEmpty(searchText) || string.IsNullOrWhiteSpace(searchText))
        {
            return null;
        }

        var resolved = ResolveCommandLineAsync(searchText, nativeService).GetAwaiter().GetResult();
        var parseTime = itemTimer.ElapsedMilliseconds;
        var parseResult = resolved.Parsed;
        if (parseResult is ParseCommandlineResult res && !res.Success)
        {
            CoreLogger.LogDebug($"ParseCommandline failed with HRESULT: 0x{res.Result:X}");
        }

        var li = CreateListItemForCommandResult(query, parseResult, settings, nativeService, telemetryService, resolved.IsDirectory, addToHistory);
        if (li is not null)
        {
            li.TextToSuggest = query;
        }

        itemTimer.Stop();

        telemetryService?.LogEvent("LoadHistoryItem", new PropertySet()
        {
                { "hasItem", li is not null },
                { "timedOut", resolved.TimedOut },
                { "totalMs", itemTimer.ElapsedMilliseconds },
                { "parseMs", parseTime },
                { "isUri", parseResult?.IsUri },
                { "parseResult", resolved.Result },
        });

        return li;
    }

    internal static ListItem? CreateListItemForCommandResult(
        string query,
        ParseCommandlineResult? result,
        RunSettings settings,
        IRunHistoryService historyService,
        ITelemetryService? telemetryService,
        bool? isDirectory = false,
        Action<string>? addToHistory = null)
    {
        if (result is { Success: false })
        {
            return null;
        }

        if (result is { IsUri: true } uri)
        {
            return new ListItem(new OpenUrlWithHistoryCommand(uri.FilePath, _ => addToHistory?.Invoke(query), telemetryService)) { Title = uri.FilePath };
        }

        return new RunCommandLineItem(query, result, settings, historyService, telemetryService, RunCommandSource.History, isDirectory, addToHistory)
        {
            Subtitle = result?.FilePath ?? query,
        };
    }
}
