// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.Win32;

namespace EnvironmentVariablesUILib.Helpers
{
    public interface IElevationHelper
    {
        bool IsElevated { get; }

        /// <summary>
        /// Gets a value indicating whether the host can restart elevated so system variables can be edited.
        /// </summary>
        bool CanRequestElevation => false;

        /// <summary>
        /// Asks the host to restart elevated. Called only when <see cref="CanRequestElevation"/> is <see langword="true"/>.
        /// </summary>
        void RequestElevation()
        {
        }

        /// <summary>
        /// Gets a value indicating whether system variables can be edited. Defaults to <see cref="IsElevated"/>.
        /// A host that is not elevated returns <see langword="true"/> when it writes system variables itself
        /// through <see cref="WriteSystemVariable"/>.
        /// </summary>
        bool CanWriteSystemVariables => IsElevated;

        /// <summary>
        /// Writes a system variable for a host that is not elevated, for example through its own elevated helper.
        /// Called instead of writing the registry when <see cref="IsElevated"/> is <see langword="false"/> and
        /// <see cref="CanWriteSystemVariables"/> is <see langword="true"/>. The editor validates the variable
        /// before the call and broadcasts the environment change after it.
        /// </summary>
        /// <param name="name">The variable name.</param>
        /// <param name="value">The value, or <see langword="null"/> to delete the variable.</param>
        /// <param name="kind"><see cref="RegistryValueKind.ExpandString"/> when the value contains '%', otherwise <see cref="RegistryValueKind.String"/>.</param>
        /// <returns><see langword="true"/> if the variable was written.</returns>
        bool WriteSystemVariable(string name, string value, RegistryValueKind kind) => false;
    }
}
