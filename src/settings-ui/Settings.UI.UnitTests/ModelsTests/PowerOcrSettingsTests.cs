// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Enumerations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CommonLibTest
{
    [TestClass]
    public class PowerOcrSettingsTests
    {
        [TestMethod]
        [DataRow(0)]
        [DataRow(1)]
        [DataRow(2)]
        public void DefaultCaptureModeRoundTripPreservesValue(int value)
        {
            var settings = new PowerOcrSettings();
            settings.Properties.DefaultCaptureMode = (PowerOcrCaptureMode)value;

            var json = settings.ToJsonString();
            var deserialized = JsonSerializer.Deserialize(json, SettingsSerializationContext.Default.PowerOcrSettings);

            StringAssert.Contains(json, $"\"DefaultCaptureMode\":{value}", "The mode must be stored as a number.");
            Assert.IsNotNull(deserialized);
            Assert.AreEqual((PowerOcrCaptureMode)value, deserialized.Properties.DefaultCaptureMode);
        }

        [TestMethod]
        public void SettingsWithoutDefaultCaptureModeLoadAsNormal()
        {
            // Shape of a settings.json written before DefaultCaptureMode existed.
            const string json = """{"name":"TextExtractor","version":"1","properties":{"PreferredLanguage":"English"}}""";

            var settings = JsonSerializer.Deserialize(json, SettingsSerializationContext.Default.PowerOcrSettings);

            Assert.IsNotNull(settings);
            Assert.AreEqual(PowerOcrCaptureMode.Normal, settings.Properties.DefaultCaptureMode);
            Assert.AreEqual("English", settings.Properties.PreferredLanguage);
        }

        [TestMethod]
        [DataRow("7")]
        [DataRow("-1")]
        [DataRow("null")]
        [DataRow("2147483648")]
        [DataRow("1.5")]
        [DataRow("\"abc\"")]
        [DataRow("\"2\"")]
        [DataRow("true")]
        [DataRow("{\"value\":2}")]
        [DataRow("[2]")]
        [DataRow("{\"a\":[1,{\"b\":[2,3]}],\"c\":\"x\"}")]
        public void UnsupportedDefaultCaptureModeReadsAsNormalAndKeepsOtherProperties(string rawValue)
        {
            // PreferredLanguage comes after the bad value, so this also proves the reader stays aligned.
            var json = """{"name":"TextExtractor","version":"1","properties":{"DefaultCaptureMode":""" + rawValue + ""","PreferredLanguage":"English"}}""";

            var settings = JsonSerializer.Deserialize(json, SettingsSerializationContext.Default.PowerOcrSettings);

            Assert.IsNotNull(settings);
            Assert.AreEqual(PowerOcrCaptureMode.Normal, settings.Properties.DefaultCaptureMode);
            Assert.AreEqual("English", settings.Properties.PreferredLanguage);
        }

        [TestMethod]
        [DataRow("null")]
        [DataRow("\"abc\"")]
        [DataRow("{\"value\":2}")]
        public void LoadingSettingsWithUnsupportedCaptureModeKeepsFileAndOtherSettings(string rawValue)
        {
            var fs = new MockFileSystem();
            var utils = new SettingsUtils(fs);
            var source = new PowerOcrSettings();
            source.Properties.PreferredLanguage = "English";
            source.Properties.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x4F); // Ctrl+Alt+O
            var validJson = source.ToJsonString();
            var json = validJson.Replace("\"DefaultCaptureMode\":0", $"\"DefaultCaptureMode\":{rawValue}", StringComparison.Ordinal);
            Assert.AreNotEqual(validJson, json, "The test JSON must contain the unsupported value.");
            var path = utils.GetSettingsFilePath(PowerOcrSettings.ModuleName);
            fs.AddFile(path, new MockFileData(json));

            var settings = utils.GetSettingsOrDefault<PowerOcrSettings>(PowerOcrSettings.ModuleName);

            Assert.AreEqual(PowerOcrCaptureMode.Normal, settings.Properties.DefaultCaptureMode);
            Assert.AreEqual("English", settings.Properties.PreferredLanguage);
            Assert.IsTrue(settings.Properties.ActivationShortcut.Ctrl);
            Assert.IsTrue(settings.Properties.ActivationShortcut.Alt);
            Assert.IsFalse(settings.Properties.ActivationShortcut.Win);
            Assert.IsFalse(settings.Properties.ActivationShortcut.Shift);
            Assert.AreEqual(0x4F, settings.Properties.ActivationShortcut.Code);
            Assert.AreEqual(json, fs.File.ReadAllText(path), "The settings file must not be overwritten with defaults.");
        }
    }
}
