// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

extern alias SettingsApp;

using System;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.IO.Pipes;
using System.Linq;
using System.Text.Json;
using System.Threading;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerToys.Settings.Cli;
using PowerToys.Settings.Cli.Helpers;

namespace Settings.UI.UnitTests.Cmd;

[TestClass]
public class SettingsCliTests
{
    private SettingsUtils settingsUtils;
    private MockFileSystem mockFileSystem;

    [TestInitialize]
    public void Setup()
    {
        mockFileSystem = new MockFileSystem();
        settingsUtils = new SettingsUtils(mockFileSystem);
    }

    [TestMethod]
    public void TestGetModulesAndStatus()
    {
        var modules = SettingsCliHelper.GetModulesAndStatus(settingsUtils, _ => null);

        Assert.IsNotNull(modules);
        Assert.IsTrue(modules.Count > 0);
        Assert.IsTrue(modules.ContainsKey("FancyZones"));
        Assert.IsTrue(modules.ContainsKey("AlwaysOnTop"));
        Assert.IsFalse(settingsUtils.SettingsExists());
    }

    [TestMethod]
    public void TestReadOnlyModuleStatusDoesNotOverwriteInvalidSettings()
    {
        const string corruptSettings = "{";
        var settingsFilePath = settingsUtils.GetSettingsFilePath();
        mockFileSystem.AddFile(settingsFilePath, new MockFileData(corruptSettings));

        Assert.ThrowsException<InvalidOperationException>(() =>
            SettingsCliHelper.GetModulesAndStatus(settingsUtils, _ => null));

        Assert.AreEqual(corruptSettings, mockFileSystem.File.ReadAllText(settingsFilePath));
    }

    [TestMethod]
    public void TestPowerScriptsUsesItsUtilityGroupPolicy()
    {
        Assert.AreEqual(
            (int)SettingsApp::PowerToys.GPOWrapper.GPOWrapper.GetConfiguredPowerScriptsEnabledValue(),
            (int)SettingsCliHelper.GetModuleGpoRule("PowerScripts"));
    }

