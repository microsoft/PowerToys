// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.UnitTests.Mocks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CommonLibTest
{
    [TestClass]
    public class SettingsRepositoryTest
    {
        private static Task<SettingsRepository<GeneralSettings>> GetSettingsRepository(SettingsUtils settingsUtils)
        {
            return Task.Run(() =>
            {
                return SettingsRepository<GeneralSettings>.GetInstance(settingsUtils);
            });
        }

        [TestMethod]
        public void SettingsRepositoryInstanceWhenCalledMustReturnSameObject()
        {
            // The singleton class Settings Repository must always have a single instance
            var mockSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<GeneralSettings>();

            // Arrange and Act
            SettingsRepository<GeneralSettings> firstInstance = SettingsRepository<GeneralSettings>.GetInstance(mockSettingsUtils.Object);
            SettingsRepository<GeneralSettings> secondInstance = SettingsRepository<GeneralSettings>.GetInstance(mockSettingsUtils.Object);

            // Assert
            Assert.IsTrue(object.ReferenceEquals(firstInstance, secondInstance));
        }

        [TestMethod]
        public void SettingsRepositoryInstanceMustBeTheSameAcrossThreads()
        {
            // Multiple tasks try to access and initialize the settings repository class, however they must all access the same settings Repository object.

            // Arrange
            var mockSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<GeneralSettings>();
            List<Task<SettingsRepository<GeneralSettings>>> settingsRepoTasks = new List<Task<SettingsRepository<GeneralSettings>>>();
            int numberOfTasks = 100;

            for (int i = 0; i < numberOfTasks; i++)
            {
                settingsRepoTasks.Add(GetSettingsRepository(mockSettingsUtils.Object));
            }

            // Act
            Task.WaitAll(settingsRepoTasks.ToArray());

            // Assert
            for (int i = 0; i < numberOfTasks - 1; i++)
            {
                Assert.IsTrue(object.ReferenceEquals(settingsRepoTasks[i].Result, settingsRepoTasks[i + 1].Result));
            }
        }

        [TestMethod]
        public void GeneralSettingsRefreshPreservesViewModelReferenceAndNotifications()
        {
            var mockSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<GeneralSettings>();
            var repository = SettingsRepository<GeneralSettings>.GetInstance(mockSettingsUtils.Object);
            var original = repository.SettingsConfig;
            var notifications = 0;
            original.AddEnabledModuleChangeNotification(() => notifications++);
            var updated = new GeneralSettings { Theme = "dark", DashboardSortOrder = DashboardSortOrder.ByStatus };
            updated.Enabled.FancyZones = false;

            repository.SettingsConfig = updated;

            Assert.AreSame(original, repository.SettingsConfig);
            Assert.IsFalse(original.Enabled.FancyZones);
            Assert.AreEqual("dark", original.Theme);
            Assert.AreEqual(DashboardSortOrder.ByStatus, original.DashboardSortOrder);
            original.Enabled.FancyZones = true;
            Assert.AreEqual(1, notifications);
        }

        [TestMethod]
        public void WatcherReadsFreshSettingsOnUiThreadAfterAtomicReplacement()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var settingsPath = Path.Combine(directory.FullName, "settings.json");
            File.WriteAllText(settingsPath, "{}");
            var queue = new ConcurrentQueue<Action>();
            using var queued = new AutoResetEvent(false);
            var original = new QueuedGeneralSettings { IsElevated = true, IsAdmin = true, SystemTheme = "dark" };
            var latest = new QueuedGeneralSettings();
            latest.Enabled.FancyZones = false;
            var reads = 0;
            var settingsUtils = CreateSettingsUtils(settingsPath, original, () =>
            {
                reads++;
                return latest;
            });
            var repository = SettingsRepository<QueuedGeneralSettings>.GetInstance(settingsUtils.Object);
            repository.SetReloadDispatcher(action =>
            {
                queue.Enqueue(action);
                queued.Set();
                return true;
            });
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                var notifications = 0;
                original.AddEnabledModuleChangeNotification(() => notifications++);
                var notificationThread = 0;
                repository.SettingsChanged += _ => notificationThread = Environment.CurrentManagedThreadId;

                var temporaryPath = Path.Combine(directory.FullName, "replacement.json");
                File.WriteAllText(temporaryPath, "{}");
                File.Move(temporaryPath, settingsPath, overwrite: true);
                Assert.IsTrue(queued.WaitOne(TimeSpan.FromSeconds(5)), "Atomic replacement must trigger a reload.");
                Assert.AreEqual(0, reads, "The watcher must not read or mutate shared settings on its worker.");
                Assert.IsTrue(original.Enabled.FancyZones);

                // An edit saved while the earlier invalidation is queued must win.
                var editedState = !original.Enabled.MouseJump;
                original.Enabled.MouseJump = editedState;
                latest = new QueuedGeneralSettings { Theme = "light" };
                latest.Enabled.MouseJump = editedState;
                latest.Enabled.KeyboardManager = false;
                File.WriteAllText(settingsPath, "{}");
                while (queue.TryDequeue(out var action))
                {
                    action();
                }

                Assert.AreSame(original, repository.SettingsConfig);
                Assert.IsTrue(original.Enabled.FancyZones, "Do not apply the older snapshot from before dispatch.");
                Assert.IsFalse(original.Enabled.KeyboardManager);
                Assert.AreEqual(editedState, original.Enabled.MouseJump);
                Assert.AreEqual("light", original.Theme);
                Assert.IsTrue(original.IsElevated);
                Assert.IsTrue(original.IsAdmin);
                Assert.AreEqual("dark", original.SystemTheme);
                Assert.AreEqual(Environment.CurrentManagedThreadId, notificationThread);
                Assert.AreEqual(0, notifications);
                original.Enabled.FancyZones = false;
                Assert.AreEqual(1, notifications, "A refresh must retain the enabled-module callback.");
            }
            finally
            {
                repository.Dispose();
                Thread.Sleep(150);
                directory.Delete(recursive: true);
            }
        }

        [TestMethod]
        public void DispatchedWatcherRetriesReadFailuresWithoutChangingSharedSettings()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var settingsPath = Path.Combine(directory.FullName, "settings.json");
            File.WriteAllText(settingsPath, "{}");
            var queue = new ConcurrentQueue<Action>();
            using var queued = new AutoResetEvent(false);
            var original = new RetriedGeneralSettings();
            var latest = new RetriedGeneralSettings { Theme = "dark" };
            var reads = 0;
            var settingsUtils = CreateSettingsUtils(settingsPath, original, () =>
            {
                if (++reads == 1)
                {
                    throw new IOException("Injected in-progress save");
                }

                return latest;
            });
            var repository = SettingsRepository<RetriedGeneralSettings>.GetInstance(settingsUtils.Object);
            repository.SetReloadDispatcher(action =>
            {
                queue.Enqueue(action);
                queued.Set();
                return true;
            });
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                File.SetLastWriteTimeUtc(settingsPath, DateTime.UtcNow.AddSeconds(1));
                Assert.IsTrue(queued.WaitOne(TimeSpan.FromSeconds(5)));
                Assert.IsTrue(queue.TryDequeue(out var first));
                first();
                Assert.AreEqual("system", original.Theme);
                Assert.IsTrue(queued.WaitOne(TimeSpan.FromSeconds(5)), "A failed dispatched read must be retried.");
                Assert.IsTrue(queue.TryDequeue(out var retry));
                retry();
                Assert.AreEqual(2, reads);
                Assert.AreEqual("dark", original.Theme);
                Assert.AreSame(original, repository.SettingsConfig);
            }
            finally
            {
                repository.Dispose();
                Thread.Sleep(150);
                directory.Delete(recursive: true);
            }
        }

        private static Mock<SettingsUtils> CreateSettingsUtils<T>(string settingsPath, T original, Func<T> read)
            where T : class, ISettingsConfig, new()
        {
            var fileSystem = new FileSystem();
            var path = new Mock<IPath>();
            path.Setup(p => p.Combine(It.IsAny<string>(), It.IsAny<string>())).Returns(settingsPath);
            var settingsUtils = new Mock<SettingsUtils>(fileSystem.File, new SettingPath(fileSystem.Directory, path.Object), null);
            settingsUtils.Setup(s => s.GetSettingsOrDefault<T>(It.IsAny<string>(), It.IsAny<string>())).Returns(original);
            settingsUtils.Setup(s => s.GetSettings<T>(It.IsAny<string>(), It.IsAny<string>())).Returns(read);
            return settingsUtils;
        }

        public class QueuedGeneralSettings : GeneralSettings
        {
        }

        public class RetriedGeneralSettings : GeneralSettings
        {
        }
    }
}
