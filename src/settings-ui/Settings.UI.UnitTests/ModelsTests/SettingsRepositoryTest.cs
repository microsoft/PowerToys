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

        [TestMethod]
        public void ReloadPreservesPendingEditsUntilPersistedAndThenAcceptsExternalChanges()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var path = Path.Combine(directory.FullName, "settings.json");
            var original = new PendingGeneralSettings();
            var latest = new PendingGeneralSettings { Theme = "light" };
            latest.Enabled.KeyboardManager = false;
            var settingsUtils = CreateSettingsUtils(path, original, () => latest);
            using var repository = SettingsRepository<PendingGeneralSettings>.GetInstance(settingsUtils.Object);
            repository.StopWatching();
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                original.Theme = "dark";
                original.Enabled.MouseJump = true;
                var enabled = original.Enabled;
                var shortcut = original.QuickAccessShortcut;
                shortcut.Code = 65;

                Assert.IsTrue(repository.ReloadSettings());

                Assert.AreEqual("dark", original.Theme, "An external reload must not replace an unacknowledged local edit.");
                Assert.IsTrue(original.Enabled.MouseJump);
                Assert.IsFalse(original.Enabled.KeyboardManager, "Unrelated external module changes must still refresh.");
                Assert.AreSame(enabled, original.Enabled);
                Assert.AreSame(shortcut, original.QuickAccessShortcut, "A pending object edit must retain its viewmodel reference.");

                latest = new PendingGeneralSettings { Theme = "dark" };
                latest.Enabled.MouseJump = true;
                latest.Enabled.KeyboardManager = false;
                latest.QuickAccessShortcut.Code = 65;
                Assert.IsTrue(repository.ReloadSettings(), "Runner persistence acknowledges the pending edits.");

                latest = new PendingGeneralSettings { Theme = "light" };
                latest.Enabled.MouseJump = false;
                Assert.IsTrue(repository.ReloadSettings());
                Assert.AreEqual("light", original.Theme);
                Assert.IsFalse(original.Enabled.MouseJump, "Acknowledged edits must not block later CLI changes.");
                Assert.AreSame(original, repository.SettingsConfig);
            }
            finally
            {
                repository.Dispose();
                directory.Delete(recursive: true);
            }
        }

        public class PendingGeneralSettings : GeneralSettings
        {
        }

        [TestMethod]
        public void OutgoingGeneralMessageDoesNotReplayUneditedModuleStates()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var path = Path.Combine(directory.FullName, "settings.json");
            var original = new OutgoingGeneralSettingsFixture();
            var settingsUtils = CreateSettingsUtils(path, original, () => new OutgoingGeneralSettingsFixture());
            using var repository = SettingsRepository<OutgoingGeneralSettingsFixture>.GetInstance(settingsUtils.Object);
            repository.StopWatching();
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                original.Enabled.MouseJump = true;
                var message = repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString());
                using var first = System.Text.Json.JsonDocument.Parse(message);
                var modules = first.RootElement.GetProperty("general").GetProperty("enabled");
                Assert.AreEqual(1, System.Linq.Enumerable.Count(modules.EnumerateObject()));
                Assert.IsTrue(modules.GetProperty("MouseJump").GetBoolean());

                // A later general-page edit must not replay the still-cached module list.
                original.Theme = "dark";
                message = repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString());
                using var second = System.Text.Json.JsonDocument.Parse(message);
                Assert.IsFalse(second.RootElement.GetProperty("general").TryGetProperty("enabled", out _));
                Assert.AreEqual("dark", second.RootElement.GetProperty("general").GetProperty("theme").GetString());

                // A user reverting an in-flight toggle must still send the new intent.
                original.Enabled.MouseJump = false;
                message = repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString());
                using var reverted = System.Text.Json.JsonDocument.Parse(message);
                Assert.IsFalse(reverted.RootElement.GetProperty("general").GetProperty("enabled").GetProperty("MouseJump").GetBoolean());

                original.Enabled.MouseJump = true;
                repository.PrepareGeneralSettingsMessage("{\"module_status\":{\"MouseJump\":true}}");
                message = repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString());
                using var afterModuleStatus = System.Text.Json.JsonDocument.Parse(message);
                Assert.IsFalse(afterModuleStatus.RootElement.GetProperty("general").TryGetProperty("enabled", out _));

                repository.PrepareGeneralSettingsMessage("{\"general\":{\"enabled\":{\"MouseJump\":true}}}");
                message = repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString());
                using var afterPartialGeneral = System.Text.Json.JsonDocument.Parse(message);
                Assert.IsFalse(afterPartialGeneral.RootElement.GetProperty("general").TryGetProperty("enabled", out _));
            }
            finally
            {
                repository.Dispose();
                directory.Delete(recursive: true);
            }
        }

        public class OutgoingGeneralSettingsFixture : GeneralSettings
        {
        }

        [TestMethod]
        public void ReloadDoesNotMarkDelayedModuleDisableAsSent()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var path = Path.Combine(directory.FullName, "settings.json");
            var original = new DelayedReloadSettings();
            original.Enabled.MouseWithoutBorders = true;
            var latest = new DelayedReloadSettings();
            latest.Enabled.MouseWithoutBorders = true;
            latest.Enabled.KeyboardManager = false;
            var settingsUtils = CreateSettingsUtils(path, original, () => latest);
            using var repository = SettingsRepository<DelayedReloadSettings>.GetInstance(settingsUtils.Object);
            repository.StopWatching();
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                original.Enabled.MouseWithoutBorders = false;
                Assert.IsTrue(repository.ReloadSettings());
                Assert.IsTrue(repository.ReloadSettings(), "Repeated unrelated saves must not acknowledge a delayed disable.");

                var message = repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString());
                using var pending = System.Text.Json.JsonDocument.Parse(message);
                var modules = pending.RootElement.GetProperty("general").GetProperty("enabled");
                Assert.AreEqual(1, System.Linq.Enumerable.Count(modules.EnumerateObject()));
                Assert.IsFalse(modules.GetProperty("MouseWithoutBorders").GetBoolean());

                latest.Enabled.MouseWithoutBorders = false;
                Assert.IsTrue(repository.ReloadSettings());
                latest.Enabled.MouseWithoutBorders = true;
                Assert.IsTrue(repository.ReloadSettings());
                Assert.IsTrue(original.Enabled.MouseWithoutBorders, "Acknowledged edits must permit later external changes.");
                message = repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString());
                using var refreshed = System.Text.Json.JsonDocument.Parse(message);
                Assert.IsFalse(refreshed.RootElement.GetProperty("general").TryGetProperty("enabled", out _));
            }
            finally
            {
                repository.Dispose();
                directory.Delete(recursive: true);
            }
        }

        [TestMethod]
        public void SingleModuleMessageDoesNotMarkOtherPendingEditsAsSent()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var path = Path.Combine(directory.FullName, "settings.json");
            var original = new DelayedModuleSettings();
            original.Enabled.MouseWithoutBorders = true;
            var settingsUtils = CreateSettingsUtils(path, original, () => new DelayedModuleSettings());
            using var repository = SettingsRepository<DelayedModuleSettings>.GetInstance(settingsUtils.Object);
            repository.StopWatching();
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                original.Enabled.MouseWithoutBorders = false;
                original.Enabled.MouseJump = true;
                const string singleModuleMessage = "{\"module_status\":{\"MouseJump\":true}}";
                Assert.AreEqual(singleModuleMessage, repository.PrepareGeneralSettingsMessage(singleModuleMessage));

                var message = repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString());
                using var pending = System.Text.Json.JsonDocument.Parse(message);
                var modules = pending.RootElement.GetProperty("general").GetProperty("enabled");
                Assert.AreEqual(1, System.Linq.Enumerable.Count(modules.EnumerateObject()));
                Assert.IsFalse(modules.GetProperty("MouseWithoutBorders").GetBoolean());
            }
            finally
            {
                repository.Dispose();
                directory.Delete(recursive: true);
            }
        }

        [TestMethod]
        public void SingleModuleMessageTracksPayloadWithoutChangingDiskSnapshot()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var path = Path.Combine(directory.FullName, "settings.json");
            var original = new ModulePayloadSettings();
            var latest = new ModulePayloadSettings();
            latest.Enabled.MouseJump = true;
            var settingsUtils = CreateSettingsUtils(path, original, () => latest);
            using var repository = SettingsRepository<ModulePayloadSettings>.GetInstance(settingsUtils.Object);
            repository.StopWatching();
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                repository.PrepareGeneralSettingsMessage("{\"module_status\":{\"MouseJump\":true}}");
                var message = repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString());
                using var reverted = System.Text.Json.JsonDocument.Parse(message);
                Assert.IsFalse(
                    reverted.RootElement.GetProperty("general").GetProperty("enabled").GetProperty("MouseJump").GetBoolean(),
                    "The baseline must reflect the transmitted value, not the current cached value.");

                Assert.IsTrue(repository.ReloadSettings());
                Assert.IsTrue(original.Enabled.MouseJump, "Sending a message must not mutate the previous disk snapshot.");
            }
            finally
            {
                repository.Dispose();
                directory.Delete(recursive: true);
            }
        }

        [TestMethod]
        public void ReloadPreservesUnsentRevertWhileEarlierToggleIsAcknowledged()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var path = Path.Combine(directory.FullName, "settings.json");
            var original = new RevertedModuleSettings();
            var latest = new RevertedModuleSettings();
            latest.Enabled.MouseJump = true;
            var settingsUtils = CreateSettingsUtils(path, original, () => latest);
            using var repository = SettingsRepository<RevertedModuleSettings>.GetInstance(settingsUtils.Object);
            repository.StopWatching();
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                original.Enabled.MouseJump = true;
                repository.PrepareGeneralSettingsMessage("{\"module_status\":{\"MouseJump\":true}}");
                original.Enabled.MouseJump = false;

                Assert.IsTrue(repository.ReloadSettings());
                Assert.IsFalse(original.Enabled.MouseJump, "Acknowledging an earlier toggle must not overwrite an unsent revert.");
                var message = repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString());
                using var reverted = System.Text.Json.JsonDocument.Parse(message);
                Assert.IsFalse(reverted.RootElement.GetProperty("general").GetProperty("enabled").GetProperty("MouseJump").GetBoolean());
            }
            finally
            {
                repository.Dispose();
                directory.Delete(recursive: true);
            }
        }

        public class DelayedReloadSettings : GeneralSettings
        {
        }

        public class DelayedModuleSettings : GeneralSettings
        {
        }

        public class ModulePayloadSettings : GeneralSettings
        {
        }

        public class RevertedModuleSettings : GeneralSettings
        {
        }

        public class QueuedGeneralSettings : GeneralSettings
        {
        }

        public class RetriedGeneralSettings : GeneralSettings
        {
        }
    }
}
