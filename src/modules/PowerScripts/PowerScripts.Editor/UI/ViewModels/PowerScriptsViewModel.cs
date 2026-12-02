// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using PowerScripts.Client;
using PowerScripts.Core;
using PowerScripts.Core.Storage;
using PowerScripts.UI.Helpers;

namespace PowerScripts.UI.ViewModels
{
    public partial class PowerScriptsViewModel : Observable
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        private static readonly string[] CatalogueIoTokens = { string.Empty, "none", "files", "text", "image", "audio" };

        private readonly ISettingsRepository<GeneralSettings> _generalSettingsRepository;
        private readonly Func<string, int> _sendConfigMsg;

        private readonly PowerScriptModuleState _moduleEnabledState;
        private string _scriptsFolder;
        private int _pythonModeIndex;
        private string _pythonInterpreterPath;
        private string _wslDistribution;
        private bool _isMxcEnabled = true;
        private bool _isMxcSupported;
        private bool _mxcUsesPlatformDefault = true;
        private string _mxcSupportMessage = GetResourceString("PowerScripts_MxcSupportChecking");
        private List<string> _mxcDisabledPolicies = new();
        private Task _wslDiscovery;
        private Task _settingsSaveTail = Task.CompletedTask;
        private int _mxcProbeGeneration;
        private int _scriptSortIndex;
        private int _scriptInputFilterIndex;
        private int _scriptOutputFilterIndex;
        private string _scriptSearchText = string.Empty;

        public PowerScriptsViewModel(ISettingsRepository<GeneralSettings> generalSettingsRepository, Func<string, int> sendConfigMsg)
        {
            ArgumentNullException.ThrowIfNull(generalSettingsRepository);

            _generalSettingsRepository = generalSettingsRepository;
            _sendConfigMsg = sendConfigMsg;

            _moduleEnabledState = new(generalSettingsRepository.SettingsConfig.Enabled.PowerScripts);
            _scriptsFolder = PowerScriptsPaths.ResolveScriptsRoot();

            Scripts = new ObservableCollection<PowerScriptListItem>();
            WslDistributions = new ObservableCollection<string>();

            LoadMxcSettings();
            LoadPythonSettings();
        }

        public ObservableCollection<PowerScriptListItem> Scripts { get; }

        public ObservableCollection<PowerScriptListItem> VisibleScripts { get; } = new();

        public int ScriptSortIndex
        {
            get => _scriptSortIndex;
            set
            {
                if (_scriptSortIndex != value)
                {
                    _scriptSortIndex = value;
                    RefreshCatalogue();
                    OnPropertyChanged();
                }
            }
        }

        public int ScriptInputFilterIndex
        {
            get => _scriptInputFilterIndex;
            set
            {
                if (_scriptInputFilterIndex != value)
                {
                    _scriptInputFilterIndex = value;
                    RefreshCatalogue();
                    OnPropertyChanged();
                }
            }
        }

        public int ScriptOutputFilterIndex
        {
            get => _scriptOutputFilterIndex;
            set
            {
                if (_scriptOutputFilterIndex != value)
                {
                    _scriptOutputFilterIndex = value;
                    RefreshCatalogue();
                    OnPropertyChanged();
                }
            }
        }

        public string ScriptSearchText
        {
            get => _scriptSearchText;
            set
            {
                if (_scriptSearchText != value)
                {
                    _scriptSearchText = value;
                    RefreshCatalogue();
                    OnPropertyChanged();
                }
            }
        }

        public bool HasNoMatchingScripts => HasScripts && VisibleScripts.Count == 0;

        public string CatalogueCount => GetResourceString("PowerScripts_CatalogueCount")
            .Replace("{0}", VisibleScripts.Count.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal)
            .Replace("{1}", RuntimeEnabledScriptCount.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal);

        /// <summary>The WSL distributions detected via <c>wsl.exe -l -q</c>, offered when Python runs in WSL mode.</summary>
        public ObservableCollection<string> WslDistributions { get; }

