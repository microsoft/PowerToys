// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using global::PowerToys.GPOWrapper;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Telemetry.Events;
using Microsoft.PowerToys.Telemetry;
using Microsoft.UI.Dispatching;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    public partial class CmdNotFoundViewModel : Observable
    {
        private readonly Func<string, string, bool, Action<string>, Task<string>> _runPowerShellScriptAsync;
        private readonly DispatcherQueue _dispatcherQueue;

        private bool _moduleIsGpoEnabled;
        private bool _moduleIsGpoDisabled;
        private int _isOperationRunning;
        private bool _isOperationInProgress;
        private string _commandOutputLog;
        private bool _isPowerShell7Detected;
        private bool _isPowerShellPreviewDetected;
        private string _powerShellPreviewPath;
        private bool _isWinGetClientModuleDetected;
        private bool _isCommandNotFoundModuleInstalled;

        public RelayCommand CheckRequirementsEventHandler { get; }

        public RelayCommand InstallPowerShell7EventHandler { get; }

        public RelayCommand InstallWinGetClientModuleEventHandler { get; }

        public RelayCommand InstallModuleEventHandler { get; }

        public RelayCommand UninstallModuleEventHandler { get; }

        public static string AssemblyDirectory
        {
            get
            {
                return Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            }
        }

        public CmdNotFoundViewModel()
            : this(
                RunProcessAsync,
                GetGpoRuleState(),
                DispatcherQueue.GetForCurrentThread(),
                autoCheckRequirements: true)
        {
        }

        internal CmdNotFoundViewModel(
            Func<string, string, bool, Action<string>, Task<string>> runPowerShellScriptAsync,
            bool isModuleGpoEnabled,
            bool isModuleGpoDisabled,
            DispatcherQueue dispatcherQueue,
            bool autoCheckRequirements = false)
            : this(
                runPowerShellScriptAsync,
                (isModuleGpoEnabled, isModuleGpoDisabled),
                dispatcherQueue,
                autoCheckRequirements)
        {
        }

        private CmdNotFoundViewModel(
            Func<string, string, bool, Action<string>, Task<string>> runPowerShellScriptAsync,
            (bool IsEnabled, bool IsDisabled) gpoState,
            DispatcherQueue dispatcherQueue,
            bool autoCheckRequirements)
        {
            _runPowerShellScriptAsync = runPowerShellScriptAsync ?? throw new ArgumentNullException(nameof(runPowerShellScriptAsync));
            _moduleIsGpoEnabled = gpoState.IsEnabled;
            _moduleIsGpoDisabled = gpoState.IsDisabled;
            _dispatcherQueue = dispatcherQueue;

            CheckRequirementsEventHandler = new RelayCommand(
                () => _ = CheckCommandNotFoundRequirementsAsync(),
                () => !IsOperationInProgress);
            InstallPowerShell7EventHandler = new RelayCommand(
                () => _ = InstallPowerShell7Async(),
                () => !IsModuleGpoDisabled && !IsOperationInProgress);
            InstallWinGetClientModuleEventHandler = new RelayCommand(
                () => _ = InstallWinGetClientModuleAsync(),
                () => !IsModuleGpoDisabled && !IsOperationInProgress);
            InstallModuleEventHandler = new RelayCommand(
                () => _ = InstallModuleAsync(),
                () => !IsModuleGpoDisabled && !IsOperationInProgress);
            UninstallModuleEventHandler = new RelayCommand(
                () => _ = UninstallModuleAsync(),
                () => !IsModuleGpoEnabled && !IsOperationInProgress);

            if (autoCheckRequirements)
            {
                _ = InitializeAsync();
            }
        }

        public bool IsOperationInProgress
        {
            get => _isOperationInProgress;
            private set
            {
                if (_isOperationInProgress != value)
                {
                    _isOperationInProgress = value;
                    OnPropertyChanged(nameof(IsOperationInProgress));
                    NotifyCommandsCanExecuteChanged();
                }
            }
        }

        public string CommandOutputLog
        {
            get => _commandOutputLog;
            set
            {
                if (_commandOutputLog != value)
                {
                    _commandOutputLog = value;
                    OnPropertyChanged(nameof(CommandOutputLog));
                }
            }
        }

        public bool IsPowerShell7Detected
        {
            get => _isPowerShell7Detected;
            set
            {
                if (_isPowerShell7Detected != value)
                {
                    _isPowerShell7Detected = value;
                    OnPropertyChanged(nameof(IsPowerShell7Detected));
                }
            }
        }

        public bool IsWinGetClientModuleDetected
        {
            get => _isWinGetClientModuleDetected;
            set
            {
                if (_isWinGetClientModuleDetected != value)
                {
                    _isWinGetClientModuleDetected = value;
                    OnPropertyChanged(nameof(IsWinGetClientModuleDetected));
                }
            }
        }

        public bool IsCommandNotFoundModuleInstalled
        {
            get => _isCommandNotFoundModuleInstalled;
            set
            {
                if (_isCommandNotFoundModuleInstalled != value)
                {
                    _isCommandNotFoundModuleInstalled = value;
                    OnPropertyChanged(nameof(IsCommandNotFoundModuleInstalled));
                }
            }
        }

        public bool IsModuleGpoEnabled
        {
            get => _moduleIsGpoEnabled;
        }

        public bool IsModuleGpoDisabled
        {
            get => _moduleIsGpoDisabled;
        }

        private static (bool IsEnabled, bool IsDisabled) GetGpoRuleState()
        {
            var gpoRule = GPOWrapper.GetConfiguredCmdNotFoundEnabledValue();
            return (gpoRule == GpoRuleConfigured.Enabled, gpoRule == GpoRuleConfigured.Disabled);
        }

        private Task InitializeAsync()
        {
            return ExecuteOperationAsync(async () =>
            {
                // Update PATH environment variable to get pwsh.exe on further calls.
                await Task.Run(RefreshProcessPath);
                await CheckCommandNotFoundRequirementsCoreAsync();
            });
        }

        private static void RefreshProcessPath()
        {
            Environment.SetEnvironmentVariable(
                "PATH",
                (Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? string.Empty) + ";" + (Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? string.Empty),
                EnvironmentVariableTarget.Process);
        }

        private static List<string> FindPowerShellPreviewPaths()
        {
            var matches = new List<string>();
            try
            {
                // We have to search for the directory where the PowerShell preview command is located. It is added to the PATH environment variable, so we have to search for it there.
                var pathEnv = Environment.GetEnvironmentVariable("PATH");
                if (!string.IsNullOrEmpty(pathEnv))
                {
                    foreach (string pathCandidate in pathEnv.Split(';'))
                    {
                        if (!string.IsNullOrWhiteSpace(pathCandidate) && File.Exists(Path.Combine(pathCandidate, "pwsh-preview.cmd")))
                        {
                            matches.Add(pathCandidate);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Nothing to do. No additional PowerShell installation found.
            }

            return matches;
        }

        private static Task<string> RunProcessAsync(
            string powershellExecutable,
            string powershellArguments,
            bool hidePowerShellWindow,
            Action<string> onOutputUpdated)
        {
            return Task.Run(async () =>
            {
                var outputBuilder = new StringBuilder();
                try
                {
                    var startInfo = new ProcessStartInfo()
                    {
                        FileName = powershellExecutable,
                        Arguments = powershellArguments,
                        CreateNoWindow = hidePowerShellWindow,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                    };
                    startInfo.EnvironmentVariables["NO_COLOR"] = "1";
                    using var process = Process.Start(startInfo);
                    if (process != null)
                    {
                        string line;
                        while ((line = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false)) != null)
                        {
                            outputBuilder.Append(line).Append("\r\n"); // Weirdly, PowerShell 7 won't give us new lines.
                            onOutputUpdated?.Invoke(outputBuilder.ToString());
                        }

                        await process.WaitForExitAsync().ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    outputBuilder.Clear();
                    outputBuilder.Append(ex.ToString());
                }

                return outputBuilder.ToString();
            });
        }

        private void EnqueueOnUIThread(Action action)
        {
            if (_dispatcherQueue == null || _dispatcherQueue.HasThreadAccess)
            {
                action();
            }
            else
            {
                _dispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () => action());
            }
        }

        private void NotifyCommandsCanExecuteChanged()
        {
            CheckRequirementsEventHandler?.OnCanExecuteChanged();
            InstallPowerShell7EventHandler?.OnCanExecuteChanged();
            InstallWinGetClientModuleEventHandler?.OnCanExecuteChanged();
            InstallModuleEventHandler?.OnCanExecuteChanged();
            UninstallModuleEventHandler?.OnCanExecuteChanged();
        }

        private async Task ExecuteOperationAsync(Func<Task> operation)
        {
            if (Interlocked.CompareExchange(ref _isOperationRunning, 1, 0) != 0)
            {
                return;
            }

            try
            {
                EnqueueOnUIThread(() => IsOperationInProgress = Volatile.Read(ref _isOperationRunning) != 0);
                await operation();
            }
            catch (Exception ex)
            {
                Logger.LogError("Error executing Command Not Found operation", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _isOperationRunning, 0);
                EnqueueOnUIThread(() => IsOperationInProgress = Volatile.Read(ref _isOperationRunning) != 0);
            }
        }

        public Task<string> RunPowerShellOrPreviewScriptAsync(string powershellExecutable, string powershellArguments, bool hidePowerShellWindow = false)
        {
            if (_isPowerShellPreviewDetected)
            {
                return RunPowerShellScriptAsync(Path.Combine(_powerShellPreviewPath, "pwsh-preview.cmd"), powershellArguments, hidePowerShellWindow);
            }
            else
            {
                return RunPowerShellScriptAsync(powershellExecutable, powershellArguments, hidePowerShellWindow);
            }
        }

        public async Task<string> RunPowerShellScriptAsync(string powershellExecutable, string powershellArguments, bool hidePowerShellWindow = false)
        {
            long latestSeq = 0;
            long appliedSeq = 0;
            bool completed = false;

            string outputLog = await _runPowerShellScriptAsync(
                powershellExecutable,
                powershellArguments,
                hidePowerShellWindow,
                output =>
                {
                    long seq = Interlocked.Increment(ref latestSeq);
                    EnqueueOnUIThread(() =>
                    {
                        if (!Volatile.Read(ref completed) && seq >= appliedSeq)
                        {
                            appliedSeq = seq;
                            CommandOutputLog = output;
                        }
                    });
                }) ?? string.Empty;

            Volatile.Write(ref completed, true);
            EnqueueOnUIThread(() => CommandOutputLog = outputLog);
            return outputLog;
        }

        public Task CheckCommandNotFoundRequirementsAsync()
        {
            return ExecuteOperationAsync(CheckCommandNotFoundRequirementsCoreAsync);
        }

        private async Task CheckCommandNotFoundRequirementsCoreAsync()
        {
            _isPowerShellPreviewDetected = false;
            var ps1File = AssemblyDirectory + "\\Assets\\Settings\\Scripts\\CheckCmdNotFoundRequirements.ps1";
            var arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Unrestricted -File \"{ps1File}\"";
            var result = await RunPowerShellScriptAsync("pwsh.exe", arguments, true);

            bool isPowerShell7Detected = _isPowerShell7Detected;
            string appendedWarning = null;

            if (result.Contains("PowerShell 7.4 or greater detected."))
            {
                isPowerShell7Detected = true;
            }
            else if (result.Contains("PowerShell 7.4 or greater not detected."))
            {
                isPowerShell7Detected = false;
            }
            else if (result.Contains("pwsh.exe"))
            {
                // Likely an error saying there was an error starting pwsh.exe, so we can assume Powershell 7 was not detected.
                appendedWarning = "PowerShell 7.4 or greater not detected. Installation instructions can be found on https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-windows \r\n";
                isPowerShell7Detected = false;
            }

            EnqueueOnUIThread(() =>
            {
                if (appendedWarning != null)
                {
                    CommandOutputLog += appendedWarning;
                }

                IsPowerShell7Detected = isPowerShell7Detected;
            });

            if (!isPowerShell7Detected)
            {
                // PowerShell Preview might be installed, check it.
                var previewPaths = await Task.Run(FindPowerShellPreviewPaths);
                foreach (string pathCandidate in previewPaths)
                {
                    result = await RunPowerShellScriptAsync(Path.Combine(pathCandidate, "pwsh-preview.cmd"), arguments, true);
                    if (result.Contains("PowerShell 7.4 or greater detected."))
                    {
                        _isPowerShellPreviewDetected = true;
                        _powerShellPreviewPath = pathCandidate;
                        isPowerShell7Detected = true;
                        EnqueueOnUIThread(() => IsPowerShell7Detected = true);
                        break;
                    }
                }
            }

            bool? winGetDetected = null;
            if (result.Contains("WinGet Client module not detected.") || result.Contains("WinGet Client module needs to be updated."))
            {
                winGetDetected = false;
            }
            else if (result.Contains("WinGet Client module detected."))
            {
                winGetDetected = true;
            }

            bool? cmdNotFoundInstalled = null;
            if (result.Contains("Command Not Found module is registered in the profile file."))
            {
                cmdNotFoundInstalled = true;
            }
            else if (result.Contains("Command Not Found module is not registered in the profile file.") || result.Contains("Outdated version of Command Not Found module found in the profile file."))
            {
                cmdNotFoundInstalled = false;
            }

            EnqueueOnUIThread(() =>
            {
                if (winGetDetected.HasValue)
                {
                    IsWinGetClientModuleDetected = winGetDetected.Value;
                }

                if (cmdNotFoundInstalled.HasValue)
                {
                    IsCommandNotFoundModuleInstalled = cmdNotFoundInstalled.Value;
                }
            });

            Logger.LogInfo(result);
        }

        public Task InstallPowerShell7Async()
        {
            return ExecuteOperationAsync(async () =>
            {
                var ps1File = AssemblyDirectory + "\\Assets\\Settings\\Scripts\\InstallPowerShell7.ps1";
                var arguments = $"-NoProfile -ExecutionPolicy Unrestricted -File \"{ps1File}\"";
                var result = await RunPowerShellOrPreviewScriptAsync("powershell.exe", arguments);
                if (result.Contains("Powershell 7 successfully installed."))
                {
                    EnqueueOnUIThread(() => IsPowerShell7Detected = true);
                }

                Logger.LogInfo(result);

                // Update PATH environment variable to get pwsh.exe on further calls.
                await Task.Run(RefreshProcessPath);
            });
        }

        public Task InstallWinGetClientModuleAsync()
        {
            return ExecuteOperationAsync(async () =>
            {
                var ps1File = AssemblyDirectory + "\\Assets\\Settings\\Scripts\\InstallWinGetClientModule.ps1";
                var arguments = $"-NoProfile -ExecutionPolicy Unrestricted -File \"{ps1File}\"";
                var result = await RunPowerShellOrPreviewScriptAsync("pwsh.exe", arguments);
                if (result.Contains("WinGet Client module detected.") || result.Contains("WinGet Client module updated."))
                {
                    EnqueueOnUIThread(() => IsWinGetClientModuleDetected = true);
                }
                else if (result.Contains("WinGet Client module not detected.") || result.Contains("WinGet Client module needs to be updated."))
                {
                    EnqueueOnUIThread(() => IsWinGetClientModuleDetected = false);
                }

                Logger.LogInfo(result);
            });
        }

        public Task InstallModuleAsync()
        {
            return ExecuteOperationAsync(async () =>
            {
                var ps1File = AssemblyDirectory + "\\Assets\\Settings\\Scripts\\EnableModule.ps1";
                var arguments = $"-NoProfile -ExecutionPolicy Unrestricted -File \"{ps1File}\" -scriptPath \"{AssemblyDirectory}\\..\"";
                var result = await RunPowerShellOrPreviewScriptAsync("pwsh.exe", arguments);

                if (result.Contains("Module is already registered in the profile file.")
                    || result.Contains("Module was successfully registered in the profile file.")
                    || result.Contains("Module was successfully upgraded in the profile file."))
                {
                    EnqueueOnUIThread(() => IsCommandNotFoundModuleInstalled = true);
                    PowerToysTelemetry.Log.WriteEvent(new CmdNotFoundInstallEvent());
                }

                Logger.LogInfo(result);
            });
        }

        public Task UninstallModuleAsync()
        {
            return ExecuteOperationAsync(async () =>
            {
                var ps1File = AssemblyDirectory + "\\Assets\\Settings\\Scripts\\DisableModule.ps1";
                var arguments = $"-NoProfile -ExecutionPolicy Unrestricted -File \"{ps1File}\"";
                var result = await RunPowerShellOrPreviewScriptAsync("pwsh.exe", arguments);

                if (result.Contains("Removed the Command Not Found reference from the profile file.") || result.Contains("No instance of Command Not Found was found in the profile file."))
                {
                    EnqueueOnUIThread(() => IsCommandNotFoundModuleInstalled = false);
                    PowerToysTelemetry.Log.WriteEvent(new CmdNotFoundUninstallEvent());
                }

                Logger.LogInfo(result);
            });
        }
    }
}
