// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using EnvironmentVariablesUILib.Helpers;

namespace EnvironmentVariablesUILib.Models
{
    [WinRT.GeneratedBindableCustomProperty]
    public partial class Variable : ObservableObject, IJsonOnDeserialized
    {
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Valid))]
        [NotifyPropertyChangedFor(nameof(ShowAsList))]
        [NotifyPropertyChangedFor(nameof(IsPath))]
        public partial string Name { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Valid))]
        public partial string Values { get; set; }

        [ObservableProperty]
        public partial bool ApplyToSystem { get; set; }

        // Marks a default-set variable that an applied profile overrides, so the UI can disable editing.
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsEditable))]
        [JsonIgnore]
        public partial bool IsAppliedFromProfile { get; set; }

        [JsonIgnore]
        public bool IsEditable
        {
            get
            {
                return (ParentType != VariablesSetType.System || ElevationHelper.ElevationHelperInstance.CanWriteSystemVariables) && !IsAppliedFromProfile;
            }
        }

        [JsonIgnore]
        public VariablesSetType ParentType { get; set; }

        [ObservableProperty]
        [JsonIgnore]
        public partial ObservableCollection<ValuesListItem> ValuesList { get; set; }

        [JsonIgnore]
        public bool Valid => Validate();

        [JsonIgnore]
        public bool ShowAsList => IsList();

        [JsonIgnore]
        public bool IsPath => string.Equals(Name, "PATH", StringComparison.OrdinalIgnoreCase);

        private bool IsList()
        {
            List<string> listVariables = new()
            {
                "_NT_ALT_SYMBOL_PATH",
                "_NT_SYMBOL_PATH",
                "_NT_SYMCACHE_PATH",
                "PATH",
                "PATHEXT",
                "PSMODULEPATH",
            };

            foreach (var name in listVariables)
            {
                if (string.Equals(Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public void OnDeserialized()
        {
            // No need to save ValuesList to the Json, so we are generating it after deserializing
            ValuesList = ValuesStringToValuesListItemCollection(Values);
        }

        public Variable()
        {
        }

        public Variable(string name, string values, VariablesSetType parentType)
        {
            Name = name;
            Values = values;
            ParentType = parentType;

            ValuesList = ValuesStringToValuesListItemCollection(Values);
        }

        internal static ObservableCollection<ValuesListItem> ValuesStringToValuesListItemCollection(string values)
        {
            return new ObservableCollection<ValuesListItem>(values.Split(';').Select(x => new ValuesListItem { Text = x }));
        }

        internal Task Update(Variable edited, bool propagateChange, ProfileVariablesSet parentProfile)
        {
            return Update(edited, propagateChange, parentProfile, WindowsEnvironmentVariablesEnvironment.Instance, action => Task.Run(action));
        }

        internal Task Update(Variable edited, bool propagateChange, ProfileVariablesSet parentProfile, IEnvironmentVariablesEnvironment environment, Func<Action, Task> run)
        {
            bool nameChanged = Name != edited.Name;

            var clone = this.Clone();

            // Update state
            Name = edited.Name;
            Values = edited.Values;

            ValuesList = ValuesStringToValuesListItemCollection(Values);

            return run(() =>
            {
                // Apply changes
                if (propagateChange)
                {
                    if (nameChanged)
                    {
                        if (!EnvironmentVariablesHelper.UnsetVariable(clone, environment))
                        {
                            LoggerInstance.Logger.LogError("Failed to unset original variable.");
                        }

                        if (parentProfile != null)
                        {
                            var backupName = EnvironmentVariablesHelper.GetBackupVariableName(clone, parentProfile.Name);

                            // Get backup variable if it exist
                            var backupVariable = EnvironmentVariablesHelper.GetExisting(backupName, environment);
                            if (backupVariable != null)
                            {
                                var variableToRestore = new Variable(clone.Name, backupVariable.Values, backupVariable.ParentType);

                                if (!EnvironmentVariablesHelper.UnsetBackupVariableWithoutNotify(backupVariable, environment))
                                {
                                    LoggerInstance.Logger.LogError("Failed to unset backup variable.");
                                }

                                if (!EnvironmentVariablesHelper.SetProfileVariableWithoutNotify(variableToRestore, environment))
                                {
                                    LoggerInstance.Logger.LogError("Failed to restore backup variable.");
                                }
                            }
                        }
                    }

                    // Get existing variable with the same name if it exist
                    var variableToOverride = EnvironmentVariablesHelper.GetExisting(Name, environment);

                    // It exists. Rename it to preserve it.
                    if (variableToOverride != null && variableToOverride.ParentType == VariablesSetType.User && parentProfile != null)
                    {
                        // Gets which name the backup variable should have.
                        variableToOverride.Name = EnvironmentVariablesHelper.GetBackupVariableName(variableToOverride, parentProfile.Name);

                        // Only create a backup variable if there's not one already, to avoid overriding. (solves Path nuking errors, for example, after editing path on an enabled profile)
                        if (EnvironmentVariablesHelper.GetExisting(variableToOverride.Name, environment) == null)
                        {
                            // Backup the variable
                            if (!EnvironmentVariablesHelper.SetBackupVariableWithoutNotify(variableToOverride, environment))
                            {
                                LoggerInstance.Logger.LogError("Failed to set backup variable.");
                            }
                        }
                    }

                    if (!EnvironmentVariablesHelper.SetVariable(this, environment))
                    {
                        LoggerInstance.Logger.LogError("Failed to set new variable.");
                    }
                }
            });
        }

        /// <summary>
        /// Takes the value of <paramref name="other"/>, a re-read copy of this variable, so its row is kept.
        /// </summary>
        internal void UpdateValuesFrom(Variable other)
        {
            if (ReferenceEquals(this, other) || string.Equals(Values, other.Values, StringComparison.Ordinal))
            {
                return;
            }

            Values = other.Values;
            ValuesList = ValuesStringToValuesListItemCollection(Values);
        }

        internal Variable Clone(bool profile = false)
        {
            return new Variable
            {
                Name = Name,
                Values = Values,
                ParentType = profile ? VariablesSetType.Profile : ParentType,
                ValuesList = ValuesStringToValuesListItemCollection(Values),
            };
        }

        public bool Validate()
        {
            return EnvironmentVariablesHelper.TryValidateVariable(Name, Values, out _);
        }
    }
}
