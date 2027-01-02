// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Enumerations;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerToys.DSC.Commands;
using PowerToys.DSC.DSCResources;
using PowerToys.DSC.Models.ResourceObjects;

namespace PowerToys.DSC.UnitTests.SettingsResourceTests;

[TestClass]
public sealed class SettingsResourcePowerOcrModuleTest : SettingsResourceModuleTest<PowerOcrSettings>
{
    public SettingsResourcePowerOcrModuleTest()
        : base(nameof(ModuleType.PowerOCR))
    {
    }

    [TestMethod]
    public void Set_UnsupportedCaptureMode_IsStoredAndReportedAsNormal()
    {
        // Arrange: start from Table so set has to write the file.
        var tableSettings = new PowerOcrSettings();
        tableSettings.Properties.DefaultCaptureMode = PowerOcrCaptureMode.Table;
        SettingsUtils.Default.SaveSettings(JsonSerializer.Serialize(tableSettings), PowerOcrSettings.ModuleName);
        var inputNode = JsonNode.Parse(JsonSerializer.Serialize(new SettingsResourceObject<PowerOcrSettings> { Settings = new PowerOcrSettings() }));
        inputNode["settings"]["properties"]["DefaultCaptureMode"] = 7;
        var input = inputNode.ToJsonString();

        // Act
        var setResult = ExecuteDscCommand<SetCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", input);
        var getResult = ExecuteDscCommand<GetCommand>("--resource", SettingsResource.ResourceName, "--module", Module);
        var testResult = ExecuteDscCommand<TestCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", input);

        // Assert
        Assert.IsTrue(setResult.Success);
        Assert.IsTrue(getResult.Success);
        Assert.IsTrue(testResult.Success);

        var (setState, setDiff) = setResult.OutputStateAndDiff<SettingsResourceObject<PowerOcrSettings>>();
        CollectionAssert.AreEqual(DiffSettings, setDiff);
        var getState = getResult.OutputState<SettingsResourceObject<PowerOcrSettings>>();
        var (testState, _) = testResult.OutputStateAndDiff<SettingsResourceObject<PowerOcrSettings>>();
        Assert.AreEqual(PowerOcrCaptureMode.Normal, setState.Settings.Properties.DefaultCaptureMode);
        Assert.AreEqual(PowerOcrCaptureMode.Normal, getState.Settings.Properties.DefaultCaptureMode);
        Assert.AreEqual(PowerOcrCaptureMode.Normal, SettingsUtils.Default.GetSettingsOrDefault<PowerOcrSettings>(PowerOcrSettings.ModuleName).Properties.DefaultCaptureMode);

        // The typed reads above go through the lenient converter, so also check the raw numbers the product wrote.
        Assert.AreEqual(0, ReadRawCaptureModeFromOutput(setResult.Output));
        Assert.AreEqual(0, ReadRawCaptureModeFromOutput(getResult.Output));
        Assert.AreEqual(0, ReadRawCaptureModeFromSettingsFile());

        Assert.IsTrue(testState.InDesiredState);
    }

    [TestMethod]
    public void Set_WithOnlyPreferredLanguage_ResetsCaptureModeToNormal()
    {
        // Arrange
        var tableSettings = new PowerOcrSettings();
        tableSettings.Properties.DefaultCaptureMode = PowerOcrCaptureMode.Table;
        SettingsUtils.Default.SaveSettings(JsonSerializer.Serialize(tableSettings), PowerOcrSettings.ModuleName);
        const string input = """{"settings":{"name":"TextExtractor","version":"1","properties":{"PreferredLanguage":"English"}}}""";

        // Act
        var result = ExecuteDscCommand<SetCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", input);

        // Assert: DSC v3 set replaces the whole settings object, so omitted properties return to their defaults.
        Assert.IsTrue(result.Success);
        var saved = SettingsUtils.Default.GetSettingsOrDefault<PowerOcrSettings>(PowerOcrSettings.ModuleName);
        Assert.AreEqual(PowerOcrCaptureMode.Normal, saved.Properties.DefaultCaptureMode);
        Assert.AreEqual("English", saved.Properties.PreferredLanguage);
        Assert.AreEqual(JsonSerializer.Serialize(saved.Properties.DefaultActivationShortcut), JsonSerializer.Serialize(saved.Properties.ActivationShortcut));
    }

    protected override Action<PowerOcrSettings> GetSettingsModifier()
    {
        return s =>
        {
            s.Properties.DefaultCaptureMode = PowerOcrCaptureMode.Table;
            s.Properties.PreferredLanguage = "English";
        };
    }

    private static int ReadRawCaptureModeFromOutput(string output)
    {
        var stateLine = output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)[0];
        return JsonNode.Parse(stateLine)["settings"]["properties"]["DefaultCaptureMode"].GetValue<int>();
    }

    private static int ReadRawCaptureModeFromSettingsFile()
    {
        var path = SettingsUtils.Default.GetSettingsFilePath(PowerOcrSettings.ModuleName);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return JsonNode.Parse(stream)["properties"]["DefaultCaptureMode"].GetValue<int>();
    }
}
