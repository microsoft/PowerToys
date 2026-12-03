// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KeyboardManagerEditorUI.Interop;
using PowerScripts.Client;

namespace KeyboardManagerEditorUI.Helpers
{
    /// <summary>Discovers ordinary no-input scripts through the shared PowerScripts consumer contract.</summary>
    public static class PowerScriptsCatalog
    {
        private const string HostExeName = "PowerScripts.Host.exe";
        private static readonly object ClientGate = new();
        private static IReadOnlyList<PowerScriptInfo> _latestScripts = Array.Empty<PowerScriptInfo>();
        private static PowerScriptsClient? _client;
        private static bool _stopping;

        public static void Shutdown()
        {
            lock (ClientGate)
            {
                _stopping = true;
                _client?.Dispose();
                _client = null;
            }
        }

        private static PowerScriptsClient GetClient(string hostPath)
        {
            lock (ClientGate)
            {
                ObjectDisposedException.ThrowIf(_stopping, typeof(PowerScriptsCatalog));

                if (_client is not null && !string.Equals(_client.HostPath, hostPath, StringComparison.OrdinalIgnoreCase))
                {
                    _client.Dispose();
                    _client = null;
                }

                return _client ??= new PowerScriptsClient(PowerScriptConsumer.KeyboardManager, reuseHost: true, hostPath: hostPath);
            }
        }

        public static string? ResolveHostPath()
        {
            string? overridePath = Environment.GetEnvironmentVariable(PowerScriptsProtocol.HostPathEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath))
            {
                return overridePath;
            }

            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            if (string.Equals(directory.Name, "WinUI3Apps", StringComparison.OrdinalIgnoreCase) && directory.Parent is not null)
            {
                string sibling = Path.Combine(directory.Parent.FullName, "PowerScripts", HostExeName);
                if (File.Exists(sibling))
                {
                    return sibling;
                }
            }

            return PowerScriptsClient.ResolveHostPath();
        }

        public static async Task<PowerScriptsCatalogSnapshot> GetSystemScriptsAsync(CancellationToken cancellationToken = default)
        {
            string? hostPath = null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                hostPath = await Task.Run(ResolveHostPath, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
                if (hostPath is null)
                {
                    return new(null, Array.Empty<PowerScriptInfo>(), ResourceHelper.GetString("PowerScript_HostUnavailable"));
                }

                var client = GetClient(hostPath);
                var scripts = await client.ListAsync(timeout.Token).ConfigureAwait(false);
                IReadOnlyList<PowerScriptInfo> actions = scripts.Where(script => script.IsAction)
                    .Select(script => new PowerScriptInfo(script)).ToList().AsReadOnly();
                Volatile.Write(ref _latestScripts, actions);
                return new(hostPath, actions, null);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new(hostPath, Array.Empty<PowerScriptInfo>(), ResourceHelper.GetString("PowerScript_DiscoveryTimeout"));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new(hostPath, Array.Empty<PowerScriptInfo>(), ex.Message);
            }
        }

        internal static bool TryParseShortcut(ShortcutKeyMapping mapping, out string scriptId, out IReadOnlyDictionary<string, string?> parameters)
        {
            // Match the native hotkey launch options. A custom working directory also needs the
            // Run Program editor: the PowerScript editor would replace it with an empty one.
            if (mapping.OperationType == ShortcutOperationType.RunProgram &&
                mapping.Visibility == ShortcutKeyMapping.StartWindowType.Hidden &&
                mapping.Elevation == ShortcutKeyMapping.ElevationLevel.NonElevated &&
                mapping.IfRunningAction == ShortcutKeyMapping.ProgramAlreadyRunningAction.StartAnother &&
                string.IsNullOrEmpty(mapping.StartInDirectory) &&
                string.Equals(Path.GetFileName(mapping.ProgramPath), HostExeName, StringComparison.OrdinalIgnoreCase))
            {
                return PowerScriptInvocation.TryParseArguments(mapping.ProgramArgs, out scriptId, out parameters);
            }

            scriptId = string.Empty;
            parameters = ReadOnlyDictionary<string, string?>.Empty;
            return false;
        }

        /// <summary>Uses the last successful snapshot, avoiding a Host launch for each saved row.</summary>
        public static string GetScriptName(string id) =>
            Volatile.Read(ref _latestScripts).FirstOrDefault(script => string.Equals(script.Id, id, StringComparison.Ordinal))?.Name ?? id;
    }
}
