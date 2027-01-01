// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// The files mapped into a process: every DLL the loader brought in plus everything the runtime
    /// mapped by itself (managed assemblies, data files). This is what a cold start has to read.
    /// </summary>
    internal sealed unsafe class MappedFiles
    {
        /// <summary>Gets the number of distinct files mapped into the process.</summary>
        internal int TotalCount { get; private set; }

        /// <summary>Gets the number of mapped files that live in the application's own folder tree.</summary>
        internal int ApplicationCount { get; private set; }

        /// <summary>Gets the size on disk of the mapped files in the application's own folder tree.</summary>
        internal long ApplicationBytes { get; private set; }

        /// <summary>Gets the names of the mapped application files, largest first.</summary>
        internal List<string> ApplicationFiles { get; } = new List<string>();

        internal static MappedFiles Capture(nint process, string applicationDirectory)
        {
            HashSet<string> devicePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            char* name = stackalloc char[1024];
            nint address = 0;
            nint lastAllocation = -1;
            Native.MEMORY_BASIC_INFORMATION region;

            while (Native.VirtualQueryEx(process, address, &region, (nuint)sizeof(Native.MEMORY_BASIC_INFORMATION)) != 0)
            {
                bool fileBacked = region.Type == Native.MemImage || region.Type == Native.MemMapped;
                if (fileBacked && region.State == Native.MemCommit && region.AllocationBase != lastAllocation)
                {
                    lastAllocation = region.AllocationBase;
                    uint length = Native.GetMappedFileNameW(process, region.BaseAddress, name, 1024);
                    if (length > 0)
                    {
                        devicePaths.Add(new string(name, 0, (int)length));
                    }
                }

                long next = (long)region.BaseAddress + (long)region.RegionSize;
                if (next <= (long)address)
                {
                    break;
                }

                address = (nint)next;
            }

            MappedFiles result = new MappedFiles { TotalCount = devicePaths.Count };
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(applicationDirectory)) + Path.DirectorySeparatorChar;
            List<KeyValuePair<string, long>> applicationFiles = new List<KeyValuePair<string, long>>();
            foreach (string devicePath in devicePaths)
            {
                string? path = DevicePathMapper.ToDosPath(devicePath);
                if (path is null || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                long size = 0;
                try
                {
                    size = new FileInfo(path).Length;
                }
                catch (IOException)
                {
                }

                applicationFiles.Add(new KeyValuePair<string, long>(path.Substring(root.Length), size));
            }

            applicationFiles.Sort((a, b) => b.Value.CompareTo(a.Value));
            foreach (KeyValuePair<string, long> file in applicationFiles)
            {
                result.ApplicationCount++;
                result.ApplicationBytes += file.Value;
                result.ApplicationFiles.Add(file.Key);
            }

            return result;
        }
    }
}
