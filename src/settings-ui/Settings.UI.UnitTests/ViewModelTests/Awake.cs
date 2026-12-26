// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace ViewModelTests;

[TestClass]
public class Awake
{
    [TestMethod]
    public void ActivationShortcut_ResetRestoresDefaultAndNotifies()
    {
        var settingsUtils = CreateSettingsUtils(new AwakeSettings());
        var ipcMessages = new List<string>();
        using var viewModel = new AwakeViewModel(settingsUtils.Object, CaptureIpc(ipcMessages));

        viewModel.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x4B); // Ctrl+Alt+K
        settingsUtils.Invocations.Clear();
        ipcMessages.Clear();
        var changedProperties = new List<string>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        viewModel.ActivationShortcut = null;

        var expected = new AwakeProperties().DefaultActivationShortcut;
        AssertSameKeys(expected, viewModel.ActivationShortcut);
        Assert.AreSame(viewModel.ActivationShortcut, viewModel.GetAllHotkeySettings()[AwakeSettings.ModuleName].Single());
        CollectionAssert.Contains(changedProperties, nameof(AwakeViewModel.ActivationShortcut));
        Assert.AreEqual(1, ipcMessages.Count);
        AssertSameKeys(expected, GetSavedSettings(settingsUtils).Properties.ActivationShortcut);

        // Resetting when already at the default must still notify so ShortcutControl receives the value back.
        changedProperties.Clear();
        viewModel.ActivationShortcut = null;

        CollectionAssert.Contains(changedProperties, nameof(AwakeViewModel.ActivationShortcut));
        AssertSameKeys(expected, viewModel.ActivationShortcut);
    }

    [TestMethod]
    public void ActivationShortcut_ClearAssignsEmptyHotkey()
    {
        var settingsUtils = CreateSettingsUtils(new AwakeSettings());
        using var viewModel = new AwakeViewModel(settingsUtils.Object, _ => 0);

        viewModel.ActivationShortcut = new HotkeySettings();

        Assert.IsTrue(viewModel.ActivationShortcut.IsEmpty());
        Assert.IsTrue(GetSavedSettings(settingsUtils).Properties.ActivationShortcut.IsEmpty());
    }

    [TestMethod]
    public void ActivationShortcut_SaveKeepsTheSessionStartedFromTheFlyout()
    {
        var loadedWithPage = new AwakeSettings();
        var writtenByFlyout = new AwakeSettings();
        writtenByFlyout.Properties.Mode = AwakeMode.TIMED;
        writtenByFlyout.Properties.IntervalHours = 2;
        writtenByFlyout.Properties.KeepDisplayOn = true;
        var settingsUtils = CreateSettingsUtils(loadedWithPage, writtenByFlyout);
        var ipcMessages = new List<string>();
        using var viewModel = new AwakeViewModel(settingsUtils.Object, CaptureIpc(ipcMessages));

        var shortcut = new HotkeySettings(true, false, true, false, 0x4B); // Win+Alt+K
        viewModel.ActivationShortcut = shortcut;

        var saved = GetSavedSettings(settingsUtils);
        Assert.AreEqual(AwakeMode.TIMED, saved.Properties.Mode);
        Assert.AreEqual(2u, saved.Properties.IntervalHours);
        Assert.IsTrue(saved.Properties.KeepDisplayOn);
        AssertSameKeys(shortcut, saved.Properties.ActivationShortcut);
        var sent = JsonNode.Parse(ipcMessages.Single())["powertoys"]["Awake"]["properties"];
        Assert.AreEqual((int)AwakeMode.TIMED, sent["mode"].GetValue<int>());
        Assert.AreEqual(0x4B, sent["activationShortcut"]["code"].GetValue<int>());
    }

    private static Mock<SettingsUtils> CreateSettingsUtils(AwakeSettings first, AwakeSettings next = null)
    {
        // The first read is the copy loaded with the page; later reads see what is on disk then.
        var reads = 0;
        var settingsUtils = new Mock<SettingsUtils>(new FileSystem(), null);
        settingsUtils
            .Setup(utils => utils.GetSettingsOrDefault<AwakeSettings>(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(() => reads++ == 0 ? first : next ?? first);
        return settingsUtils;
    }

    private static Func<string, int> CaptureIpc(List<string> messages) => message =>
    {
        messages.Add(message);
        return 0;
    };

    private static void AssertSameKeys(HotkeySettings expected, HotkeySettings actual)
    {
        Assert.AreEqual(expected.Win, actual.Win);
        Assert.AreEqual(expected.Ctrl, actual.Ctrl);
        Assert.AreEqual(expected.Alt, actual.Alt);
        Assert.AreEqual(expected.Shift, actual.Shift);
        Assert.AreEqual(expected.Code, actual.Code);
    }

    private static AwakeSettings GetSavedSettings(Mock<SettingsUtils> settingsUtils)
    {
        var save = settingsUtils.Invocations.Last(invocation => invocation.Method.Name == nameof(SettingsUtils.SaveSettings));
        return JsonSerializer.Deserialize((string)save.Arguments[0], SettingsSerializationContext.Default.AwakeSettings);
    }
}
