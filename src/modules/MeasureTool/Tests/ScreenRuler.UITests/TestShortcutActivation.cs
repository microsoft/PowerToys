// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ScreenRuler.UITests;

[TestClass]
public class TestShortcutActivation : UITestBase
{
    private static readonly Key[] DefaultActivationKeys = { Key.LWin, Key.Ctrl, Key.Shift, Key.M };
    private static readonly string[] CleanupProcessNames =
    {
        TestHelper.ScreenRulerProcess,
        "PowerToys.Settings",
        "PowerToys",
    };

    private IDisposable? moduleSettingsSnapshot;
    private IDisposable? logSettingsSnapshot;

    public TestShortcutActivation()
        : base(PowerToysModule.PowerToysSettings, WindowSize.Large, enableModules: new[] { TestHelper.ModuleSettingsKey })
    {
    }

    protected override IReadOnlyList<string> StaleProcessNames { get; } = new[]
    {
        "PowerToys",
        "PowerToys.Settings",
        "PowerToys.FancyZonesEditor",
        TestHelper.ScreenRulerProcess,
    };

    protected override void PrepareTestState()
    {
        moduleSettingsSnapshot = SettingsConfigHelper.PreserveModuleSettings(TestHelper.ModuleSettingsKey);
        if (string.Equals(TestContext.TestName, nameof(TestClearedActivationShortcutPersistsAcrossRunnerRestart), StringComparison.Ordinal))
        {
            var logSettingsPath = Path.Combine(
                SettingsConfigHelper.PowerToysSettingsRoot,
                "log_settings.json");
            logSettingsSnapshot = SettingsConfigHelper.PreserveFile(logSettingsPath);
            Directory.CreateDirectory(SettingsConfigHelper.PowerToysSettingsRoot);
            File.WriteAllText(logSettingsPath, "{\"logLevel\":\"trace\"}");

            var settingsPath = Path.Combine(
                SettingsConfigHelper.PowerToysSettingsRoot,
                TestHelper.ModuleSettingsKey,
                "settings.json");
            if (File.Exists(settingsPath))
            {
                File.Delete(settingsPath);
            }
        }
    }

    [TestCleanup]
    public async Task RestoreModuleSettings()
    {
        try
        {
            await CaptureFailureArtifactsBeforeCleanupAsync();
        }
        finally
        {
            try
            {
                TestHelper.CloseScreenRulerUI(this);
                if (moduleSettingsSnapshot is not null || logSettingsSnapshot is not null)
                {
                    foreach (var processName in CleanupProcessNames)
                    {
                        WindowControl.TryKillProcessTreeByNameAndWait(processName);
                    }
                }
            }
            finally
            {
                try
                {
                    moduleSettingsSnapshot?.Dispose();
                    moduleSettingsSnapshot = null;
                }
                finally
                {
                    logSettingsSnapshot?.Dispose();
                    logSettingsSnapshot = null;
                }
            }
        }
    }

    [TestMethod]
    [TestCategory("Activation")]
    public void TestScreenRulerShortcutActivation()
    {
        var activationKeys = TestHelper.InitializeTest(this, "activation test");

        try
        {
            // Test 1: pressing the activation shortcut shows the toolbar.
            Assert.IsTrue(
                TestHelper.SendShortcutUntilVisible(this, activationKeys),
                $"ScreenRulerUI should appear after pressing activation shortcut: {string.Join(" + ", activationKeys)}");

            // Test 2: pressing the activation shortcut again hides the toolbar (it's a toggle).
            KeyboardHelper.SendKeys(activationKeys);
            Assert.IsTrue(
                TestHelper.WaitForScreenRulerUIToDisappear(this, 3000),
                $"ScreenRulerUI should disappear after pressing activation shortcut again: {string.Join(" + ", activationKeys)}");

            // Test 3: while disabled, the shortcut must not activate the utility.
            // testBase.Session already targets the Settings window, so no re-attach is needed
            // (winappcli targets by hwnd/process, not foreground).
            TestHelper.SetAndVerifyScreenRulerToggle(this, enable: false, "disabled state test");
            KeyboardHelper.SendKeys(activationKeys);
            Thread.Sleep(1500);
            Assert.IsFalse(
                TestHelper.IsScreenRulerUIOpen(this),
                "ScreenRulerUI should not appear when Screen Ruler is disabled");

            // Test 4: re-enable and confirm the shortcut activates it again.
            TestHelper.SetAndVerifyScreenRulerToggle(this, enable: true, "re-enabled state test");
            Assert.IsTrue(
                TestHelper.SendShortcutUntilVisible(this, activationKeys),
                $"ScreenRulerUI should appear after re-enabling and pressing activation shortcut: {string.Join(" + ", activationKeys)}");

            // Test 5: the utility can be closed via the cleanup helper.
            TestHelper.CloseScreenRulerUI(this);
            Assert.IsTrue(
                TestHelper.WaitForScreenRulerUIToDisappear(this, 3000),
                "ScreenRulerUI should close after calling CloseScreenRulerUI");
        }
        finally
        {
            TestHelper.CleanupTest(this);
        }
    }