    [TestMethod]
    public void TestGetModuleStatus()
    {
        var status = SettingsCliHelper.GetModuleStatus("fancyzones", settingsUtils, _ => null);

        Assert.AreEqual("FancyZones", status.ModuleName);
        Assert.IsNull(status.GroupPolicy);
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TestSetModuleEnabledAppliesThroughRunnerWithoutWritingSettings(bool enabled)
    {
        var applied = false;
        var status = SettingsCliHelper.SetModuleEnabled(
            "fancyzones",
            enabled,
            settingsUtils,
            _ => null,
            (name, requested) =>
            {
                Assert.AreEqual("FancyZones", name);
                Assert.AreEqual(enabled, requested);
                applied = true;
            });

        Assert.IsTrue(applied);
        Assert.AreEqual(enabled, status.Enabled);
        Assert.IsFalse(settingsUtils.SettingsExists());
        Assert.IsFalse(mockFileSystem.Directory.Exists(Path.GetDirectoryName(settingsUtils.GetSettingsFilePath())));
    }

    [TestMethod]
    public void TestStatusJsonKeepsOriginalSchema()
    {
        var status = SettingsCliHelper.GetModuleStatus("FancyZones", settingsUtils, _ => null);
        using var json = JsonDocument.Parse(SettingsCliHelper.SerializeToJson(status));
        Assert.AreEqual(3, json.RootElement.EnumerateObject().Count());
        Assert.AreEqual("FancyZones", json.RootElement.GetProperty("ModuleName").GetString());
        Assert.AreEqual(status.Enabled, json.RootElement.GetProperty("Enabled").GetBoolean());
        Assert.AreEqual(JsonValueKind.Null, json.RootElement.GetProperty("GroupPolicy").ValueKind);
    }

    [TestMethod]
    public void TestGroupPolicyOverridesEffectiveState()
    {
        var status = SettingsCliHelper.GetModuleStatus(
            "FancyZones",
            settingsUtils,
            _ => false);

        Assert.IsFalse(status.Enabled);
        Assert.AreEqual("Disabled", status.GroupPolicy);
    }

    [TestMethod]
    public void TestSetModuleEnabledRejectsGroupPolicyLockedModule()
    {
        Assert.ThrowsException<InvalidOperationException>(() =>
            SettingsCliHelper.SetModuleEnabled(
                "FancyZones",
                enabled: true,
                settingsUtils,
                _ => false,
                (_, _) => throw new AssertFailedException("GPO-locked modules must not contact Runner.")));
        Assert.ThrowsException<InvalidOperationException>(() =>
            SettingsCliHelper.SetModuleEnabled(
                "FancyZones",
                enabled: false,
                settingsUtils,
                _ => true,
                (_, _) => throw new AssertFailedException("GPO-locked modules must not contact Runner.")));
    }

    [TestMethod]
    public void TestStoppedRunnerDoesNotCreateSettings()
    {
        var error = Assert.ThrowsException<InvalidOperationException>(() =>
            SettingsCliHelper.SetModuleEnabled(
                "FancyZones",
                false,
                settingsUtils,
                _ => null,
                (_, _) => throw new InvalidOperationException("Start PowerToys before enabling or disabling a module.")));
        StringAssert.Contains(error.Message, "Start PowerToys");
        Assert.IsFalse(settingsUtils.SettingsExists());
        Assert.IsFalse(mockFileSystem.Directory.Exists(Path.GetDirectoryName(settingsUtils.GetSettingsFilePath())));
    }

    [DataTestMethod]
    [DataRow("Start PowerToys before enabling or disabling a module.")]
    [DataRow("Module is not available in the running PowerToys instance; no settings were changed.")]
    [DataRow("Module could not be loaded by the running PowerToys instance; no settings were changed.")]
    [DataRow("Runner could not persist settings.")]
    public void TestFailedUpdatePreservesExistingSettings(string message)
    {
        const string original = "{\"enabled\":{\"FancyZones\":true},\"show_tray_icon\":false}";
        var path = settingsUtils.GetSettingsFilePath();
        mockFileSystem.AddFile(path, new MockFileData(original));
        var error = Assert.ThrowsException<InvalidOperationException>(() =>
            SettingsCliHelper.SetModuleEnabled(
                "FancyZones",
                false,
                settingsUtils,
                _ => null,
                (_, _) => throw new InvalidOperationException(message)));
        Assert.AreEqual(message, error.Message);
        Assert.AreEqual(original, mockFileSystem.File.ReadAllText(path));
    }

    [TestMethod]
    public void TestGroupPolicyIsCheckedBeforeContactingRunner()
    {
        Assert.ThrowsException<InvalidOperationException>(() =>
            SettingsCliHelper.SetModuleEnabled(
                "FancyZones",
                true,
                settingsUtils,
                _ => false,
                (_, _) => throw new AssertFailedException("GPO-locked modules must not contact the Runner.")));
    }

    [DataTestMethod]
    [DataRow("ImageResizer", "Image Resizer")]
    [DataRow("PowerLauncher", "PowerToys Run")]
    [DataRow("FancyZones", "FancyZones")]
    [DataRow("PowerRename", "PowerRename")]
    public void TestCliNamesUseSerializedModuleNames(string cliName, string nativeName)
    {
        Assert.AreEqual(nativeName, SettingsCliHelper.GetNativeModuleName(cliName));
    }

    [TestMethod]
    public void TestRunnerAcknowledgementRequiresApplied()
    {
        RunnerModuleStateClient.ValidateResponse("applied");
    }

    [DataTestMethod]
    [DataRow("")]
    [DataRow("unexpected")]
    [DataRow("saved")]
    public void TestInvalidRunnerAcknowledgementFails(string response)
    {
        Assert.ThrowsException<IOException>(() => RunnerModuleStateClient.ValidateResponse(response));
    }

    [TestMethod]
    public void TestRunnerErrorAcknowledgementFails()
    {
        var error = Assert.ThrowsException<InvalidOperationException>(() =>
            RunnerModuleStateClient.ValidateResponse("error: Cannot persist settings."));
        Assert.AreEqual("Cannot persist settings.", error.Message);
    }

    [TestMethod]
    public void TestRunnerDiscoveryRequiresTheSameInstallationAndSession()
    {
        using var process = Process.GetCurrentProcess();
        var executable = Environment.ProcessPath!;
        Assert.IsTrue(RunnerModuleStateClient.IsMatchingRunner(process, process.SessionId, executable.ToUpperInvariant()));
        Assert.IsFalse(RunnerModuleStateClient.IsMatchingRunner(process, process.SessionId, executable + ".other"));
        Assert.IsFalse(RunnerModuleStateClient.IsMatchingRunner(process, process.SessionId + 1, executable));
    }

    [TestMethod]
    public void TestRunnerDiscoveryIgnoresUnavailableProcesses()
    {
        using var process = new Process();
        Assert.IsFalse(RunnerModuleStateClient.IsMatchingRunner(process, Process.GetCurrentProcess().SessionId, "PowerToys.exe"));
    }

    [TestMethod]
    public void TestRunnerDiscoveryProbesPastSpecialModeProcessesWithoutWaitingForTheirPipe()
    {
        var available = Random.Shared.Next(1_000_000, int.MaxValue - 1);
        using var server = new NamedPipeServerStream($"powertoys_settings_cli_{available}", PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var connected = server.WaitForConnectionAsync(timeout.Token);
        var connection = RunnerModuleStateClient.Connect(new[] { available + 1, available }, timeout.Token);
        using var client = connection.Pipe;
        connected.GetAwaiter().GetResult();
        Assert.AreEqual(available, connection.RunnerPid);
    }

    [TestMethod]
    public void TestRunnerDiscoveryTimesOutWhenNoCandidateHasAPipe()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        Assert.ThrowsException<OperationCanceledException>(() =>
            RunnerModuleStateClient.Connect(new[] { -1, -2 }, timeout.Token));
    }

    [DataTestMethod]
    [DataRow("enable")]
    [DataRow("disable")]
    [DataRow("status")]
    public void TestCommandParsingReportsMissingArguments(string command)
    {
        var parseResult = Program.CreateRootCommand().Parse([command]);

        Assert.IsTrue(parseResult.Errors.Count > 0);
    }

    [DataTestMethod]
    [DataRow(new string[] { "list" }, "list")]
    [DataRow(new string[] { "status", "FancyZones" }, "status")]
    [DataRow(new string[] { "enable", "FancyZones" }, "enable")]
    [DataRow(new string[] { "disable", "FancyZones" }, "disable")]
    [DataRow(new string[] { "--help" }, "help")]
    [DataRow(new string[] { "unexpected", "sensitive-value" }, "unknown")]
    [DataRow(new string[] { }, "none")]
    public void TestTelemetryCommandNameDoesNotIncludeArguments(string[] args, string expected)
    {
        Assert.AreEqual(expected, Program.GetTelemetryCommandName(args));
    }
}
