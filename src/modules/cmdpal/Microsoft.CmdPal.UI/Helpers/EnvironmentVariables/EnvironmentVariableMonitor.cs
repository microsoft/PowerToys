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
    private Dictionary<string, string>? _previous;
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
        _worker = Task.Run(Refresh);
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

                        Refresh();
                    },
                    TaskScheduler.Default);
            }

            return _worker;
        }
    }

    private void Refresh()
    {
        try
        {
            var next = _read();
            if (!next.ContainsKey("SystemRoot") || !next.ContainsKey("USERPROFILE") || !next.ContainsKey("Path"))
            {
                Logger.LogWarning("Ignoring an incomplete environment snapshot.");
                return;
            }

            var pathChanged = false;
            if (_previous is not null)
            {
                foreach (var name in _previous.Keys.Union(next.Keys, StringComparer.OrdinalIgnoreCase).ToArray())
                {
                    var before = _previous.GetValueOrDefault(name);
                    var after = next.GetValueOrDefault(name);

                    // Respect process overrides, including the WinAppSDK variable cleared by Program.Main.
                    if (before == after ||
                        name.Equals("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", StringComparison.OrdinalIgnoreCase) ||
                        _get(name) != before)
                    {
                        continue;
                    }

                    try
                    {
                        _set(name, after);
                        pathChanged |= name.Equals("Path", StringComparison.OrdinalIgnoreCase);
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
            }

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
}
