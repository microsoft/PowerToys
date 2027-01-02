// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using EnvironmentVariablesUILib.Helpers;
using EnvironmentVariablesUILib.Models;
using EnvironmentVariablesUILib.Telemetry;
using Microsoft.UI.Dispatching;

namespace EnvironmentVariablesUILib.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        private readonly IEnvironmentVariablesService _environmentVariablesService;

        private readonly Func<Action, bool> _enqueueRefresh;

        private readonly IEnvironmentVariablesEnvironment _environment;

        private readonly Func<Action, Task> _run;

        private readonly Func<Func<Task>, Task> _runAsync;

        public DefaultVariablesSet UserDefaultSet { get; private set; }

        public DefaultVariablesSet SystemDefaultSet { get; private set; }

        public VariablesSet DefaultVariables { get; private set; }

        [ObservableProperty]
        public partial ObservableCollection<ProfileVariablesSet> Profiles { get; set; }

        [ObservableProperty]
        public partial ObservableCollection<Variable> AppliedVariables { get; set; } = new ObservableCollection<Variable>();

        [ObservableProperty]
        public partial bool IsElevated { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsInfoBarButtonVisible))]
        public partial EnvironmentState EnvironmentState { get; set; }

        public bool IsInfoBarButtonVisible => EnvironmentState == EnvironmentState.EnvironmentMessageReceived;

        public ProfileVariablesSet AppliedProfile { get; set; }

        /// <summary>
        /// Gets a value indicating whether Group Policy disables the editor. When set, nothing is loaded or written.
        /// </summary>
        public bool IsDisabledByPolicy { get; }

        /// <summary>
        /// Gets a value indicating whether the host can restart elevated to allow editing system variables.
        /// </summary>
        public bool CanRequestElevation { get; }

        /// <summary>
        /// Gets a value indicating whether system variables can be edited, either because the process is
        /// elevated or because the host writes them through <see cref="IElevationHelper.WriteSystemVariable"/>.
        /// </summary>
        public bool CanWriteSystemVariables { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="MainViewModel"/> class.
        /// </summary>
        /// <param name="elevationHelper">Elevation state and optional elevation request. Defaults to the current process token when <see langword="null"/>.</param>
        /// <param name="environmentVariablesService">Profile storage.</param>
        /// <param name="logger">Optional logger.</param>
        /// <param name="telemetry">Optional telemetry sink.</param>
        public MainViewModel(IElevationHelper elevationHelper, IEnvironmentVariablesService environmentVariablesService, ILogger logger, ITelemetry telemetry)
            : this(elevationHelper, environmentVariablesService, logger, telemetry, EnvironmentVariablesPolicy.IsDisabled())
        {
        }

        internal MainViewModel(IElevationHelper elevationHelper, IEnvironmentVariablesService environmentVariablesService, ILogger logger, ITelemetry telemetry, bool isDisabledByPolicy)
            : this(elevationHelper, environmentVariablesService, logger, telemetry, WindowsEnvironmentVariablesEnvironment.Instance, isDisabledByPolicy)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="MainViewModel"/> class for a host that applies its own
        /// policy check and reads and writes the environment through its own <see cref="IEnvironmentVariablesEnvironment"/>.
        /// </summary>
        /// <param name="elevationHelper">Elevation state and optional elevation request. Defaults to the current process token when <see langword="null"/>.</param>
        /// <param name="environmentVariablesService">Profile storage.</param>
        /// <param name="logger">Optional logger.</param>
        /// <param name="telemetry">Optional telemetry sink.</param>
        /// <param name="environment">Registry, expansion and change notification. Use <see cref="WindowsEnvironmentVariablesEnvironment.Instance"/> for the real environment.</param>
        /// <param name="isDisabledByPolicy">When <see langword="true"/>, nothing is loaded or written.</param>
        public MainViewModel(IElevationHelper elevationHelper, IEnvironmentVariablesService environmentVariablesService, ILogger logger, ITelemetry telemetry, IEnvironmentVariablesEnvironment environment, bool isDisabledByPolicy)
            : this(
                elevationHelper,
                environmentVariablesService,
                logger,
                telemetry,
                CreateRefreshEnqueuer(),
                new DefaultVariablesSet(VariablesSet.UserGuid, ResourceLoaderInstance.ResourceLoader.GetString("User"), VariablesSetType.User),
                new DefaultVariablesSet(VariablesSet.SystemGuid, ResourceLoaderInstance.ResourceLoader.GetString("System"), VariablesSetType.System),
                new DefaultVariablesSet(Guid.NewGuid(), "DefaultVariables", VariablesSetType.User),
                environment ?? throw new ArgumentNullException(nameof(environment)),
                action => Task.Run(action),
                work => Task.Run(work),
                isDisabledByPolicy)
        {
        }

        internal MainViewModel(
            IElevationHelper elevationHelper,
            IEnvironmentVariablesService environmentVariablesService,
            ILogger logger,
            ITelemetry telemetry,
            Func<Action, bool> enqueueRefresh,
            DefaultVariablesSet userSet,
            DefaultVariablesSet systemSet,
            VariablesSet defaults,
            IEnvironmentVariablesEnvironment environment,
            Func<Action, Task> run,
            Func<Func<Task>, Task> runAsync,
            bool isDisabledByPolicy = false)
        {
            ArgumentNullException.ThrowIfNull(environmentVariablesService);

            _enqueueRefresh = enqueueRefresh;
            UserDefaultSet = userSet;
            SystemDefaultSet = systemSet;
            DefaultVariables = defaults;
            _environment = environment;
            _run = run;
            _runAsync = runAsync;
            _environmentVariablesService = environmentVariablesService;

            HostServices.Initialize(elevationHelper, logger, telemetry);

            IsDisabledByPolicy = isDisabledByPolicy;
            IsElevated = ElevationHelper.ElevationHelperInstance.IsElevated;
            CanWriteSystemVariables = ElevationHelper.ElevationHelperInstance.CanWriteSystemVariables;
            CanRequestElevation = !CanWriteSystemVariables && ElevationHelper.ElevationHelperInstance.CanRequestElevation;
        }

        internal void RequestElevation()
        {
            if (CanRequestElevation)
            {
                ElevationHelper.ElevationHelperInstance.RequestElevation();
            }
        }

        private static Func<Action, bool> CreateRefreshEnqueuer()
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            return action => queue.TryEnqueue(() => action());
        }

        private void LoadDefaultVariables()
        {
            // Re-reading updates the existing variables in place, so their rows are kept.
            EnvironmentVariablesHelper.GetVariables(EnvironmentVariableTarget.Machine, SystemDefaultSet, _environment);
            EnvironmentVariablesHelper.GetVariables(EnvironmentVariableTarget.User, UserDefaultSet, _environment);

            foreach (var variable in UserDefaultSet.Variables)
            {
                bool isAppliedFromProfile = false;
                if (AppliedProfile != null)
                {
                    // This check only drives the "applied from profile" UI state for an existing
                    // user variable. It intentionally uses a looser value comparison than
                    // EntriesEqual: if the current value differs from the profile only by casing,
                    // we still want to treat it as profile-applied for display purposes.
                    bool isDirectlyApplied = AppliedProfile.Variables.Any(x =>
                        EnvironmentVariableComparisonHelper.NamesEqual(x.Name, variable.Name)
                        && x.Values.Equals(variable.Values, StringComparison.OrdinalIgnoreCase));

                    // When a profile overrides an existing user variable, the original user entry
                    // is renamed to "<name>_PowerToys_<profileName>" and kept as a backup. Detect
                    // those renamed backup entries so they can also be marked as profile-applied.
                    bool isDisplacedToBackup = AppliedProfile.Variables.Any(x =>
                        EnvironmentVariableComparisonHelper.NamesEqual(
                            variable.Name,
                            EnvironmentVariablesHelper.GetBackupVariableName(x, AppliedProfile.Name)));

                    isAppliedFromProfile = isDirectlyApplied || isDisplacedToBackup;
                }

                variable.IsAppliedFromProfile = isAppliedFromProfile;
            }

            EnvironmentVariablesHelper.UpdateInPlace(DefaultVariables.Variables, UserDefaultSet.Variables.Concat(SystemDefaultSet.Variables).ToList());
        }

        public void LoadEnvironmentVariables()
        {
            if (IsDisabledByPolicy)
            {
                return;
            }

            LoadDefaultVariables();
            LoadProfiles();
            PopulateAppliedVariables();
        }

        private void LoadProfiles()
        {
            try
            {
                var profiles = _environmentVariablesService.ReadProfiles();
                foreach (var profile in profiles)
                {
                    profile.PropertyChanged += Profile_PropertyChanged;

                    foreach (var variable in profile.Variables)
                    {
                        variable.ParentType = VariablesSetType.Profile;
                    }
                }

                var appliedProfiles = profiles.Where(x => x.IsEnabled).ToList();
                if (appliedProfiles.Count > 0)
                {
                    var appliedProfile = appliedProfiles.First();
                    if (!appliedProfile.Valid)
                    {
                        EnvironmentState = EnvironmentState.ProfileNameInvalid;
                        appliedProfile.IsEnabled = false;
                    }
                    else if (!appliedProfile.IsApplicable(_environment))
                    {
                        EnvironmentState = EnvironmentState.ProfileNotApplicable;
                        appliedProfile.IsEnabled = false;
                    }
                    else if (appliedProfile.IsCorrectlyApplied(_environment))
                    {
                        AppliedProfile = appliedProfile;
                        EnvironmentState = EnvironmentState.Unchanged;
                    }
                    else
                    {
                        EnvironmentState = EnvironmentState.ChangedOnStartup;
                        appliedProfile.IsEnabled = false;
                    }
                }

                Profiles = new ObservableCollection<ProfileVariablesSet>(profiles);
            }
            catch (Exception ex)
            {
                // Show some error
                LoggerInstance.Logger.LogError("Failed to load profiles.json file", ex);

                Profiles = new ObservableCollection<ProfileVariablesSet>();
            }
        }

        private void PopulateAppliedVariables()
        {
            LoadDefaultVariables();

            var appliedVariables = BuildAppliedVariables(AppliedProfile, UserDefaultSet.Variables, SystemDefaultSet.Variables, _environment.ExpandEnvironmentVariables);
            if (AppliedVariables == null)
            {
                AppliedVariables = appliedVariables;
            }
            else
            {
                EnvironmentVariablesHelper.UpdateInPlace(AppliedVariables, appliedVariables);
            }
        }

        internal static ObservableCollection<Variable> BuildAppliedVariables(
            ProfileVariablesSet appliedProfile,
            IEnumerable<Variable> userVariables,
            IEnumerable<Variable> systemVariables,
            Func<string, string> expand)
        {
            var variables = new List<Variable>();
            if (appliedProfile != null)
            {
                variables = variables.Concat(appliedProfile.Variables.Select(x => new Variable(x.Name, expand(x.Values), VariablesSetType.Profile)).OrderBy(x => x.Name)).ToList();
            }

            // Variables are expanded to be shown in the applied variables section, so the user sees their actual values.
            variables = variables.Concat(userVariables.Select(x => new Variable(x.Name, expand(x.Values), VariablesSetType.User)).OrderBy(x => x.Name))
                                 .Concat(systemVariables.Select(x => new Variable(x.Name, expand(x.Values), VariablesSetType.System)).OrderBy(x => x.Name))
                                 .ToList();

            // Handle PATH variable - add USER value to the end of the SYSTEM value
            var profilePath = variables.FirstOrDefault(x =>
                EnvironmentVariableComparisonHelper.NamesEqual(x.Name, "PATH") &&
                x.ParentType == VariablesSetType.Profile);
            var userPath = variables.FirstOrDefault(x =>
                EnvironmentVariableComparisonHelper.NamesEqual(x.Name, "PATH") &&
                x.ParentType == VariablesSetType.User);
            var systemPath = variables.FirstOrDefault(x =>
                EnvironmentVariableComparisonHelper.NamesEqual(x.Name, "PATH") &&
                x.ParentType == VariablesSetType.System);

            if (systemPath != null)
            {
                var clone = systemPath.Clone();
                clone.ParentType = VariablesSetType.Path;

                if (userPath != null)
                {
                    clone.Values += ";" + userPath.Values;
                    variables.Remove(userPath);
                }

                if (profilePath != null)
                {
                    variables.Remove(profilePath);
                }

                variables.Insert(variables.IndexOf(systemPath), clone);
                variables.Remove(systemPath);
            }

            // NB: we treat names case-insensitively when authoring and flagging conflicts, but we
            // do not de-deupe loaded entries here because they may still contain multiple variables
            // whose names differ only by case, and the user still needs to review/delete each entry.
            var duplicates = EnvironmentVariableComparisonHelper.GetDuplicateNameGroups(
                variables.Where(x => !EnvironmentVariableComparisonHelper.NamesEqual(x.Name, "PATH")));
            foreach (var duplicate in duplicates)
            {
                var userVar = duplicate.ElementAt(0);
                var systemVar = duplicate.ElementAt(1);

                var clone = userVar.Clone();
                clone.ParentType = VariablesSetType.Duplicate;
                clone.Name = systemVar.Name;
                variables.Insert(variables.IndexOf(userVar), clone);
                variables.Remove(userVar);
                variables.Remove(systemVar);
            }

            variables = variables.OrderBy(x => x.ParentType).ToList();
            return new ObservableCollection<Variable>(variables);
        }

        internal void AddDefaultVariable(Variable variable, VariablesSetType type)
        {
            if (!EnvironmentVariablesHelper.SetVariable(variable, _environment))
            {
                return;
            }

            if (variable.Values != null)
            {
                variable.ValuesList = Variable.ValuesStringToValuesListItemCollection(variable.Values);
            }

            // PopulateAppliedVariables re-reads the sets, which sorts the new variable into place.
            if (type == VariablesSetType.User)
            {
                UserDefaultSet.Variables.Add(variable);
            }
            else if (type == VariablesSetType.System)
            {
                SystemDefaultSet.Variables.Add(variable);
            }

            PopulateAppliedVariables();
        }

        internal void EditVariable(Variable original, Variable edited, ProfileVariablesSet variablesSet)
        {
            bool propagateChange = variablesSet == null /* not a profile */ || variablesSet.Id.Equals(AppliedProfile?.Id);
            bool changed = original.Name != edited.Name || original.Values != edited.Values;
            if (changed)
            {
                var task = original.Update(edited, propagateChange, variablesSet, _environment, _run);
                task.ContinueWith(x =>
                {
                    _enqueueRefresh(() =>
                    {
                        PopulateAppliedVariables();
                    });
                });

                TelemetryInstance.Telemetry.LogEnvironmentVariablesVariableChangedEvent(original.ParentType);
                _ = _runAsync(SaveAsync);
            }
        }

        internal void AddProfile(ProfileVariablesSet profile)
        {
            profile.PropertyChanged += Profile_PropertyChanged;
            if (profile.IsEnabled)
            {
                UnsetAppliedProfile();
                SetAppliedProfile(profile);
            }

            Profiles.Add(profile);

            _ = _runAsync(SaveAsync);
        }

        internal void UpdateProfile(ProfileVariablesSet updatedProfile)
        {
            var existingProfile = Profiles.Where(x => x.Id == updatedProfile.Id).FirstOrDefault();
            if (existingProfile != null)
            {
                if (updatedProfile.IsEnabled)
                {
                    // Let's unset the profile before applying the update. Even if this one is the one that's currently set.
                    UnsetAppliedProfile();
                }

                existingProfile.Name = updatedProfile.Name;
                existingProfile.IsEnabled = updatedProfile.IsEnabled;
                existingProfile.Variables = updatedProfile.Variables;
            }

            _ = _runAsync(SaveAsync);
        }

        private async Task SaveAsync()
        {
            try
            {
                await _environmentVariablesService.WriteAsync(Profiles);
            }
            catch (Exception ex)
            {
                // Show some error
                LoggerInstance.Logger.LogError("Failed to save to profiles.json file", ex);
            }
        }

        private void Profile_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            var profile = sender as ProfileVariablesSet;

            if (profile != null)
            {
                if (e.PropertyName == nameof(ProfileVariablesSet.IsEnabled))
                {
                    if (profile.IsEnabled)
                    {
                        UnsetAppliedProfile();
                        SetAppliedProfile(profile);

                        TelemetryInstance.Telemetry.LogEnvironmentVariablesProfileEnabledEvent(true);
                    }
                    else
                    {
                        UnsetAppliedProfile();

                        TelemetryInstance.Telemetry.LogEnvironmentVariablesProfileEnabledEvent(false);
                    }
                }
            }

            _ = _runAsync(SaveAsync);
        }

        private void SetAppliedProfile(ProfileVariablesSet profile)
        {
            if (profile != null)
            {
                if (!profile.Valid)
                {
                    profile.PropertyChanged -= Profile_PropertyChanged;
                    profile.IsEnabled = false;
                    profile.PropertyChanged += Profile_PropertyChanged;

                    EnvironmentState = EnvironmentState.ProfileNameInvalid;

                    return;
                }

                if (!profile.IsApplicable(_environment))
                {
                    profile.PropertyChanged -= Profile_PropertyChanged;
                    profile.IsEnabled = false;
                    profile.PropertyChanged += Profile_PropertyChanged;

                    EnvironmentState = EnvironmentState.ProfileNotApplicable;

                    return;
                }
            }

            var task = profile.Apply(_environment, _run);
            task.ContinueWith((a) =>
            {
                _enqueueRefresh(() =>
                {
                    PopulateAppliedVariables();
                });
            });
            AppliedProfile = profile;
        }

        private void UnsetAppliedProfile()
        {
            if (AppliedProfile != null)
            {
                var appliedProfile = AppliedProfile;
                appliedProfile.PropertyChanged -= Profile_PropertyChanged;
                var task = AppliedProfile.UnApply(_environment, _run);
                task.ContinueWith((a) =>
                {
                    _enqueueRefresh(() =>
                    {
                        PopulateAppliedVariables();
                    });
                });
                AppliedProfile.IsEnabled = false;
                AppliedProfile = null;
                appliedProfile.PropertyChanged += Profile_PropertyChanged;
            }
        }

        internal void RemoveProfile(ProfileVariablesSet profile)
        {
            if (profile.IsEnabled)
            {
                UnsetAppliedProfile();
            }

            Profiles.Remove(profile);

            _ = _runAsync(SaveAsync);
        }

        internal void DeleteVariable(Variable variable, ProfileVariablesSet profile)
        {
            bool propagateChange = true;

            if (profile != null)
            {
                // Profile variable
                profile.Variables.Remove(variable);

                if (!profile.IsEnabled)
                {
                    propagateChange = false;
                }

                _ = _runAsync(SaveAsync);
            }
            else
            {
                if (variable.ParentType == VariablesSetType.User)
                {
                    UserDefaultSet.Variables.Remove(variable);
                }
                else if (variable.ParentType == VariablesSetType.System)
                {
                    SystemDefaultSet.Variables.Remove(variable);
                }
            }

            if (propagateChange)
            {
                var task = _run(() =>
                {
                    if (profile == null)
                    {
                        EnvironmentVariablesHelper.UnsetVariable(variable, _environment);
                    }
                    else
                    {
                        profile.UnapplyVariable(variable, _environment);
                    }
                });
                task.ContinueWith((a) =>
                {
                    _enqueueRefresh(() =>
                    {
                        PopulateAppliedVariables();
                    });
                });
            }
        }
    }
}