        public bool HasScripts => RuntimeEnabledScriptCount > 0;

        private int RuntimeEnabledScriptCount => Scripts.Count(script => IsScriptRuntimeEnabled(script, PythonModeIndex != 0));

        /// <summary>
        /// The folder PowerScripts scans for <c>.tool.json</c> descriptors. Persisted to
        /// the shared <c>config.json</c> so Settings and the Explorer context menu resolve the same folder.
        /// </summary>
        public string ScriptsFolder
        {
            get => _scriptsFolder;
            private set
            {
                if (_scriptsFolder != value)
                {
                    _scriptsFolder = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsCustomFolder));
                }
            }
        }

        public bool IsCustomFolder =>
            !string.Equals(ScriptsFolder, PowerScriptsPaths.DefaultScriptsRoot, StringComparison.OrdinalIgnoreCase);

        public string ExecutionSettingsSummary => string.Join(
            " | ",
            GetResourceString(IsEnabled ? "PowerScripts_EditorEnabled" : "PowerScripts_EditorNotEnabled"),
            PythonEnvironmentDescription,
            GetResourceString(IsMxcEnabled ? "PowerScripts_EditorSandboxOn" : "PowerScripts_EditorSandboxOff"));

        public void RefreshConfiguration()
        {
            ScriptsFolder = PowerScriptsPaths.ResolveScriptsRoot();
            LoadMxcSettings();
            LoadPythonSettings();
            OnPropertyChanged(nameof(PythonModeIndex));
            OnPropertyChanged(nameof(PythonInterpreterPath));
            OnPropertyChanged(nameof(WslDistribution));
            OnPropertyChanged(nameof(IsWindowsMode));
            OnPropertyChanged(nameof(IsMxcEnabled));
            OnPropertyChanged(nameof(IsMxcFilesystemRestrictionEnabled));
            OnPropertyChanged(nameof(IsMxcNetworkRestrictionEnabled));
            OnPropertyChanged(nameof(IsMxcUiRestrictionEnabled));
            OnPropertyChanged(nameof(IsMxcSystemSettingsRestrictionEnabled));
            OnPropertyChanged(nameof(IsMxcLeastPrivilegeRestrictionEnabled));
            OnPropertyChanged(nameof(LinuxContainerImage));
            OnPropertyChanged(nameof(CanPrepareLinuxContainer));
            NotifyPythonEnvironmentChanged();
            RefreshScriptMxcStates();
            OnPropertyChanged(nameof(ExecutionSettingsSummary));
        }

        public bool IsEnabled
        {
            get => _moduleEnabledState.IsEnabled;
            set
            {
                if (CanChangePowerScriptsEnabled && IsEnabled != value)
                {
                    _moduleEnabledState.Request(value);

                    GeneralSettings generalSettings = _generalSettingsRepository.SettingsConfig;
                    generalSettings.Enabled.PowerScripts = value;

                    if (_sendConfigMsg != null)
                    {
                        var outgoing = new OutGoingGeneralSettings(generalSettings);
                        _sendConfigMsg(outgoing.ToString());
                    }

                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// Python execution mode: 0 = Disabled, 1 = Windows, 2 = Linux (WSL). Persisted to the shared
        /// <c>config.json</c>'s <c>python.mode</c> so the Host runs Python PowerScripts the same way from
        /// every surface (a hotkey, the context menu, or Advanced Paste).
        /// </summary>
        public int PythonModeIndex => _pythonModeIndex;

        public bool IsSettingsSaving { get; private set; }

        public Task SetPythonModeAsync(int value)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 2);
            return UpdatePythonSettingsAsync(
                () => _pythonModeIndex != value,
                python => python["mode"] = value switch
                {
                    1 => "windows",
                    2 => "wsl",
                    _ => "disabled",
                },
                () =>
                {
                    _pythonModeIndex = value;
                    OnPropertyChanged(nameof(PythonModeIndex));
                    OnPropertyChanged(nameof(IsWindowsMode));
                    NotifyPythonEnvironmentChanged();
                    RefreshScriptMxcStates();
                    RefreshCatalogue();
                });
        }

        public bool IsWindowsMode => _pythonModeIndex == 1;

        public bool IsWslMode => _pythonModeIndex == 2 && !IsMxcEnabled;

        public bool IsManagedLinuxMode => _pythonModeIndex == 2 && IsMxcEnabled;

        public string PythonEnvironmentDescription => GetResourceString(_pythonModeIndex switch
        {
            1 => "PowerScripts_EnvironmentWindowsHelp",
            2 => IsMxcEnabled ? "PowerScripts_EnvironmentLinuxHelp" : "PowerScripts_EnvironmentWslHelp",
            _ => "PowerScripts_EnvironmentDisabledHelp",
        });

        private void NotifyPythonEnvironmentChanged()
        {
            OnPropertyChanged(nameof(IsWslMode));
            OnPropertyChanged(nameof(IsManagedLinuxMode));
            OnPropertyChanged(nameof(PythonEnvironmentDescription));
            OnPropertyChanged(nameof(ExecutionSettingsSummary));
        }

        public bool IsMxcEnabled => _isMxcEnabled;

        public bool IsMxcSupported => _isMxcSupported;

        public bool IsMxcUnsupported => !_isMxcSupported;

        public bool CanChangeMxcEnabled => _isMxcSupported || _isMxcEnabled;

        public string MxcSupportMessage => _mxcSupportMessage;

        public bool IsMxcFilesystemRestrictionEnabled => IsGlobalMxcPolicyEnabled(PowerScriptListItem.FilesystemPolicy);

        public bool IsMxcNetworkRestrictionEnabled => IsGlobalMxcPolicyEnabled(PowerScriptListItem.NetworkPolicy);

        public bool IsMxcUiRestrictionEnabled => IsGlobalMxcPolicyEnabled(PowerScriptListItem.UiPolicy);

        public bool IsMxcSystemSettingsRestrictionEnabled => IsGlobalMxcPolicyEnabled(PowerScriptListItem.SystemSettingsPolicy);

        public bool IsMxcLeastPrivilegeRestrictionEnabled => IsGlobalMxcPolicyEnabled(PowerScriptListItem.LeastPrivilegePolicy);

        public async Task RefreshMxcPlatformSupportAsync()
        {
            var generation = Interlocked.Increment(ref _mxcProbeGeneration);
            var support = await Task.Run(LoadMxcSupportFromHost);
            if (generation != Volatile.Read(ref _mxcProbeGeneration))
            {
                return;
            }

            ApplyMxcPlatformSupport(support);
        }

        /// <summary>Optional explicit Windows interpreter path; empty means auto-detect (py.exe / python.exe).</summary>
        public string PythonInterpreterPath => _pythonInterpreterPath;

        public Task SetPythonInterpreterPathAsync(string path)
        {
            var normalized = path ?? string.Empty;
            return UpdatePythonSettingsAsync(
                () => _pythonInterpreterPath != normalized,
                python => GetOrCreateObject(python, "windows")["interpreterPath"] = normalized,
                () =>
                {
                    _pythonInterpreterPath = normalized;
                    OnPropertyChanged(nameof(PythonInterpreterPath));
                    RefreshScriptMxcStates();
                });
        }

        /// <summary>The WSL distribution scripts run in; empty means the default distribution.</summary>
        public string WslDistribution => _wslDistribution;

        public Task SetWslDistributionAsync(string distribution)
        {
            var normalized = distribution ?? string.Empty;
            return UpdatePythonSettingsAsync(
                () => _wslDistribution != normalized,
                python => GetOrCreateObject(python, "wsl")["distribution"] = normalized,
                () =>
                {
                    _wslDistribution = normalized;
                    OnPropertyChanged(nameof(WslDistribution));
                    RefreshScriptMxcStates();
                });
        }

        public Task<bool> TrySetMxcEnabledAsync(bool enabled, bool isRiskAccepted) =>
            SaveSettingsAsync(async () =>
            {
                if (_isMxcEnabled == enabled)
                {
                    return true;
                }

                if (!enabled && !isRiskAccepted)
                {
                    return false;
                }

                await SaveGlobalMxcSettingsAsync(enabled, false, _mxcDisabledPolicies, _mxcAccess);
                OnPropertyChanged(nameof(IsMxcEnabled));
                NotifyPythonEnvironmentChanged();
                RefreshScriptMxcStates();
                return true;
            });

        public bool IsGlobalMxcPolicyEnabled(string policy) =>
            !_mxcDisabledPolicies.Contains(policy, StringComparer.Ordinal);

        public Task<bool> TrySetGlobalMxcPolicyAsync(string policy, bool isEnabled, bool isRiskAccepted) =>
            SaveSettingsAsync(async () =>
            {
                if (!IsKnownMxcPolicy(policy) || IsGlobalMxcPolicyEnabled(policy) == isEnabled)
                {
                    return IsKnownMxcPolicy(policy);
                }

                if (!isEnabled && !isRiskAccepted)
                {
                    return false;
                }

                var disabled = isEnabled
                    ? _mxcDisabledPolicies.Where(item => !string.Equals(item, policy, StringComparison.OrdinalIgnoreCase))
                    : _mxcDisabledPolicies.Append(CanonicalizeMxcPolicy(policy));
                await SaveGlobalMxcSettingsAsync(_isMxcEnabled, _mxcUsesPlatformDefault, PowerScriptListItem.NormalizeMxcPolicies(disabled), _mxcAccess);
                NotifyGlobalMxcPolicyChanged(policy);
                RefreshScriptMxcStates();
                return true;
            });

        public static bool RequiresMxcRiskAcceptance(bool? enabled, IEnumerable<string> disabledPolicies) =>
            enabled == false || PowerScriptListItem.NormalizeMxcPolicies(disabledPolicies).Count > 0;

        public static bool ResolveMxcEnabled(bool? explicitPreference, bool isPlatformSupported) =>
            explicitPreference ?? isPlatformSupported;

        private static bool IsScriptRuntimeEnabled(PowerScriptListItem script, bool pythonEnabled) =>
            pythonEnabled || !string.Equals(script.Runtime, "python", StringComparison.OrdinalIgnoreCase);

        public static IReadOnlyList<PowerScriptListItem> FilterAndSortScripts(
            IEnumerable<PowerScriptListItem> scripts,
            int sortIndex,
            int inputFilterIndex,
            int outputFilterIndex = 0,
            string searchText = null,
            bool pythonEnabled = true)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(inputFilterIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(inputFilterIndex, CatalogueIoTokens.Length);
            ArgumentOutOfRangeException.ThrowIfNegative(outputFilterIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(outputFilterIndex, CatalogueIoTokens.Length);
            var search = searchText?.Trim();
            var filtered = scripts.Where(script =>
                IsScriptRuntimeEnabled(script, pythonEnabled) &&
                (inputFilterIndex == 0 ||
                    string.Equals(script.Io?.Input ?? "none", CatalogueIoTokens[inputFilterIndex], StringComparison.OrdinalIgnoreCase)) &&
                (outputFilterIndex == 0 ||
                    string.Equals(script.Io?.Output ?? "none", CatalogueIoTokens[outputFilterIndex], StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrEmpty(search) || script.Name?.Contains(search, StringComparison.CurrentCultureIgnoreCase) == true));
            var names = StringComparer.CurrentCultureIgnoreCase;
            var ordered = sortIndex switch
            {
                0 => filtered.OrderBy(script => script.Name, names),
                1 => filtered.OrderByDescending(script => script.Name, names),
                2 => filtered.OrderBy(script => script.Io?.Input, StringComparer.OrdinalIgnoreCase).ThenBy(script => script.Name, names),
                3 => filtered.OrderBy(script => script.Io?.Output, StringComparer.OrdinalIgnoreCase).ThenBy(script => script.Name, names),
                4 => filtered.OrderBy(script => script.Runtime, StringComparer.OrdinalIgnoreCase).ThenBy(script => script.Name, names),
                _ => throw new ArgumentOutOfRangeException(nameof(sortIndex)),
            };
            return ordered.ThenBy(script => script.Id, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private void RefreshCatalogue(bool preserveEditorOrder = false)
        {
            var visible = FilterAndSortScripts(
                Scripts, ScriptSortIndex, ScriptInputFilterIndex, ScriptOutputFilterIndex, ScriptSearchText, PythonModeIndex != 0);
            if (preserveEditorOrder)
            {
                // Saving must not move focused editors or recycle another script's draft.
                var matching = visible.ToHashSet();
                var existing = VisibleScripts.ToHashSet();
                visible = VisibleScripts.Where(matching.Contains)
                    .Concat(visible.Where(script => !existing.Contains(script))).ToList();
            }

            var retained = visible.ToHashSet();
            for (var index = VisibleScripts.Count - 1; index >= 0; index--)
            {
                if (!retained.Contains(VisibleScripts[index]))
                {
                    VisibleScripts.RemoveAt(index);
                }
            }

            for (var index = 0; index < visible.Count; index++)
            {
                var script = visible[index];
                if (index < VisibleScripts.Count && ReferenceEquals(VisibleScripts[index], script))
                {
                    continue;
                }

                var previousIndex = VisibleScripts.IndexOf(script);
                if (previousIndex >= 0)
                {
                    VisibleScripts.Move(previousIndex, index);
                }
                else
                {
                    VisibleScripts.Insert(index, script);
                }
            }

            OnPropertyChanged(nameof(CatalogueCount));
            OnPropertyChanged(nameof(HasScripts));
            OnPropertyChanged(nameof(HasNoMatchingScripts));
        }

        /// <summary>Persists a user-chosen scripts folder and refreshes every surface that reads it.</summary>
        public Task SetScriptsFolderAsync(string folder) =>
            SaveSettingsAsync(async () =>
            {
                if (string.IsNullOrWhiteSpace(folder))
                {
                    return false;
                }

                await Task.Run(() => PowerScriptsPaths.SaveConfiguredScriptsRoot(folder));
                ScriptsFolder = PowerScriptsPaths.ResolveScriptsRoot();
                return true;
            });

        /// <summary>Clears the override so the default folder under %LOCALAPPDATA% is used again.</summary>
        public Task ResetScriptsFolderAsync() =>
            SaveSettingsAsync(async () =>
            {
                await Task.Run(() => PowerScriptsPaths.SaveConfiguredScriptsRoot(null));
                ScriptsFolder = PowerScriptsPaths.ResolveScriptsRoot();
                return true;
            });

        private void LoadMxcSettings()
        {
            _isMxcSupported = false;
            _isMxcEnabled = true;
            _mxcUsesPlatformDefault = true;
            _mxcDisabledPolicies = new List<string>();
            _mxcAccess = new SandboxAccessSettings();

            try
            {
                var config = PowerScriptsConfig.Read();
                if (config["mxc"] is not JsonObject mxc)
                {
                    return;
                }

                var settings = mxc.Deserialize<MxcConfigurationSnapshot>(JsonOptions);
                if (settings is null)
                {
                    return;
                }

                bool? explicitEnabled = null;
                if (mxc["enabled"] is JsonValue enabledValue &&
                    enabledValue.TryGetValue<bool>(out var enabled))
                {
                    explicitEnabled = enabled;
                }

                _mxcUsesPlatformDefault = !explicitEnabled.HasValue;
                var disabledPolicies = PowerScriptListItem.NormalizeMxcPolicies(settings.DisabledPolicies);
                var requestedEnabled = explicitEnabled ?? true;
                var access = settings.Access?.Clone() ?? new SandboxAccessSettings();
                _mxcAccess = ResolveAdvancedAccess(access, settings.RiskAccepted);
                if (!(RequiresMxcRiskAcceptance(requestedEnabled, disabledPolicies) || access.HasGrants) ||
                    settings.RiskAccepted)
                {
                    _isMxcEnabled = requestedEnabled;
                    _mxcDisabledPolicies = disabledPolicies;
                    _mxcAccess = access;
                }
            }
            catch (Exception)
            {
                // An invalid preference falls back to the machine-derived default.
                _isMxcEnabled = true;
                _mxcUsesPlatformDefault = true;
                _mxcDisabledPolicies = new List<string>();
                _mxcAccess = new SandboxAccessSettings();
            }
            finally
            {
                LoadAdvancedAccessDraft();
            }
        }

        private async Task<T> SaveSettingsAsync<T>(Func<Task<T>> save)
        {
            var previous = _settingsSaveTail;
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _settingsSaveTail = completion.Task;
            IsSettingsSaving = true;
            try
            {
                OnPropertyChanged(nameof(IsSettingsSaving));
                await previous;
                return await save();
            }
            finally
            {
                IsSettingsSaving = _settingsSaveTail != completion.Task;

                // A failed save must not prevent the next queued edit from being saved.
                completion.SetResult();
                OnPropertyChanged(nameof(IsSettingsSaving));
            }
        }

        private async Task SaveGlobalMxcSettingsAsync(bool enabled, bool usePlatformDefault, List<string> disabledPolicies, SandboxAccessSettings access)
        {
            disabledPolicies = new List<string>(disabledPolicies);
            access = access.Clone();
            await Task.Run(() => PowerScriptsConfig.Update(
                config =>
                {
                    var mxc = GetOrCreateObject(config, "mxc");
                    if (usePlatformDefault)
                    {
                        mxc.Remove("enabled");
                    }
                    else
                    {
                        mxc["enabled"] = enabled;
                    }

                    mxc["disabledPolicies"] = CreateJsonArray(disabledPolicies);
                    mxc["riskAccepted"] = (!usePlatformDefault && !enabled) || disabledPolicies.Count > 0 || access.HasGrants;
                    mxc["access"] = JsonSerializer.SerializeToNode(access, AccessJsonOptions);
                    mxc.Remove("scripts");
                },
                replaceInvalid: true));

            _isMxcEnabled = enabled;
            _mxcUsesPlatformDefault = usePlatformDefault;
            _mxcDisabledPolicies = disabledPolicies;
            _mxcAccess = access;
        }

        private void ApplyMxcSettingsToScript(PowerScriptListItem script)
        {
            script.ApplyGlobalMxcSettings(_isMxcEnabled, _mxcDisabledPolicies);
            ApplyExecutionSummary(script);
        }

        private void RefreshScriptMxcStates()
        {
            foreach (var script in Scripts)
            {
                ApplyMxcSettingsToScript(script);
            }
        }

        private void ApplyMxcPlatformSupport(MxcSupportSnapshot support)
        {
            _isMxcSupported = support.IsSupported;
            _mxcSupportMessage = support.Reason;

            if (_mxcUsesPlatformDefault)
            {
                _isMxcEnabled = support.DefaultEnabled;
                OnPropertyChanged(nameof(IsMxcEnabled));
                NotifyPythonEnvironmentChanged();
                RefreshScriptMxcStates();
            }

            OnPropertyChanged(nameof(IsMxcSupported));
            OnPropertyChanged(nameof(IsMxcUnsupported));
            OnPropertyChanged(nameof(CanChangeMxcEnabled));
            OnPropertyChanged(nameof(MxcSupportMessage));
        }

        private void NotifyGlobalMxcPolicyChanged(string policy)
        {
            switch (CanonicalizeMxcPolicy(policy))
            {
                case PowerScriptListItem.FilesystemPolicy:
                    OnPropertyChanged(nameof(IsMxcFilesystemRestrictionEnabled));
                    break;
                case PowerScriptListItem.NetworkPolicy:
                    OnPropertyChanged(nameof(IsMxcNetworkRestrictionEnabled));
                    break;
                case PowerScriptListItem.UiPolicy:
                    OnPropertyChanged(nameof(IsMxcUiRestrictionEnabled));
                    break;
                case PowerScriptListItem.SystemSettingsPolicy:
                    OnPropertyChanged(nameof(IsMxcSystemSettingsRestrictionEnabled));
                    break;
                case PowerScriptListItem.LeastPrivilegePolicy:
                    OnPropertyChanged(nameof(IsMxcLeastPrivilegeRestrictionEnabled));
                    break;
            }
        }

        private static bool IsKnownMxcPolicy(string policy) =>
            !string.IsNullOrWhiteSpace(policy) &&
            new[]
            {
                PowerScriptListItem.FilesystemPolicy,
                PowerScriptListItem.NetworkPolicy,
                PowerScriptListItem.UiPolicy,
                PowerScriptListItem.SystemSettingsPolicy,
                PowerScriptListItem.LeastPrivilegePolicy,
            }.Contains(policy, StringComparer.OrdinalIgnoreCase);

        private static string CanonicalizeMxcPolicy(string policy) =>
            new[]
            {
                PowerScriptListItem.FilesystemPolicy,
                PowerScriptListItem.NetworkPolicy,
                PowerScriptListItem.UiPolicy,
                PowerScriptListItem.SystemSettingsPolicy,
                PowerScriptListItem.LeastPrivilegePolicy,
            }.First(item => string.Equals(item, policy, StringComparison.OrdinalIgnoreCase));

        private static JsonObject GetOrCreateObject(JsonObject parent, string propertyName)
        {
            if (parent[propertyName] is JsonObject existing)
            {
                return existing;
            }

            var created = new JsonObject();
            parent[propertyName] = created;
            return created;
        }

        private static JsonArray CreateJsonArray(IEnumerable<string> values)
        {
            var array = new JsonArray();
            foreach (var value in values)
            {
                array.Add(value);
            }

            return array;
        }

        private void LoadPythonSettings()
        {
            _pythonModeIndex = 0;
            _pythonInterpreterPath = string.Empty;
            _wslDistribution = string.Empty;
            _linuxContainerImage = string.Empty;

            try
            {
                var config = PowerScriptsConfig.Read();
                if (config["python"] is JsonObject python)
                {
                    var mode = python["mode"]?.GetValue<string>() ?? "disabled";
                    _pythonModeIndex = mode.ToLowerInvariant() switch
                    {
                        "windows" => 1,
                        "wsl" or "managedlinux" => 2,
                        _ => 0,
                    };

                    _pythonInterpreterPath = python["windows"]?["interpreterPath"]?.GetValue<string>() ?? string.Empty;
                    _wslDistribution = python["wsl"]?["distribution"]?.GetValue<string>() ?? string.Empty;
                    _linuxContainerImage = python["wsl"]?["containerImage"]?.GetValue<string>() ?? _linuxContainerImage;
                }
            }
            catch (Exception)
            {
                // Missing/corrupt config leaves Python disabled with default paths.
            }
        }

        /// <summary>
        /// Merges one Python edit into the latest config, then applies the saved value on the UI thread.
        /// </summary>
        private Task UpdatePythonSettingsAsync(Func<bool> hasChanged, Action<JsonObject> edit, Action apply) =>
            SaveSettingsAsync(async () =>
            {
                if (!hasChanged())
                {
                    return false;
                }

                await Task.Run(() => PowerScriptsConfig.Update(
                    config =>
                    {
                        var python = GetOrCreateObject(config, "python");
                        edit(python);
                        python["timeoutSeconds"] ??= 30;
                    },
                    replaceInvalid: true));
                apply();
                return true;
            });

        /// <summary>Populates <see cref="WslDistributions"/> from <c>wsl.exe -l -q</c> (best-effort).</summary>
        public Task LoadWslDistributionsAsync()
        {
            if (_wslDiscovery is null || _wslDiscovery.IsCompleted)
            {
                _wslDiscovery = RefreshWslDistributionsAsync();
            }

            return _wslDiscovery;
        }

        private async Task RefreshWslDistributionsAsync()
        {
            var startInfo = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "wsl.exe"), "-l -q")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.Unicode,
            };
            var output = await Task.Run(() => ReadDistributionListAsync(startInfo, TimeSpan.FromSeconds(5)));
            foreach (var line in output.Split('\n'))
            {
                var distro = line.Trim().Trim('\0', '\r');
                if (!string.IsNullOrWhiteSpace(distro) && !WslDistributions.Contains(distro))
                {
                    WslDistributions.Add(distro);
                }
            }
        }

        internal static async Task<string> ReadDistributionListAsync(ProcessStartInfo startInfo, TimeSpan timeout)
        {
            try
            {
                using var process = Process.Start(startInfo);
                using var deadline = new CancellationTokenSource(timeout);
                var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
                try
                {
                    await process.WaitForExitAsync(deadline.Token);
                    var text = await output.WaitAsync(deadline.Token);
                    return process.ExitCode == 0 ? text : string.Empty;
                }
                catch (OperationCanceledException)
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1));
                    }
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.IOException or TimeoutException)
            {
                // Discovery is optional; the editable picker also works without WSL.
            }

            return string.Empty;
        }

        private static string ResolveHostPath() => PowerScriptsClient.ResolveHostPath() ?? string.Empty;

        private static MxcSupportSnapshot LoadMxcSupportFromHost()
        {
            string hostPath = ResolveHostPath();
            if (string.IsNullOrEmpty(hostPath))
            {
                return new MxcSupportSnapshot
                {
                    Reason = GetResourceString("PowerScripts_MxcSupportHostMissing"),
                };
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = hostPath,
                    Arguments = "mxc-support --json",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };

                using var process = Process.Start(psi);
                if (process is null)
                {
                    return new MxcSupportSnapshot { Reason = GetResourceString("PowerScripts_MxcSupportProbeStartFailed") };
                }

                var outputTask = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(15000))
                {
                    try
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    catch (InvalidOperationException)
                    {
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                    }

                    return new MxcSupportSnapshot { Reason = GetResourceString("PowerScripts_MxcSupportProbeFailed") };
                }

                string json = outputTask.GetAwaiter().GetResult();
                if (process.ExitCode != 0)
                {
                    return new MxcSupportSnapshot { Reason = GetResourceString("PowerScripts_MxcSupportProbeFailed") };
                }

                return JsonSerializer.Deserialize<MxcSupportSnapshot>(json, JsonOptions)
                    ?? new MxcSupportSnapshot { Reason = GetResourceString("PowerScripts_MxcSupportProbeNoResult") };
            }
            catch (Exception)
            {
                return new MxcSupportSnapshot { Reason = GetResourceString("PowerScripts_MxcSupportUnknown") };
            }
        }

        public static string GetResourceString(string resourceName) =>
            ResourceLoaderInstance.ResourceLoader.GetString(resourceName);

        private sealed class MxcSupportSnapshot
        {
            public bool IsSupported { get; set; }

            public bool DefaultEnabled { get; set; } = true;

            public string Reason { get; set; } = string.Empty;
        }

        private sealed class MxcConfigurationSnapshot
        {
            public bool Enabled { get; set; } = true;

            public string ExecutorPath { get; set; } = string.Empty;

            public List<string> DisabledPolicies { get; set; } = new();

            public bool RiskAccepted { get; set; }

            public SandboxAccessSettings Access { get; set; } = new();
        }
    }
}