    [TestMethod]
    [TestCategory("Activation")]
    public void TestClearedActivationShortcutPersistsAcrossRunnerRestart()
    {
        TestHelper.InitializeSettingsPage(this, "cleared activation shortcut test");

        try
        {
            // Confirm the default virtual-key chord activates Screen Ruler while enabled before clearing it.
            Assert.IsTrue(
                TestHelper.SendChordUntilVisible(this, DefaultActivationKeys),
                $"ScreenRulerUI should appear before clearing the shortcut: {string.Join(" + ", DefaultActivationKeys)}");
            TestHelper.CloseScreenRulerUI(this);
            Assert.IsTrue(
                TestHelper.WaitForScreenRulerUIToDisappear(this, 3000),
                "ScreenRulerUI should close before clearing the activation shortcut.");

            // Clear the shortcut in Settings while keeping Screen Ruler enabled.
            TestHelper.ClearActivationShortcut(this);
            Assert.IsTrue(
                Session.Find<ToggleSwitch>(By.AccessibilityId("Toggle_ScreenRuler"), 5000).IsOn,
                "Clearing the activation shortcut should not disable Screen Ruler.");

            // Immediately after clearing, pressing the default chord with Screen Ruler still enabled must not open it.
            AssertDefaultShortcutDoesNotActivate(DefaultActivationKeys, "immediately after clearing the shortcut");

            // Restart Runner (and Settings) with Screen Ruler still enabled, then verify the cleared binding persists.
            RestartScope();
            TestHelper.LaunchFromSetting(this);
            Assert.IsTrue(
                Session.Find<ToggleSwitch>(By.AccessibilityId("Toggle_ScreenRuler"), 5000).IsOn,
                "Screen Ruler should remain enabled after restarting Runner.");
            TestHelper.WaitForClearedActivationShortcutOnDisk(requireRunnerVersion: true);
            TestHelper.AssertClearedActivationShortcutInUI(this);
            Assert.IsTrue(
                NamedEventHelper.WaitUntilAvailable(TestHelper.MeasureToolTriggerEvent, 15_000),
                "Screen Ruler module interface did not recreate its trigger event after Runner restarted.");

            // Wait for Runner to finish arming its global keyboard hook before sending the default chord.
            Thread.Sleep(1500);
            AssertDefaultShortcutDoesNotActivate(DefaultActivationKeys, "after restarting Runner");

            // Confirm the module itself remained enabled and can still be activated without a hotkey binding.
            Assert.IsTrue(
                NamedEventHelper.TrySignal(TestHelper.MeasureToolTriggerEvent),
                "Could not signal the Screen Ruler trigger event after Runner restarted.");
            Assert.IsTrue(
                TestHelper.WaitForScreenRulerUI(this, 5000),
                "Screen Ruler should remain enabled and activatable via its trigger event when its shortcut is cleared.");
            TestHelper.CloseScreenRulerUI(this);
            Assert.IsTrue(
                TestHelper.WaitForScreenRulerUIToDisappear(this, 3000),
                "ScreenRulerUI should close after trigger-event verification.");
        }
        finally
        {
            TestHelper.CleanupTest(this);
        }
    }

    private void AssertDefaultShortcutDoesNotActivate(Key[] activationKeys, string stage)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            KeyboardHelper.SendChord(activationKeys);
            Assert.IsFalse(
                TestHelper.WaitForScreenRulerUI(this, 1500),
                $"ScreenRulerUI should not open from the default shortcut ({string.Join(" + ", activationKeys)}) while enabled {stage}.");
        }
    }
}
