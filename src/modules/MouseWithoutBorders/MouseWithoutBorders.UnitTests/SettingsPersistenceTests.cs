// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.IO.Abstractions;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MouseWithoutBorders.Class;
using MouseWithoutBorders.Core;
using MwbSettings = MouseWithoutBorders.Class.Settings;

namespace MouseWithoutBorders.UnitTests;

[TestClass]
[DoNotParallelize]
public sealed class SettingsPersistenceTests
{
    private const string RequestedKey = "SyntheticRequested1234";
    private const string PreviousKey = "SyntheticPrevious1234";

    [TestMethod]
    public void QueuedSavePreservesSnapshotWhenLoadedSettingsAreReplaced()
    {
        var writer = new RecordingSettingsUtils();
        var scheduler = new QueuedSaveScheduler();
        var original = CreateSettings(Encryption.MyKey);
        original.Version = "2.0";
        var settings = new MwbSettings(writer, original, new PassthroughPairingKeyCodec(), scheduler);

        settings.SaveSettings();
        settings.ApplyLoadedSettings(CreateSettings(Encryption.MyKey), () => { }, () => { }, () => { }, () => { });
        scheduler.RunNext();

        using var saved = JsonDocument.Parse(writer.Writes.Single());
        Assert.AreEqual(original.Properties.SecurityKey.Value, GetKey(saved));
        Assert.AreEqual(original.Name, saved.RootElement.GetProperty("name").GetString());
        Assert.AreEqual("2.0", saved.RootElement.GetProperty("version").GetString());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NewestSnapshotWinsRegardlessOfQueuedTaskOrder(bool olderRunsLast)
    {
        var writer = new RecordingSettingsUtils();
        var scheduler = new QueuedSaveScheduler();
        var original = CreateSettings(PreviousKey);
        var settings = new MwbSettings(writer, original, new PassthroughPairingKeyCodec(), scheduler);

        settings.SaveSettings();
        original.Properties.SecurityKey.Value = RequestedKey;
        settings.SaveSettings();

        scheduler.RunNext(newest: olderRunsLast);
        scheduler.RunNext();

        Assert.AreEqual(olderRunsLast ? 1 : 2, writer.Writes.Count);
        using var saved = JsonDocument.Parse(writer.Writes.Last());
        Assert.AreEqual(RequestedKey, GetKey(saved));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NewestEncryptedPairingKeyWinsWithoutPersistingPlaintext(bool olderRunsLast)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var codec = new DpapiPairingKeyCodec(identity.User!);
        var writer = new RecordingSettingsUtils();
        var scheduler = new QueuedSaveScheduler();
        var settings = new MwbSettings(writer, CreateSettings(string.Empty), codec, scheduler);

        settings.MyKey = PreviousKey;
        settings.MyKey = RequestedKey;
        scheduler.RunNext(newest: olderRunsLast);
        scheduler.RunNext();

        Assert.AreEqual(olderRunsLast ? 1 : 2, writer.Writes.Count);
        foreach (var json in writer.Writes)
        {
            Assert.IsFalse(json.Contains(PreviousKey, StringComparison.Ordinal));
            Assert.IsFalse(json.Contains(RequestedKey, StringComparison.Ordinal));
        }

        using var saved = JsonDocument.Parse(writer.Writes.Last());
        var storedKey = GetKey(saved)!;
        Assert.IsTrue(codec.IsEncrypted(storedKey));
        Assert.AreEqual(RequestedKey, codec.Decrypt(storedKey));
    }

    [TestMethod]
    public void OlderIoRetryCannotOverwriteNewerSuccessfulSave()
    {
        var writer = new RecordingSettingsUtils();
        var scheduler = new QueuedSaveScheduler();
        var original = CreateSettings(PreviousKey);
        var settings = new MwbSettings(writer, original, new PassthroughPairingKeyCodec(), scheduler);
        settings.SaveSettings();
        original.Properties.SecurityKey.Value = RequestedKey;
        settings.SaveSettings();

        writer.BeforeWrite = () =>
        {
            writer.BeforeWrite = null;
            scheduler.RunNext();
            throw new IOException("Synthetic first-write failure.");
        };
        scheduler.RunNext();

        using var saved = JsonDocument.Parse(writer.Writes.Single());
        Assert.AreEqual(RequestedKey, GetKey(saved));
    }

    [TestMethod]
    public void SharingViolationIsRetriedUntilTheSnapshotIsPersisted()
    {
        var directory = Directory.CreateTempSubdirectory("PowerToys.MwbSettingsRetry.");
        try
        {
            var writer = new TransientFailureSettingsUtils(directory.FullName);
            var scheduler = new QueuedSaveScheduler();
            var settings = new MwbSettings(writer, CreateSettings(PreviousKey), new PassthroughPairingKeyCodec(), scheduler);
            settings.SaveSettings();

            // The first attempt fails like a concurrent reader holding settings.json. The queued
            // save must retry through the throwing SettingsUtils API and eventually persist the
            // snapshot instead of treating the swallowed failure as a successful write.
            scheduler.RunNext();

            Assert.AreEqual(2, writer.SaveOrThrowAttempts);
            using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory.FullName, SettingsUtils.DefaultFileName)));
            Assert.AreEqual(PreviousKey, GetKey(saved));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void QueuedSavePreservesPropertiesWhenLiveValuesChange()
    {
        var writer = new RecordingSettingsUtils();
        var scheduler = new QueuedSaveScheduler();
        var original = CreateSettings(RequestedKey);
        original.Properties.MachineMatrixString.Add("OriginalPeer");
        original.Properties.AllowNonConsoleSessions.Value = true;
        var settings = new MwbSettings(writer, original, new PassthroughPairingKeyCodec(), scheduler);

        settings.SaveSettings();
        original.Properties.SecurityKey.Value = PreviousKey;
        original.Properties.MachineMatrixString[0] = "LaterPeer";
        original.Properties.AllowNonConsoleSessions.Value = false;
        scheduler.RunNext();

        using var saved = JsonDocument.Parse(writer.Writes.Single());
        Assert.AreEqual(RequestedKey, GetKey(saved));
        var properties = saved.RootElement.GetProperty("properties");
        Assert.AreEqual("OriginalPeer", properties.GetProperty("MachineMatrixString")[0].GetString());
        Assert.IsTrue(properties.GetProperty("AllowNonConsoleSessions").GetProperty("value").GetBoolean());
    }

