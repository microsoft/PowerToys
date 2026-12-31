// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.Common.Messages;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public sealed class EnvironmentVariableMonitorTests
{
    private readonly Dictionary<string, string> _process = Snapshot();
    private readonly WeakReferenceMessenger _messenger = new();
    private readonly List<string?> _observedPaths = [];

    public EnvironmentVariableMonitorTests()
    {
        _messenger.Register<PathEnvironmentVariableChangedMessage>(this, (_, _) => _observedPaths.Add(_process.GetValueOrDefault("Path")));
    }

    [TestMethod]
    [DoNotParallelize]
    public void RegistryReaderIsDefaultAndNativeReaderIsOptIn()
    {
        var registry = EnvironmentVariableMonitor.SelectReader();
        Func<EnvironmentSnapshot> native = NativeEnvironmentBlock.Read;

        Assert.IsInstanceOfType<RegistryEnvironment>(registry.Target);
        const string switchName = "Microsoft.CmdPal.UseCreateEnvironmentBlock";
        try
        {
            AppContext.SetSwitch(switchName, true);
            Assert.AreEqual(native, EnvironmentVariableMonitor.SelectReader());
        }
        finally
        {
            AppContext.SetSwitch(switchName, false);
        }

        foreach (var read in new[] { registry, native })
        {
            var variables = read().Variables;
            Assert.AreEqual(Environment.GetFolderPath(Environment.SpecialFolder.Windows), variables["systemroot"], ignoreCase: true);
            Assert.IsFalse(string.IsNullOrEmpty(variables["USERPROFILE"]));
        }
    }

    [TestMethod]
    public async Task EnvironmentBroadcastAppliesChangesAndPreservesOverrides()
    {
        var before = Snapshot();
        before["Remove"] = "previous";
        before["Override"] = "persisted";
        _process["Remove"] = "previous";
        _process["Override"] = "local";
        _process["OnlyHere"] = "keep";
        var after = Snapshot("new");
        after["Added"] = " value=with=equals ";
        after["Override"] = "updated";
        after["MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY"] = "do not inherit";
        var snapshots = new Queue<Dictionary<string, string>>([before, after, after]);
        var monitor = CreateMonitor(snapshots.Dequeue);

        await Notify(monitor);
        await Notify(monitor, "environment");

        Assert.AreEqual("new", _process["PATH"]);
        Assert.AreEqual(" value=with=equals ", _process["Added"]);
        Assert.IsFalse(_process.ContainsKey("remove"));
        Assert.AreEqual("local", _process["Override"]);
        Assert.AreEqual("keep", _process["OnlyHere"]);
        Assert.IsFalse(_process.ContainsKey("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY"));
        Assert.HasCount(1, _observedPaths);
        Assert.AreEqual("new", _observedPaths[0]);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task ShellLaunchedChildInheritsRefreshedVariable()
    {
        var name = $"CMDPAL_ENV_TEST_{Guid.NewGuid():N}";
        var path = Environment.GetEnvironmentVariable("Path");
        var after = Snapshot(path);
        after[name] = "fresh";
        var snapshots = new Queue<Dictionary<string, string>>([Snapshot(path), after, Snapshot(path)]);
        var monitor = new EnvironmentVariableMonitor(
            () => new EnvironmentSnapshot(snapshots.Dequeue()),
            Environment.GetEnvironmentVariable,
            Environment.SetEnvironmentVariable,
            _messenger);

        try
        {
            await Notify(monitor);
            using var child = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            {
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = $"/d /c if \"%{name}%\"==\"fresh\" (exit /b 0) else (exit /b 1)",
            });

            Assert.IsNotNull(child);
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(0, child.ExitCode);

            await Notify(monitor);
            Assert.IsNull(Environment.GetEnvironmentVariable(name));
            Assert.IsEmpty(_observedPaths);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [TestMethod]
    public async Task MissingPathAtStartupAllowsLaterAdditions()
    {
        _process.Remove("Path");
        var changed = Snapshot(null);
        changed["Other"] = "new";
        var snapshots = new Queue<Dictionary<string, string>>([Snapshot(null), changed, Snapshot("added")]);
        var monitor = CreateMonitor(snapshots.Dequeue);

        await Notify(monitor);
        Assert.AreEqual("new", _process.GetValueOrDefault("Other"));
        Assert.IsFalse(_process.ContainsKey("Path"));
        Assert.IsEmpty(_observedPaths);

        await Notify(monitor);
        Assert.AreEqual("added", _process["Path"]);
        Assert.HasCount(1, _observedPaths);
        Assert.AreEqual("added", _observedPaths[0]);
    }

    [TestMethod]
    public async Task RemovingAndRestoringPathNotifiesOncePerChange()
    {
        var removed = Snapshot(null);
        removed["Other"] = "new";
        var snapshots = new Queue<Dictionary<string, string>>([Snapshot(), removed, removed, Snapshot("restored")]);
        var monitor = CreateMonitor(snapshots.Dequeue);

        await Notify(monitor);
        Assert.IsFalse(_process.ContainsKey("Path"));
        Assert.AreEqual("new", _process["Other"]);
        Assert.HasCount(1, _observedPaths);
        Assert.IsNull(_observedPaths[0]);

        await Notify(monitor);
        Assert.HasCount(1, _observedPaths);

        await Notify(monitor);
        Assert.AreEqual("restored", _process["Path"]);
        Assert.HasCount(2, _observedPaths);
        Assert.AreEqual("restored", _observedPaths[1]);
    }

    [TestMethod]
    public async Task ProcessPathOverrideIsPreservedWithoutSendingANotification()
    {
        _process["Path"] = "local";
        var snapshots = new Queue<Dictionary<string, string>>([Snapshot(), Snapshot(null), Snapshot("updated")]);
        var monitor = CreateMonitor(snapshots.Dequeue);

        await Notify(monitor);
        Assert.AreEqual("local", _process["Path"]);
        await Notify(monitor);

        Assert.AreEqual("local", _process["Path"]);
        Assert.IsEmpty(_observedPaths);
    }

    [TestMethod]
    [DataRow(true, 1)]
    [DataRow(false, 1)]
    [DataRow(true, 2)]
    [DataRow(false, 2)]
    public async Task FailedStartupReadRecoversSubsequentAdditionsWithoutRestoringClearedVariables(bool throws, int failures)
    {
        var persisted = Snapshot();
        persisted["Cleared"] = "keep absent";
        persisted["Override"] = "persisted";
        _process["Override"] = "local";
        _process["OnlyHere"] = "local";
        var reads = 0;
        var monitor = CreateMonitor(() => ++reads switch
        {
            var attempt when attempt > failures => new Dictionary<string, string>(persisted, StringComparer.OrdinalIgnoreCase),
            _ when throws => throw new IOException("Startup read failed"),
            _ => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        });

        await monitor.Initialization.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual(failures + 1, reads);
        persisted["NewVariable"] = "first";
        persisted["Cleared"] = "updated";
        persisted["Override"] = "updated";
        persisted["MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY"] = "ignored";
        await Notify(monitor);

        Assert.AreEqual("first", _process.GetValueOrDefault("NewVariable"));
        Assert.IsFalse(_process.ContainsKey("Cleared"));
        Assert.IsFalse(_process.ContainsKey("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY"));
        Assert.AreEqual("local", _process["Override"]);
        Assert.AreEqual("local", _process["OnlyHere"]);

        persisted["NewVariable"] = "second";
        await Notify(monitor);
        Assert.AreEqual("second", _process["NewVariable"]);

        persisted.Remove("NewVariable");
        await Notify(monitor);
        Assert.IsFalse(_process.ContainsKey("NewVariable"));
        Assert.IsEmpty(_observedPaths);
    }

    [TestMethod]
    public async Task BroadcastDuringStartupBackoffWaitsForBaseline()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delays = new List<(int Reads, TimeSpan Delay)>();
        var reads = 0;
        var changed = Snapshot();
        changed["Added"] = "new";
        var monitor = new EnvironmentVariableMonitor(
            () => new EnvironmentSnapshot(++reads switch
            {
                1 => throw new IOException("Startup read failed"),
                2 => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                3 => Snapshot(),
                _ => changed,
            }),
            key => _process.GetValueOrDefault(key),
            SetVariable,
            _messenger,
            delay =>
            {
                delays.Add((reads, delay));
                if (reads == 2)
                {
                    waiting.SetResult();
                    return resume.Task;
                }

                return Task.CompletedTask;
            });

        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var refresh = Notify(monitor);
        try
        {
            Assert.IsFalse(monitor.Initialization.IsCompleted);
            Assert.IsFalse(refresh.IsCompleted);
            Assert.AreSame(refresh, Notify(monitor));
        }
        finally
        {
            resume.SetResult();
        }

        await refresh.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.HasCount(2, delays);
        Assert.AreEqual((1, TimeSpan.FromMilliseconds(50)), delays[0]);
        Assert.AreEqual((2, TimeSpan.FromMilliseconds(100)), delays[1]);
        Assert.AreEqual(4, reads);
        Assert.AreEqual("new", _process["Added"]);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RepeatedStartupFailuresStillRecoverPathOnFirstNotification(bool throws)
    {
        _process["Path"] = @"C:\Base;C:\User";
        const string added = @"C:\Base;C:\Tool;C:\User";
        var reads = 0;
        var monitor = CreateMonitor(() => ++reads switch
        {
            <= 3 when throws => throw new IOException("Startup read failed"),
            <= 3 => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            4 => Snapshot(added),
            _ => Snapshot(@"C:\Base;C:\User"),
        });

        await monitor.Initialization.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual(3, reads);
        await Notify(monitor);
        Assert.AreEqual(added, _process["Path"]);

        await Notify(monitor);
        Assert.AreEqual(@"C:\Base;C:\User", _process["Path"]);
        Assert.HasCount(2, _observedPaths);
    }

    [TestMethod]
    [DataRow(@"C:\Base;C:\Tool", @"C:\Base;C:\Tool", true)]
    [DataRow(@"C:\Base;C:\First", @"C:\Base;C:\First;C:\Second", true)]
    [DataRow(@"C:\Registry", @"C:\Registry", false)]
    [DataRow(@"C:\BaseOther;C:\Tool", @"C:\BaseOther;C:\Tool", false)]
    [DataRow(null, null, false)]
    [DataRow(null, @"C:\Base;C:\Tool", false)]
    [DataRow(@"C:\Base;C:\Tool", null, false)]
    public async Task BroadcastDuringStartupOnlyRecoversPathAdditions(string? initial, string? latest, bool shouldUpdate)
    {
        const string inherited = @"C:\Base";
        _process["Path"] = inherited;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var reads = 0;
        var monitor = CreateMonitor(() =>
        {
            if (++reads == 1)
            {
                entered.SetResult();
                release.Wait(TimeSpan.FromSeconds(10));
                return Snapshot(initial);
            }

            var changed = Snapshot(latest);
            changed["Other"] = "updated";
            return changed;
        });

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var refresh = Notify(monitor);
        release.Set();
        await refresh;

        Assert.AreEqual(2, reads);
        Assert.AreEqual("updated", _process["Other"]);
        Assert.AreEqual(shouldUpdate ? latest : inherited, _process["Path"]);
        Assert.HasCount(shouldUpdate ? 1 : 0, _observedPaths);
    }

    [TestMethod]
    [DataRow(@"C:\Base;C:\Tool", true)]
    [DataRow(@"C:\Registry", false)]
    public async Task BroadcastAfterStartupRecoversOnlyAnExistingPathAddition(string startupPath, bool shouldUpdate)
    {
        const string inherited = @"C:\Base";
        const string added = @"C:\Base;C:\Tool";
        const string later = @"C:\Base;C:\Tool;C:\Second";
        _process["Path"] = inherited;
        var snapshots = new Queue<Dictionary<string, string>>([Snapshot(startupPath), Snapshot(added), Snapshot(later)]);
        var monitor = CreateMonitor(snapshots.Dequeue);

        await monitor.Initialization.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual(inherited, _process["Path"]);
        Assert.IsEmpty(_observedPaths);

        await Notify(monitor);
        Assert.AreEqual(shouldUpdate ? added : inherited, _process["Path"]);
        Assert.HasCount(shouldUpdate ? 1 : 0, _observedPaths);

        await Notify(monitor);
        Assert.AreEqual(shouldUpdate ? later : inherited, _process["Path"]);
        Assert.HasCount(shouldUpdate ? 2 : 0, _observedPaths);
    }

    [TestMethod]
    [DataRow(@"%USERPROFILE%\bin", true)]
    [DataRow(@"%Alternate%\bin", false)]
    public async Task LiteralPathOwnershipUsesTheOriginalRegistrySpelling(string inheritedEntry, bool shouldUpdate)
    {
        const string machinePath = @"C:\Windows\System32;";
        const string userPath = @"%USERPROFILE%\bin";
        const string expanded = machinePath + @"C:\Users\Test\bin";
        var location = $@"Software\Microsoft\PowerToys\Tests\CmdPalPath-{Guid.NewGuid():N}";
        try
        {
            using var machine = Registry.CurrentUser.CreateSubKey(location + @"\Machine");
            using var user = Registry.CurrentUser.CreateSubKey(location + @"\User");
            machine.SetValue("Path", @"%SystemRoot%\System32;", RegistryValueKind.ExpandString);
            user.SetValue("PATH", userPath, RegistryValueKind.String);
            var inherited = machinePath + inheritedEntry;
            _process["Path"] = inherited;
            var monitor = CreateSnapshotMonitor(() =>
            {
                var snapshot = new EnvironmentSnapshot(Snapshot());
                snapshot.Variables.Remove("Path");
                snapshot.Variables["Alternate"] = snapshot.Variables["UserProfile"];
                RegistryEnvironment.ReadLayer(snapshot, machine);
                RegistryEnvironment.ReadLayer(snapshot, user);
                return snapshot;
            });

            await monitor.Initialization.WaitAsync(TimeSpan.FromSeconds(10));
            await Notify(monitor);
            Assert.AreEqual(inherited, _process["Path"]);
            Assert.IsEmpty(_observedPaths);

            user.SetValue("PATH", userPath + @";C:\Tool", RegistryValueKind.String);
            await Notify(monitor);
            Assert.AreEqual(shouldUpdate ? expanded + @";C:\Tool" : inherited, _process["Path"]);

            user.SetValue("PATH", userPath, RegistryValueKind.String);
            await Notify(monitor);
            Assert.AreEqual(shouldUpdate ? expanded : inherited, _process["Path"]);
            Assert.HasCount(shouldUpdate ? 2 : 0, _observedPaths);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(location, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    [DataRow(@"D:\Shared", @"D:\Shared")]
    [DataRow(@"%PUBLIC%\Tools", @"C:\Users\Public\Tools")]
    public async Task RemovingSessionOverrideRestoresInheritedDefaultsAndDependentPath(string value, string expected)
    {
        const string original = @"C:\Users\Public";
        _process["PUBLIC"] = original;
        _process["Path"] = original + @"\bin";
        var reader = new RegistryEnvironment(key => _process.GetValueOrDefault(key));
        var location = $@"Software\Microsoft\PowerToys\Tests\CmdPalDefaults-{Guid.NewGuid():N}";
        try
        {
            using var user = Registry.CurrentUser.CreateSubKey(location);
            user.SetValue("Path", @"%PUBLIC%\bin", RegistryValueKind.ExpandString);
            var monitor = CreateSnapshotMonitor(() =>
            {
                var snapshot = reader.CreateSnapshot();
                RegistryEnvironment.ReadLayer(snapshot, user);
                return snapshot;
            });

            await monitor.Initialization.WaitAsync(TimeSpan.FromSeconds(10));
            user.SetValue("PUBLIC", value, RegistryValueKind.String);
            await Notify(monitor);
            await Notify(monitor);
            Assert.AreEqual(expected, _process["PUBLIC"]);
            Assert.AreEqual(expected + @"\bin", _process["Path"]);
            Assert.HasCount(1, _observedPaths);

            user.DeleteValue("PUBLIC");
            await Notify(monitor);
            Assert.AreEqual(original, _process["PUBLIC"]);
            Assert.AreEqual(original + @"\bin", _process["Path"]);
            Assert.HasCount(2, _observedPaths);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(location, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    [DataRow(RegistryValueKind.ExpandString, @"%USERPROFILE%\bin")]
    [DataRow(RegistryValueKind.String, @"C:\Users\Test\bin")]
    public async Task CorrectingLiteralPathUpdatesProcessEvenWhenExpansionIsUnchanged(RegistryValueKind kind, string corrected)
    {
        const string literal = @"%USERPROFILE%\bin";
        var location = $@"Software\Microsoft\PowerToys\Tests\CmdPalPath-{Guid.NewGuid():N}";
        try
        {
            using var user = Registry.CurrentUser.CreateSubKey(location);
            user.SetValue("Path", literal, RegistryValueKind.String);
            _process["Path"] = literal;
            var monitor = CreateSnapshotMonitor(() =>
            {
                var snapshot = new EnvironmentSnapshot(Snapshot());
                snapshot.Variables.Remove("Path");
                RegistryEnvironment.ReadLayer(snapshot, user);
                return snapshot;
            });

            await monitor.Initialization.WaitAsync(TimeSpan.FromSeconds(10));
            user.SetValue("Path", corrected, kind);
            await Notify(monitor);
            await Notify(monitor);

            Assert.AreEqual(@"C:\Users\Test\bin", _process["Path"]);
            Assert.HasCount(1, _observedPaths);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(location, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    [DataRow(@"C:\Users\Test\bin")]
    [DataRow(@"%USERPROFILE%\bin")]
    public async Task RolledBackStartupAdditionDoesNotBlockLaterPathUpdates(string inherited)
    {
        const string expanded = @"C:\Users\Test\bin";
        _process["Path"] = inherited;
        var suffix = @";C:\Temporary";
        var monitor = CreateSnapshotMonitor(() => new EnvironmentSnapshot(Snapshot(expanded + suffix))
        {
            LiteralPath = inherited == expanded ? null : inherited + suffix,
        });

        await monitor.Initialization.WaitAsync(TimeSpan.FromSeconds(10));
        suffix = string.Empty;
        await Notify(monitor);
        Assert.AreEqual(inherited, _process["Path"]);
        Assert.IsEmpty(_observedPaths);

        suffix = @";C:\Tool";
        await Notify(monitor);
        Assert.AreEqual(expanded + suffix, _process["Path"]);
        Assert.HasCount(1, _observedPaths);
    }

    [TestMethod]
    public async Task MatchingRegistryValuesDoNotTakeOwnershipOfProcessOverrides()
    {
        _process["Path"] = "local";
        _process["OnlyHere"] = "local";
        var matching = Snapshot("local");
        matching["ONLYHERE"] = "local";
        var snapshots = new Queue<Dictionary<string, string>>([Snapshot(), matching, Snapshot("updated")]);
        var monitor = CreateMonitor(snapshots.Dequeue);

        await Notify(monitor);
        await Notify(monitor);

        Assert.AreEqual("local", _process["Path"]);
        Assert.AreEqual("local", _process["OnlyHere"]);
        Assert.IsEmpty(_observedPaths);
    }

    [TestMethod]
    public async Task UnrelatedOrNullSettingDoesNotRefresh()
    {
        var reads = 0;
        var monitor = CreateMonitor(() => Snapshot((++reads).ToString(System.Globalization.CultureInfo.InvariantCulture)));

        await Notify(monitor, "ImmersiveColorSet");
        await monitor.OnSettingChangeAsync(0);
        await Notify(monitor);

        // Startup and the final Environment broadcast only.
        Assert.AreEqual(2, reads);
        Assert.IsEmpty(_observedPaths);
    }

    [TestMethod]
    [DataRow("SystemRoot")]
    [DataRow("USERPROFILE")]
    public async Task FailedAndIncompleteReadsPreserveLastGoodSnapshot(string missing)
    {
        var incomplete = Snapshot("ignored");
        incomplete.Remove(missing);
        var reads = 0;
        var monitor = CreateMonitor(() => ++reads switch
        {
            1 => Snapshot(),
            2 => throw new IOException("Unable to read environment"),
            3 => incomplete,
            _ => Snapshot("recovered"),
        });

        await Notify(monitor);
        await Notify(monitor);
        Assert.AreEqual("old", _process["Path"]);
        Assert.IsEmpty(_observedPaths);

        await Notify(monitor);
        Assert.AreEqual("recovered", _process["Path"]);
        Assert.HasCount(1, _observedPaths);
        Assert.AreEqual("recovered", _observedPaths[0]);
    }

    [TestMethod]
    public async Task FailedWriteIsRetriedWithoutAnnouncingAPathChange()
    {
        var attempts = 0;
        var reads = 0;
        var monitor = CreateMonitor(
            () => ++reads == 1 ? Snapshot() : Snapshot("new"),
            (key, value) =>
            {
                if (++attempts == 1)
                {
                    throw new InvalidOperationException("Failed write");
                }

                SetVariable(key, value);
            });

        await Notify(monitor);
        Assert.AreEqual("old", _process["Path"]);
        Assert.IsEmpty(_observedPaths);

        await Notify(monitor);
        Assert.AreEqual("new", _process["Path"]);
        Assert.HasCount(1, _observedPaths);
        Assert.AreEqual("new", _observedPaths[0]);
        Assert.AreEqual(2, attempts);
    }

    [TestMethod]
    public async Task BroadcastsDuringRefreshQueueOneFollowUpRead()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var reads = 0;
        var monitor = CreateMonitor(() =>
        {
            var read = Interlocked.Increment(ref reads);
            if (read == 2)
            {
                entered.SetResult();
                release.Wait(TimeSpan.FromSeconds(10));
            }

            return Snapshot(read == 1 ? "old" : read == 2 ? "intermediate" : "latest");
        });

        var first = Notify(monitor);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = Notify(monitor);
        var third = Notify(monitor);
        release.Set();
        await Task.WhenAll(first, second, third);

        Assert.AreSame(second, third);
        Assert.AreEqual(3, reads);
        Assert.AreEqual("latest", _process["Path"]);
        Assert.HasCount(2, _observedPaths);
        Assert.AreEqual("intermediate", _observedPaths[0]);
        Assert.AreEqual("latest", _observedPaths[1]);
    }

    private static Dictionary<string, string> Snapshot(string? path = "old")
    {
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SystemRoot"] = @"C:\Windows",
            ["UserProfile"] = @"C:\Users\Test",
        };

        if (path is not null)
        {
            variables["Path"] = path;
        }

        return variables;
    }

    private EnvironmentVariableMonitor CreateMonitor(Func<Dictionary<string, string>> read, Action<string, string?>? set = null)
        => CreateSnapshotMonitor(() => new EnvironmentSnapshot(read()), set);

    private EnvironmentVariableMonitor CreateSnapshotMonitor(Func<EnvironmentSnapshot> read, Action<string, string?>? set = null)
        => new(read, key => _process.GetValueOrDefault(key), set ?? SetVariable, _messenger);

    private void SetVariable(string key, string? value)
    {
        if (value is null)
        {
            _process.Remove(key);
        }
        else
        {
            _process[key] = value;
        }
    }

    private static Task Notify(EnvironmentVariableMonitor monitor, string setting = "Environment")
    {
        var payload = Marshal.StringToHGlobalUni(setting);
        try
        {
            return monitor.OnSettingChangeAsync(payload);
        }
        finally
        {
            Marshal.FreeHGlobal(payload);
        }
    }
}
