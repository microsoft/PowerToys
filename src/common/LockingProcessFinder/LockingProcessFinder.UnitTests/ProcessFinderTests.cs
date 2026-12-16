// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerToys.LockingProcessFinder;

namespace LockingProcessFinder.UnitTests
{
    [TestClass]
    public sealed class ProcessFinderTests
    {
        private string _directory = string.Empty;

        [TestInitialize]
        public void Initialize()
        {
            _directory = Path.Combine(Path.GetTempPath(), "LockingProcessFinderTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_directory, "nested"));
        }

        [TestCleanup]
        public void Cleanup()
        {
            Directory.Delete(_directory, recursive: true);
        }

        [TestMethod]
        public void FindsCurrentProcessHoldingFile()
        {
            string file = Path.Combine(_directory, "held.txt");
            using var stream = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

            var process = FindCurrentProcess([file]);

            Assert.IsNotNull(process, "The current process holds the file, so it must be reported.");
            CollectionAssert.Contains(process.Files.ToList(), file);
            Assert.IsFalse(string.IsNullOrEmpty(process.Name));
        }

        [TestMethod]
        public void SearchesDirectoriesRecursively()
        {
            string file = Path.Combine(_directory, "nested", "held.txt");
            using var stream = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

            var process = FindCurrentProcess([_directory]);

            Assert.IsNotNull(process, "A file held under a searched directory must be reported.");
            CollectionAssert.Contains(process.Files.ToList(), file);
        }

        [TestMethod]
        public void DoesNotReportFilesThatAreNotHeld()
        {
            string file = Path.Combine(_directory, "released.txt");
            File.WriteAllText(file, "x");

            Assert.IsNull(FindCurrentProcess([file]));
        }

        [TestMethod]
        public void ReturnsNothingForNoPaths()
        {
            Assert.AreEqual(0, ProcessFinder.FindProcessesRecursive([]).Count);
        }

        [TestMethod]
        public void RejectsNullPaths()
        {
            Assert.ThrowsExactly<ArgumentNullException>(() => ProcessFinder.FindProcessesRecursive(null!));
        }

        [TestMethod]
        public void PidToFullPathReturnsCurrentExecutable()
        {
            string path = ProcessFinder.PidToFullPath((uint)Environment.ProcessId);

            // Compare by name and existence: the kernel reports the resolved path, which differs from
            // Environment.ProcessPath when the process was started through a SUBST drive or a junction.
            Assert.IsTrue(File.Exists(path), $"{path} should exist.");
            Assert.IsTrue(string.Equals(Path.GetFileName(Environment.ProcessPath), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase), $"Expected {Environment.ProcessPath}, got {path}.");
        }

        [TestMethod]
        public void PidToFullPathReturnsEmptyForUnknownProcess()
        {
            // Process ids are multiples of four, so this one never exists.
            Assert.AreEqual(string.Empty, ProcessFinder.PidToFullPath(uint.MaxValue - 2));
        }

        private static LockingProcess? FindCurrentProcess(string[] paths)
        {
            return ProcessFinder.FindProcessesRecursive(paths).FirstOrDefault(p => p.Pid == (uint)Environment.ProcessId);
        }
    }
}