    [TestMethod]
    [DataRow("1.0", false, "x")]
    [DataRow("1.0", true, "x")]
    [DataRow("1.1", false, "x")]
    [DataRow("1.1", true, "x")]
    [DataRow("1.0", false, "  synthetic custom key\t\u00e9\u754c  ")]
    [DataRow("1.0", true, "  synthetic custom key\t\u00e9\u754c  ")]
    [DataRow("1.1", false, "  synthetic custom key\t\u00e9\u754c  ")]
    [DataRow("1.1", true, "  synthetic custom key\t\u00e9\u754c  ")]
    public void SettingsFileUpgradeAndRestartPreserveExistingPairing(string version, bool protectedStorage, string pairingKey)
    {
        var directory = Directory.CreateTempSubdirectory("PowerToys.MwbSettings.");
        var previousKey = Encryption.MyKey;
        var previousMagic = Encryption.MagicNumber;
        var previousCorrupted = Encryption.KeyCorrupted;
        var previousLogonDesktop = Common.RunOnLogonDesktop;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            IPairingKeyCodec codec = protectedStorage
                ? new DpapiPairingKeyCodec(identity.User!)
                : new PassthroughPairingKeyCodec();
            var storedKey = codec.Encrypt(pairingKey);
            string[] matrix = ["SYNTHETIC-B", string.Empty, "SYNTHETIC-A", string.Empty];
            const string pool = "SYNTHETIC-A:101,SYNTHETIC-B:202,:,:";
            const string mappings = "SYNTHETIC-A 192.0.2.10\r\nSYNTHETIC-B 2001:db8::20";
            var filePath = Path.Combine(directory.FullName, SettingsUtils.DefaultFileName);

            // Seed an existing file, including the typed boolean shape used by older settings.
            File.WriteAllText(filePath, JsonSerializer.Serialize(new
            {
                name = MouseWithoutBordersSettings.ModuleName,
                version,
                properties = new
                {
                    SecurityKey = new { value = storedKey },
                    UseService = new { value = protectedStorage },
                    FirstRun = new { value = false },
                    MachineMatrixString = matrix,
                    MachinePool = new { value = pool },
                    MatrixOneRow = new { value = false },
                    MachineID = new { value = 101 },
                    Name2IP = new { value = mappings },
                },
            }));

            Common.RunOnLogonDesktop = false;
            for (var restart = 0; restart < 2; restart++)
            {
                // New readers and runtime instances must use the persisted file, not live objects.
                var reader = new IsolatedSettingsUtils(directory.FullName);
                var loaded = reader.Load();
                Assert.AreEqual("1.1", loaded.Version);
                Assert.AreEqual(storedKey, loaded.Properties.SecurityKey.Value);
                Assert.AreEqual(protectedStorage, loaded.Properties.UseService);
                Assert.IsFalse(loaded.Properties.FirstRun);
                CollectionAssert.AreEqual(matrix, loaded.Properties.MachineMatrixString);
                Assert.AreEqual(pool, loaded.Properties.MachinePool.Value);
                Assert.IsFalse(loaded.Properties.MatrixOneRow);
                Assert.AreEqual(101, loaded.Properties.MachineID.Value);
                Assert.AreEqual(mappings, loaded.Properties.Name2IP.Value);

                var scheduler = new QueuedSaveScheduler();
                var settings = new MwbSettings(
                    reader,
                    new MouseWithoutBordersSettings { Properties = null! },
                    codec,
                    scheduler);
                settings.ApplyLoadedSettings(
                    loaded,
                    () => Assert.Fail("Initial load must not change the cursor."),
                    () => Assert.Fail("Initial load must not invalidate the layout."),
                    () => Assert.Fail("Initial load must not send the layout."),
                    () => Assert.Fail("Initial load must not request another save."));
                Encryption.MyKey = string.Empty;
                Assert.IsTrue(settings.UpdateRuntimeKey());
                Assert.AreEqual(pairingKey, Encryption.MyKey);
                Assert.AreEqual(pairingKey, settings.MyKey);
                Assert.AreEqual(string.Join(",", matrix), settings.MachineMatrixString);
                Assert.AreEqual(pool, settings.MachinePoolString);
                Assert.IsFalse(settings.UpdateRuntimeKey());

                // Exercise the runtime snapshot/save path, then read it back on the next restart.
                settings.SaveSettings();
                scheduler.RunNext();
                using var saved = JsonDocument.Parse(File.ReadAllText(filePath));
                Assert.AreEqual(storedKey, GetKey(saved));
                Assert.AreEqual("1.1", saved.RootElement.GetProperty("version").GetString());
            }
        }
        finally
        {
            Encryption.MyKey = previousKey;
            Encryption.MagicNumber = previousMagic;
            Encryption.KeyCorrupted = previousCorrupted;
            Common.RunOnLogonDesktop = previousLogonDesktop;
            directory.Delete(recursive: true);
        }
    }

    private static string? GetKey(JsonDocument saved)
    {
        return saved.RootElement.GetProperty("properties").GetProperty("SecurityKey").GetProperty("value").GetString();
    }

    private static MouseWithoutBordersSettings CreateSettings(string key)
    {
        var settings = new MouseWithoutBordersSettings();
        settings.Properties.SecurityKey.Value = key;
        return settings;
    }

    private sealed class RecordingSettingsUtils : SettingsUtils
    {
        public List<string> Writes { get; } = new();

        public Action? BeforeWrite { get; set; }

        public RecordingSettingsUtils()
            : base(new FileSystem())
        {
        }

        public override void SaveSettingsOrThrow(string json, string powertoy = "", string fileName = DefaultFileName)
        {
            BeforeWrite?.Invoke();
            Writes.Add(json);
        }
    }

    private sealed class IsolatedSettingsUtils : SettingsUtils
    {
        private readonly string moduleDirectory;

        public IsolatedSettingsUtils(string directory)
            : base(new FileSystem())
        {
            var moduleRoot = Path.GetDirectoryName(GetSettingsFilePath())!;
            moduleDirectory = Path.GetRelativePath(moduleRoot, directory);
            Assert.AreEqual(
                Path.Combine(directory, DefaultFileName),
                Path.GetFullPath(GetSettingsFilePath(moduleDirectory)));
        }

        public MouseWithoutBordersSettings Load() =>
            GetSettingsOrDefault<MouseWithoutBordersSettings>(moduleDirectory);

        public override void SaveSettings(string json, string powertoy = "", string fileName = DefaultFileName)
        {
            Assert.IsTrue(powertoy == MouseWithoutBordersSettings.ModuleName || powertoy == moduleDirectory);
            Assert.AreEqual(DefaultFileName, fileName);

            // Only route I/O to the fixture; use the real loader, upgrade and file writer.
            base.SaveSettings(json, moduleDirectory, fileName);
        }

        public override void SaveSettingsOrThrow(string json, string powertoy = "", string fileName = DefaultFileName)
        {
            Assert.IsTrue(powertoy == MouseWithoutBordersSettings.ModuleName || powertoy == moduleDirectory);
            Assert.AreEqual(DefaultFileName, fileName);

            base.SaveSettingsOrThrow(json, moduleDirectory, fileName);
        }
    }

    private sealed class TransientFailureSettingsUtils : SettingsUtils
    {
        private readonly string moduleDirectory;

        public int SaveOrThrowAttempts { get; private set; }

        public TransientFailureSettingsUtils(string directory)
            : base(new FileSystem())
        {
            var moduleRoot = Path.GetDirectoryName(GetSettingsFilePath())!;
            moduleDirectory = Path.GetRelativePath(moduleRoot, directory);
        }

        public override void SaveSettingsOrThrow(string json, string powertoy = "", string fileName = DefaultFileName)
        {
            SaveOrThrowAttempts++;
            if (SaveOrThrowAttempts == 1)
            {
                throw new IOException("Synthetic sharing violation.");
            }

            base.SaveSettingsOrThrow(json, moduleDirectory, fileName);
        }
    }

    private sealed class QueuedSaveScheduler : TaskScheduler
    {
        private readonly LinkedList<Task> tasks = new();

        public void RunNext(bool newest = false)
        {
            var node = newest ? tasks.Last! : tasks.First!;
            tasks.Remove(node);
            Assert.IsTrue(TryExecuteTask(node.Value));
            node.Value.GetAwaiter().GetResult();
        }

        protected override IEnumerable<Task> GetScheduledTasks() => tasks;

        protected override void QueueTask(Task task) => tasks.AddLast(task);

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;
    }
}
