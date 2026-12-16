// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;

namespace PowerToys.LockingProcessFinder
{
    /// <summary>
    /// A process that holds a handle to, or has loaded a module from, one or more of the searched paths.
    /// </summary>
    public sealed class LockingProcess
    {
        public LockingProcess(string name, uint pid, string user, IReadOnlyList<string> files)
        {
            Name = name;
            Pid = pid;
            User = user;
            Files = files;
        }

        /// <summary>Gets the process image name, for example <c>notepad.exe</c>.</summary>
        public string Name { get; }

        /// <summary>Gets the process id.</summary>
        public uint Pid { get; }

        /// <summary>Gets the name of the account that runs the process, or an empty string if it couldn't be read.</summary>
        public string User { get; }

        /// <summary>Gets the searched paths, or the files under searched directories, that the process holds.</summary>
        public IReadOnlyList<string> Files { get; }
    }
}
