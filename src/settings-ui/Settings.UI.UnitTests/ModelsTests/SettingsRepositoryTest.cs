// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.UnitTests.Mocks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CommonLibTest
{
    [TestClass]
    public class SettingsRepositoryTest
    {
        [TestInitialize]
        public void Setup()
        {
            ResetGeneralSettingsRepository();
        }

        [TestCleanup]
        public void CleanUp()
        {
            ResetGeneralSettingsRepository();
        }

        private static void ResetGeneralSettingsRepository()
        {
            var field = typeof(SettingsRepository<GeneralSettings>).GetField("settingsRepository", BindingFlags.NonPublic | BindingFlags.Static);
            (field?.GetValue(null) as IDisposable)?.Dispose();
            field?.SetValue(null, null);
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
        public void SettingsConfigFirstReadFromManyThreadsLoadsSettingsOnce()
        {
            // Arrange
            int loadCount = 0;
            var settingsUtils = new Mock<SettingsUtils>(new FileSystem(), null);
            settingsUtils
                .Setup(x => x.GetSettingsOrDefault<GeneralSettings>(It.IsAny<string>(), It.IsAny<string>()))
                .Returns(() =>
                {
                    Interlocked.Increment(ref loadCount);
                    Thread.Sleep(50);
                    return new GeneralSettings();
                });
            var repository = SettingsRepository<GeneralSettings>.GetInstance(settingsUtils.Object);

            const int threadCount = 8;
            using var barrier = new Barrier(threadCount);

            // Act
            var reads = Enumerable.Range(0, threadCount)
                .Select(_ => Task.Factory.StartNew(
                    () =>
                    {
                        barrier.SignalAndWait();
                        return repository.SettingsConfig;
                    },
                    TaskCreationOptions.LongRunning))
                .ToArray();
            Task.WaitAll(reads);

            // Assert
            Assert.AreEqual(1, loadCount);
            Assert.IsTrue(reads.All(read => object.ReferenceEquals(read.Result, reads[0].Result)));
        }

        [TestMethod]
        public void ReloadSettingsDuringFirstReadIsNotOverwrittenByTheFirstRead()
        {
            // Arrange
            using var firstLoadStarted = new ManualResetEventSlim();
            using var releaseFirstLoad = new ManualResetEventSlim();
            var firstLoadSettings = new GeneralSettings();
            var reloadedSettings = new GeneralSettings();
            var settingsUtils = new Mock<SettingsUtils>(new FileSystem(), null);
            settingsUtils
                .Setup(x => x.GetSettingsOrDefault<GeneralSettings>(It.IsAny<string>(), It.IsAny<string>()))
                .Returns(() =>
                {
                    firstLoadStarted.Set();
                    releaseFirstLoad.Wait();
                    return firstLoadSettings;
                });
            settingsUtils
                .Setup(x => x.GetSettings<GeneralSettings>(It.IsAny<string>(), It.IsAny<string>()))
                .Returns(reloadedSettings);
            var repository = SettingsRepository<GeneralSettings>.GetInstance(settingsUtils.Object);

            // Act
            var firstRead = Task.Run(() => repository.SettingsConfig);
            Assert.IsTrue(firstLoadStarted.Wait(TimeSpan.FromSeconds(10)));
            var reload = Task.Run(repository.ReloadSettings);

            // Give the reload time to finish if it doesn't wait for the first read.
            _ = reload.Wait(TimeSpan.FromMilliseconds(200));
            releaseFirstLoad.Set();
            Task.WaitAll(firstRead, reload);

            // Assert
            Assert.IsTrue(reload.Result);
            Assert.AreSame(reloadedSettings, repository.SettingsConfig);
        }
    }
}
