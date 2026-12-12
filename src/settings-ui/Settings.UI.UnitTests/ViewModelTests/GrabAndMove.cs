// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace ViewModelTests
{
    [TestClass]
    public class GrabAndMove
    {
        [TestMethod]
        public void LegacySettingsDefaultOppositeResizeModifierToCtrl()
        {
            const string Json = """{"properties":{"modifierKey":{"value":1},"useAltResize":{"value":false}}}""";
            var settings = JsonSerializer.Deserialize(Json, SettingsSerializationContext.Default.GrabAndMoveSettings);

            Assert.IsNotNull(settings);
            Assert.AreEqual(0, settings.Properties.OppositeResizeModifier.Value);
            Assert.AreEqual(1, settings.Properties.ModifierKey.Value);
            Assert.IsFalse(settings.Properties.UseAltResize.Value);
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(1)]
        [DataRow(2)]
        public void OppositeResizeModifierRoundTripsAndIsSentThroughIpc(int selection)
        {
            var repository = new Mock<ISettingsRepository<GeneralSettings>>();
            repository.SetupGet(value => value.SettingsConfig).Returns(new GeneralSettings());
            var settings = new GrabAndMoveSettings();
            settings.Properties.OppositeResizeModifier.Value = (selection + 1) % 3;
            string message = null;
            var viewModel = new GrabAndMoveViewModel(repository.Object, settings, json =>
            {
                message = json;
                return 0;
            });

            viewModel.OppositeResizeModifier = selection;

            Assert.AreEqual(selection, settings.Properties.OppositeResizeModifier.Value);
            Assert.IsNotNull(message);
            using var ipc = JsonDocument.Parse(message);
            Assert.AreEqual(selection, ipc.RootElement.GetProperty("powertoys").GetProperty("GrabAndMove")
                .GetProperty("properties").GetProperty("oppositeResizeModifier").GetProperty("value").GetInt32());
            var reloaded = JsonSerializer.Deserialize(settings.ToJsonString(), SettingsSerializationContext.Default.GrabAndMoveSettings);
            Assert.IsNotNull(reloaded);
            Assert.AreEqual(selection, reloaded.Properties.OppositeResizeModifier.Value);
        }

        [TestMethod]
        [DataRow(-1)]
        [DataRow(3)]
        public void InvalidPersistedModifierFallsBackToCtrlAndInvalidSelectionIsIgnored(int invalid)
        {
            var repository = new Mock<ISettingsRepository<GeneralSettings>>();
            repository.SetupGet(value => value.SettingsConfig).Returns(new GeneralSettings());
            var settings = new GrabAndMoveSettings();
            settings.Properties.OppositeResizeModifier.Value = invalid;
            var calls = 0;
            var viewModel = new GrabAndMoveViewModel(repository.Object, settings, _ => ++calls);

            Assert.AreEqual(0, viewModel.OppositeResizeModifier);
            viewModel.OppositeResizeModifier = invalid;
            Assert.AreEqual(0, viewModel.OppositeResizeModifier);
            Assert.AreEqual(0, calls);
        }
    }
}
