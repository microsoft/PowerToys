// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Messaging;
using ManagedCommon;
using Microsoft.CmdPal.Common.Messages;

namespace Microsoft.CmdPal.UI.Helpers;

internal sealed class EnvironmentVariableMonitor
{
    private readonly Lock _gate = new();
    private readonly Func<Dictionary<string, string>> _read;
    private readonly Func<string, string?> _get;
    private readonly Action<string, string?> _set;
    private readonly IMessenger _messenger;
    private readonly HashSet<string> _processOverrides = new(StringComparer.OrdinalIgnoreCase)
    {
        // Program.Main deliberately clears the WinAppSDK override.
        "MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY",
    };

    private Dictionary<string, string>? _previous;
    private string? _startupPath;
    private Task _worker;
    private bool _queued;

    public EnvironmentVariableMonitor()
        : this(SelectReader(), Environment.GetEnvironmentVariable, Environment.SetEnvironmentVariable, WeakReferenceMessenger.Default)
    {
    }

    internal EnvironmentVariableMonitor(
        Func<Dictionary<string, string>> read,
        Func<string, string?> get,
        Action<string, string?> set,
        IMessenger messenger)
    {
        _read = read;
        _get = get;
        _set = set;
        _messenger = messenger;

        // Capture the baseline before the first notification so deletions can be distinguished
        // from variables that only exist in this process. Keep registry IO off the UI thread.
        _startupPath = get("Path");
        _worker = Task.Run(() => Refresh(isStartup: true));
    }

    internal static Func<Dictionary<string, string>> SelectReader() =>
        AppContext.TryGetSwitch("Microsoft.CmdPal.UseCreateEnvironmentBlock", out var enabled) && enabled
            ? NativeEnvironmentBlock.Read
            : RegistryEnvironment.Read;

    public Task OnSettingChangeAsync(nint lParam)
    {
        // The sender owns this pointer only for the duration of WM_SETTINGCHANGE.
        if (!string.Equals(Marshal.PtrToStringUni(lParam), "Environment", StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        lock (_gate)
        {
            // Coalesce broadcasts, but always read again if one arrives during a refresh.
            if (!_queued)
            {
                _queued = true;
                _worker = _worker.ContinueWith(
                    _ =>
                    {
                        lock (_gate)
                        {
                            _queued = false;
                        }

                        Refresh(isStartup: false);
                    },
                    TaskScheduler.Default);
            }

            return _worker;
        }
    }

    private void Refresh(bool isStartup)
    {
        try
        {
            var next = _read();
            if (!next.ContainsKey("SystemRoot") || !next.ContainsKey("USERPROFILE") || !next.ContainsKey("Path"))
            {
                Logger.LogWarning("Ignoring an incomplete environment snapshot.");
                return;
            }

            if (isStartup)
            {
                _previous = next;
                lock (_gate)
                {
                    if (!_queued)
                    {
                        _startupPath = null;
                    }
                }

                return;
            }

            var pathChanged = ApplyChanges(next);
            _startupPath = null;
            _previous = next;
            if (pathChanged)
            {
                _messenger.Send<PathEnvironmentVariableChangedMessage>();
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to refresh the Command Palette environment", ex);
        }
    }

    private bool ApplyChanges(Dictionary<string, string> next)
    {
        var pathChanged = false;
        var previous = _previous ?? next;

        // A failed startup read or one racing a broadcast can miss the old PATH.
        // Without a reliable baseline, only accept additions that preserve the inherited search order.
        var recoverPath = _startupPath is not null && previous["Path"] != _startupPath && IsPathExtension(_startupPath, next["Path"]);

        foreach (var name in previous.Keys.Union(next.Keys, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            var isPath = name.Equals("Path", StringComparison.OrdinalIgnoreCase);
            var before = isPath && recoverPath ? _startupPath : previous.GetValueOrDefault(name);
            var after = next.GetValueOrDefault(name);

            if (before == after || _processOverrides.Contains(name))
            {
                continue;
            }

            if (_get(name) != before)
            {
                // A future registry value may happen to match this process-only override.
                _processOverrides.Add(name);
                continue;
            }

            try
            {
                _set(name, after);
                pathChanged |= isPath;
            }
            catch (Exception ex)
            {
                // Only advance the baseline for successful writes. Retry this one on the next broadcast.
                if (before is null)
                {
                    next.Remove(name);
                }
                else
                {
                    next[name] = before;
                }

                Logger.LogError("Failed to update a process environment variable", ex);
            }
        }

        return pathChanged;
    }

    private static bool IsPathExtension(string inherited, string updated)
    {
        var original = inherited.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var entries = updated.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        if (original.Length == 0 || entries.Length <= original.Length)
        {
            return false;
        }

        // Machine PATH additions can appear between existing machine and user entries.
        var matched = 0;
        foreach (var entry in entries)
        {
            if (entry.Equals(original[matched], StringComparison.OrdinalIgnoreCase))
            {
                matched++;
                if (matched == original.Length)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
