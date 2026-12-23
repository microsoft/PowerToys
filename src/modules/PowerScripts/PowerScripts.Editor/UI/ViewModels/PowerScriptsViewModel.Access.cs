// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using PowerScripts.Client;

namespace PowerScripts.UI.ViewModels
{
    public partial class PowerScriptsViewModel
    {
        private static readonly JsonSerializerOptions AccessJsonOptions = new() { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        private SandboxAccessSettings _mxcAccess = new();

        public bool IsWindowInteractionRestrictionEnabled => !_mxcAccess.Desktop.AllowWindowInteraction;

        public bool IsInputSimulationRestrictionEnabled => !_mxcAccess.Desktop.AllowInputSimulation;

        public bool IsNotificationRestrictionEnabled => !_mxcAccess.Desktop.AllowNotifications;

        public bool IsDialogRestrictionEnabled => !_mxcAccess.Desktop.AllowDialogs;

        public bool IsApplicationLaunchRestrictionEnabled => !_mxcAccess.Desktop.AllowApplicationLaunch;

        public bool IsRegistryAccessRestrictionEnabled => !_mxcAccess.Desktop.AllowRegistryAccess;

        public SandboxAccessSettings GetAdvancedAccess() => _mxcAccess.Clone();

        public static SandboxAccessSettings WithDesktopRestriction(SandboxAccessSettings current, string policy, bool enabled)
        {
            var proposed = current.Clone();
            switch (policy)
            {
                case "windows":
                    proposed.Desktop.AllowWindowInteraction = !enabled;
                    break;
                case "input":
                    proposed.Desktop.AllowInputSimulation = !enabled;
                    break;
                case "notifications":
                    proposed.Desktop.AllowNotifications = !enabled;
                    break;
                case "dialogs":
                    proposed.Desktop.AllowDialogs = !enabled;
                    break;
                case "applications":
                    proposed.Desktop.AllowApplicationLaunch = !enabled;
                    break;
                case "registry":
                    proposed.Desktop.AllowRegistryAccess = !enabled;
                    break;
                default:
                    throw new ArgumentException("Unknown desktop restriction.", nameof(policy));
            }

            return proposed;
        }

        public bool IsDesktopRestrictionEnabled(string policy) => policy switch
        {
            "windows" => IsWindowInteractionRestrictionEnabled,
            "input" => IsInputSimulationRestrictionEnabled,
            "notifications" => IsNotificationRestrictionEnabled,
            "dialogs" => IsDialogRestrictionEnabled,
            "applications" => IsApplicationLaunchRestrictionEnabled,
            "registry" => IsRegistryAccessRestrictionEnabled,
            _ => throw new ArgumentException("Unknown desktop restriction.", nameof(policy)),
        };

        public bool RequiresAdvancedAccessConfirmation(SandboxAccessSettings proposed)
            => RequiresAdvancedAccessConfirmation(proposed, _mxcAccess);

        public static bool RequiresAdvancedAccessConfirmation(SandboxAccessSettings proposed, SandboxAccessSettings current)
        {
            bool Added(IEnumerable<string> next, IEnumerable<string> previous) =>
                next.Except(previous, StringComparer.OrdinalIgnoreCase).Any();
            bool Removed(IEnumerable<string> next, IEnumerable<string> previous) => Added(previous, next);
            return (proposed.Desktop.AllowWindowInteraction && !current.Desktop.AllowWindowInteraction) ||
                (proposed.Desktop.AllowInputSimulation && !current.Desktop.AllowInputSimulation) ||
                (proposed.Desktop.AllowNotifications && !current.Desktop.AllowNotifications) ||
                (proposed.Desktop.AllowDialogs && !current.Desktop.AllowDialogs) ||
                (proposed.Desktop.AllowApplicationLaunch && !current.Desktop.AllowApplicationLaunch) ||
                (proposed.Desktop.AllowRegistryAccess && !current.Desktop.AllowRegistryAccess) ||
                Added(proposed.Filesystem.ReadOnlyPaths, current.Filesystem.ReadOnlyPaths) ||
                Added(proposed.Filesystem.ReadWritePaths, current.Filesystem.ReadWritePaths) ||
                Removed(proposed.Filesystem.BlockedPaths, current.Filesystem.BlockedPaths) ||
                Removed(proposed.Filesystem.WriteBlockedPaths, current.Filesystem.WriteBlockedPaths) ||
                Added(proposed.Desktop.AllowedApplications, current.Desktop.AllowedApplications) ||
                Added(proposed.Desktop.AllowedFilePaths, current.Desktop.AllowedFilePaths) ||
                Added(proposed.Desktop.AllowedUrlHosts, current.Desktop.AllowedUrlHosts) ||
                Added(proposed.Desktop.RegistryReadKeys, current.Desktop.RegistryReadKeys) ||
                Added(proposed.Desktop.RegistryWriteKeys, current.Desktop.RegistryWriteKeys);
        }

        public static SandboxAccessSettings ResolveAdvancedAccess(SandboxAccessSettings access, bool riskAccepted) =>
            riskAccepted ? access.Clone() : access.WithoutGrants();

        public Task<bool> TrySetAdvancedAccessAsync(SandboxAccessSettings proposed, bool riskConfirmed, SandboxAccessSettings baseline = null)
        {
            baseline = (baseline ?? _mxcAccess).Clone();
            proposed = proposed.Clone();
            return SaveSettingsAsync(async () =>
            {
                if (RequiresAdvancedAccessConfirmation(proposed, baseline) && !riskConfirmed)
                {
                    return false;
                }

                await SaveGlobalMxcSettingsAsync(settings => settings.Access = proposed, baseline);
                return true;
            });
        }

        public static async Task ValidateAdvancedAccessAsync(SandboxAccessSettings proposed)
        {
            var host = ResolveHostPath();
            if (string.IsNullOrEmpty(host))
            {
                throw new InvalidOperationException(GetResourceString("PowerScripts_MxcSupportHostMissing"));
            }

            var start = new ProcessStartInfo(host)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
            };
            start.ArgumentList.Add("validate-access");
            using var process = Process.Start(start) ?? throw new InvalidOperationException(GetResourceString("PowerScripts_MxcSupportProbeStartFailed"));
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            var payload = JsonSerializer.Serialize(proposed, AccessJsonOptions);
            if (payload.Length > 65536)
            {
                process.Kill(entireProcessTree: true);
                throw new InvalidDataException(GetResourceString("PowerScripts_AccessTooLarge"));
            }

            await process.StandardInput.WriteAsync(payload);
            process.StandardInput.Close();
            using var timeout = new System.Threading.CancellationTokenSource(15000);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new InvalidOperationException(GetResourceString("PowerScripts_MxcSupportProbeFailed"));
            }

            await stdout;
            var error = await stderr;
            if (process.ExitCode != 0)
            {
                throw new InvalidDataException(error);
            }
        }

        private void LoadAdvancedAccessDraft()
        {
            foreach (var name in new[]
            {
                nameof(IsWindowInteractionRestrictionEnabled), nameof(IsInputSimulationRestrictionEnabled),
                nameof(IsNotificationRestrictionEnabled), nameof(IsDialogRestrictionEnabled),
                nameof(IsApplicationLaunchRestrictionEnabled), nameof(IsRegistryAccessRestrictionEnabled),
            })
            {
                OnPropertyChanged(name);
            }
        }
    }
}
