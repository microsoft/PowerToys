// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.UnitTests.Mocks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CommonLibTest
{
    [TestClass]
    public class SettingsRepositoryTest
    {
        [TestMethod]
        public void WslPathDefaultsOffForOldSettingsAndUsesTheRunnerKeyInIpc()
        {
            var settings = JsonSerializer.Deserialize(
                """{"enabled":{"File Locksmith":false}}""",
                SettingsSerializationContext.Default.GeneralSettings);
            Assert.IsNotNull(settings);
            Assert.IsFalse(ModuleHelper.GetIsModuleEnabled(settings, ModuleType.WslPath));

            ModuleHelper.SetIsModuleEnabled(settings, ModuleType.WslPath, true);
            using var message = JsonDocument.Parse(new OutGoingGeneralSettings(settings).ToString());
            var enabled = message.RootElement.GetProperty("general").GetProperty("enabled");

            Assert.IsTrue(enabled.GetProperty("WslPath").GetBoolean());
            Assert.IsFalse(enabled.GetProperty("File Locksmith").GetBoolean());
        }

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
            var mockSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ReferenceGeneralSettings>();
            using var repository = SettingsRepository<ReferenceGeneralSettings>.GetInstance(mockSettingsUtils.Object);
            var original = repository.SettingsConfig;
            var notifications = 0;
            original.AddEnabledModuleChangeNotification(() => notifications++);
            var updated = new ReferenceGeneralSettings { Theme = "dark", DashboardSortOrder = DashboardSortOrder.ByStatus };
            updated.Enabled.FancyZones = false;

            repository.SettingsConfig = updated;

            Assert.AreSame(original, repository.SettingsConfig);
            Assert.IsFalse(original.Enabled.FancyZones);
            Assert.AreEqual("dark", original.Theme);
            Assert.AreEqual(DashboardSortOrder.ByStatus, original.DashboardSortOrder);
            original.Enabled.FancyZones = true;
            Assert.AreEqual(1, notifications);
        }

        public class ReferenceGeneralSettings : GeneralSettings
        {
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
            var readThread = 0;
            var settingsUtils = CreateSettingsUtils(settingsPath, original, () =>
            {
                reads++;
                readThread = Environment.CurrentManagedThreadId;
                return latest;
            });
            var repository = SettingsRepository<QueuedGeneralSettings>.InitializeWithReloadDispatcher(settingsUtils.Object, action =>
            {
                queue.Enqueue(action);
                queued.Set();
                return true;
            });
            try
            {
                Assert.AreSame(repository, SettingsRepository<QueuedGeneralSettings>.GetInstance(settingsUtils.Object));
                Assert.AreSame(original, repository.SettingsConfig);
                var notifications = 0;
                original.AddEnabledModuleChangeNotification(() => notifications++);

                // A file change can arrive before the UI subscribes to repository notifications.
                var temporaryPath = Path.Combine(directory.FullName, "replacement.json");
                File.WriteAllText(temporaryPath, "{}");
                File.Move(temporaryPath, settingsPath, overwrite: true);
                Assert.IsTrue(queued.WaitOne(TimeSpan.FromSeconds(5)), "Atomic replacement must trigger a reload.");
                Assert.AreEqual(0, reads, "The watcher must not read or mutate shared settings on its worker.");
                Assert.IsTrue(original.Enabled.FancyZones);

                var notificationThread = 0;
                repository.SettingsChanged += _ => notificationThread = Environment.CurrentManagedThreadId;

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
                Assert.AreEqual(Environment.CurrentManagedThreadId, readThread);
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
            var repository = SettingsRepository<RetriedGeneralSettings>.InitializeWithReloadDispatcher(settingsUtils.Object, action =>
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

        [TestMethod]
        public void ReloadDispatcherCannotBeBoundAfterRepositoryCreation()
        {
            var directory = Directory.CreateTempSubdirectory("powertoys-settings-repository-");
            try
            {
                var settingsPath = Path.Combine(directory.FullName, "settings.json");
                var original = new UndispatchedGeneralSettings();
                var settingsUtils = CreateSettingsUtils(settingsPath, original, () => original);
                using var repository = SettingsRepository<UndispatchedGeneralSettings>.GetInstance(settingsUtils.Object);

                Assert.ThrowsExactly<InvalidOperationException>(() =>
                    SettingsRepository<UndispatchedGeneralSettings>.InitializeWithReloadDispatcher(settingsUtils.Object, _ => true));
                Assert.AreSame(repository, SettingsRepository<UndispatchedGeneralSettings>.GetInstance(settingsUtils.Object));
            }
            finally
            {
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
                using var sent = System.Text.Json.JsonDocument.Parse(repository.PrepareGeneralSettingsMessage(singleModuleMessage));
                Assert.IsTrue(sent.RootElement.GetProperty("module_status").GetProperty("MouseJump").GetBoolean());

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

        [TestMethod]
        public void RunnerAcknowledgementReleasesEditsSupersededBeforeAnyReload()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var original = new SupersededSettings();
            var latest = new SupersededSettings();
            var settingsUtils = CreateSettingsUtils(Path.Combine(directory.FullName, "settings.json"), original, () => latest);
            using var repository = SettingsRepository<SupersededSettings>.GetInstance(settingsUtils.Object);
            repository.StopWatching();
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                original.Enabled.MouseJump = true;
                original.Theme = "dark";
                using var sent = System.Text.Json.JsonDocument.Parse(repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString()));
                var requestId = sent.RootElement.GetProperty("settings_request_id").GetString();

                // Runner saves the UI edit, then CLI supersedes it before a single watcher callback.
                Assert.IsTrue(repository.ReloadSettings());
                Assert.IsTrue(original.Enabled.MouseJump, "An in-flight edit remains pending until Runner processes it.");
                Assert.IsTrue(repository.AcknowledgeGeneralSettingsMessage(requestId));
                Assert.IsTrue(repository.ReloadSettings());
                Assert.IsFalse(original.Enabled.MouseJump);
                Assert.AreEqual("system", original.Theme);
                Assert.IsTrue(repository.ReloadSettings());
                Assert.IsFalse(original.Enabled.MouseJump, "The UI must not stay pinned on subsequent reloads.");
                Assert.IsFalse(repository.AcknowledgeGeneralSettingsMessage(requestId), "Ignore duplicate acknowledgements.");
            }
            finally
            {
                repository.Dispose();
                directory.Delete(recursive: true);
            }
        }

        [TestMethod]
        public void RunnerAcknowledgementRetainsNewerUnsentModuleAndGeneralReverts()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var original = new UnsentSettings();
            var latest = new UnsentSettings { Theme = "dark" };
            latest.Enabled.MouseJump = true;
            var settingsUtils = CreateSettingsUtils(Path.Combine(directory.FullName, "settings.json"), original, () => latest);
            using var repository = SettingsRepository<UnsentSettings>.GetInstance(settingsUtils.Object);
            repository.StopWatching();
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                original.Enabled.MouseJump = true;
                original.Theme = "dark";
                using var sent = System.Text.Json.JsonDocument.Parse(repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString()));
                original.Enabled.MouseJump = false;
                original.Theme = "system";
                Assert.IsTrue(repository.AcknowledgeGeneralSettingsMessage(sent.RootElement.GetProperty("settings_request_id").GetString()));
                Assert.IsTrue(repository.ReloadSettings());
                Assert.IsFalse(original.Enabled.MouseJump);
                Assert.AreEqual("system", original.Theme);

                using var revert = System.Text.Json.JsonDocument.Parse(repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString()));
                latest = new UnsentSettings();
                Assert.IsTrue(repository.AcknowledgeGeneralSettingsMessage(revert.RootElement.GetProperty("settings_request_id").GetString()));
                Assert.IsTrue(repository.ReloadSettings());
                latest.Enabled.MouseJump = true;
                latest.Theme = "light";
                Assert.IsTrue(repository.ReloadSettings());
                Assert.IsTrue(original.Enabled.MouseJump);
                Assert.AreEqual("light", original.Theme);
            }
            finally
            {
                repository.Dispose();
                directory.Delete(recursive: true);
            }
        }

        [TestMethod]
        public void LateRunnerAcknowledgementDoesNotRepinAnAlreadyObservedExternalChange()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var original = new LateAcknowledgementSettings();
            var latest = new LateAcknowledgementSettings();
            latest.Enabled.MouseJump = true;
            var settingsUtils = CreateSettingsUtils(Path.Combine(directory.FullName, "settings.json"), original, () => latest);
            using var repository = SettingsRepository<LateAcknowledgementSettings>.GetInstance(settingsUtils.Object);
            repository.StopWatching();
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                original.Enabled.MouseJump = true;
                using var sent = System.Text.Json.JsonDocument.Parse(repository.PrepareGeneralSettingsMessage("{\"module_status\":{\"MouseJump\":true}}"));
                Assert.IsTrue(repository.ReloadSettings());
                latest.Enabled.MouseJump = false;
                Assert.IsTrue(repository.ReloadSettings());
                Assert.IsFalse(original.Enabled.MouseJump);
                Assert.IsTrue(repository.AcknowledgeGeneralSettingsMessage(sent.RootElement.GetProperty("settings_request_id").GetString()));
                Assert.IsTrue(repository.ReloadSettings());
                Assert.IsFalse(original.Enabled.MouseJump);
            }
            finally
            {
                repository.Dispose();
                directory.Delete(recursive: true);
            }
        }

        public class SupersededSettings : GeneralSettings
        {
        }

        [TestMethod]
        public void EarlierAcknowledgementsCannotReleaseALaterSendWithTheSameValue()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var original = new RepeatedValueSettings();
            var latest = new RepeatedValueSettings();
            var settingsUtils = CreateSettingsUtils(Path.Combine(directory.FullName, "settings.json"), original, () => latest);
            using var repository = SettingsRepository<RepeatedValueSettings>.GetInstance(settingsUtils.Object);
            repository.StopWatching();
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                var requests = new List<string>();
                foreach (var enabled in new[] { true, false, true })
                {
                    original.Enabled.MouseJump = enabled;
                    original.Theme = enabled ? "dark" : "system";
                    using var sent = System.Text.Json.JsonDocument.Parse(repository.PrepareGeneralSettingsMessage(new OutGoingGeneralSettings(original).ToString()));
                    requests.Add(sent.RootElement.GetProperty("settings_request_id").GetString());
                }

                foreach (var requestId in requests.GetRange(0, 2))
                {
                    Assert.IsTrue(repository.AcknowledgeGeneralSettingsMessage(requestId));
                    Assert.IsTrue(repository.ReloadSettings());
                    Assert.IsTrue(original.Enabled.MouseJump, "Earlier completion must not release the third send, even with the same value.");
                    Assert.AreEqual("dark", original.Theme);
                }

                latest.Enabled.MouseJump = true;
                latest.Theme = "dark";
                Assert.IsTrue(repository.AcknowledgeGeneralSettingsMessage(requests[2]));
                Assert.IsTrue(repository.ReloadSettings());
                latest.Enabled.MouseJump = false;
                latest.Theme = "light";
                Assert.IsTrue(repository.ReloadSettings());
                Assert.IsFalse(original.Enabled.MouseJump);
                Assert.AreEqual("light", original.Theme);
            }
            finally
            {
                repository.Dispose();
                directory.Delete(recursive: true);
            }
        }

        public class RepeatedValueSettings : GeneralSettings
        {
        }

        [TestMethod]
        public void DashboardSortAcknowledgementNotifiesSubscribersAfterWatcherRetainedPendingEdit()
        {
            VerifySortAcknowledgement<DashboardSortSettings>(quickAccess: false);
        }

        [TestMethod]
        public void QuickAccessSortAcknowledgementNotifiesSubscribersAfterWatcherRetainedPendingEdit()
        {
            VerifySortAcknowledgement<QuickAccessSortSettings>(quickAccess: true);
        }

        private static void VerifySortAcknowledgement<T>(bool quickAccess)
            where T : GeneralSettings, new()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "artifacts", "cli-repository-" + Guid.NewGuid()));
            var original = new T();
            var latest = new T();
            latest.Enabled.KeyboardManager = false;
            var settingsUtils = CreateSettingsUtils(Path.Combine(directory.FullName, "settings.json"), original, () => latest);
            using var repository = SettingsRepository<T>.GetInstance(settingsUtils.Object);
            repository.StopWatching();
            try
            {
                Assert.AreSame(original, repository.SettingsConfig);
                original.DashboardSortOrder = DashboardSortOrder.ByStatus;
                var message = quickAccess ? "{\"quick_access_sort_order\":1}" : new OutGoingGeneralSettings(original).ToString();
                using var sent = System.Text.Json.JsonDocument.Parse(repository.PrepareGeneralSettingsMessage(message));
                if (quickAccess)
                {
                    Assert.IsFalse(sent.RootElement.TryGetProperty("general", out _), "Do not serialize the cached enabled states with a sort change.");
                }

                Assert.IsFalse(sent.RootElement.TryGetProperty("module_status", out _));
                var observedSort = DashboardSortOrder.ByStatus;
                var notifications = 0;
                repository.SettingsChanged += settings =>
                {
                    observedSort = settings.DashboardSortOrder;
                    notifications++;
                };
                Assert.IsTrue(repository.ReloadSettingsAndNotify());
                Assert.AreEqual(DashboardSortOrder.ByStatus, observedSort, "The watcher must retain the in-flight sort edit.");
                notifications = 0;
                Assert.IsTrue(repository.AcknowledgeGeneralSettingsMessage(sent.RootElement.GetProperty("settings_request_id").GetString()));
                Assert.IsTrue(repository.ReloadSettingsAndNotify());
                Assert.AreEqual(DashboardSortOrder.Alphabetical, original.DashboardSortOrder, "A later sort must win even if the intermediate save was not observed.");
                Assert.AreEqual(DashboardSortOrder.Alphabetical, observedSort, "Acknowledgement must notify subscribers even when the watcher already ran.");
                Assert.IsFalse(original.Enabled.KeyboardManager);
                Assert.AreEqual(1, notifications);
                latest.DashboardSortOrder = DashboardSortOrder.ByStatus;
                Assert.IsTrue(repository.ReloadSettingsAndNotify());
                Assert.AreEqual(DashboardSortOrder.ByStatus, observedSort, "A later CLI invalidation must also notify subscribers.");
                Assert.AreEqual(2, notifications);
            }
            finally
            {
                repository.Dispose();
                directory.Delete(recursive: true);
            }
        }

        public class QuickAccessSortSettings : GeneralSettings
        {
        }

        public class DashboardSortSettings : GeneralSettings
        {
        }

        public class UnsentSettings : GeneralSettings
        {
        }

        public class LateAcknowledgementSettings : GeneralSettings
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

        public class UndispatchedGeneralSettings : GeneralSettings
        {
        }
    }
}
