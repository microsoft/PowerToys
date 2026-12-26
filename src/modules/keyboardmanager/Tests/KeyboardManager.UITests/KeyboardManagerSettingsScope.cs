// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.KeyboardManager.UITests;

internal sealed class KeyboardManagerSettingsScope : IDisposable
{
    private readonly Dictionary<string, FileSnapshot> snapshots;
    private readonly bool originalModuleEnabled;
    private bool disposed;

    public KeyboardManagerSettingsScope()
    {
        if (KeyboardManagerTestBase.IsHostRun)
        {
            using var runner = System.Diagnostics.Process.GetProcessesByName("PowerToys").Single();
            using var settings = System.Diagnostics.Process.GetProcessesByName("PowerToys.Settings").Single();
            if (runner.SessionId != System.Diagnostics.Process.GetCurrentProcess().SessionId ||
                settings.SessionId != runner.SessionId ||
                System.Diagnostics.Process.GetProcessesByName(KeyboardManagerTestConstants.EditorProcessName).Length != 0)
            {
                throw new InvalidOperationException("Host execution requires an existing same-session Runner/Settings and no borrowed editor.");
            }

            var globalPath = Path.Combine(Microsoft.PowerToys.UITest.SettingsConfigHelper.PowerToysSettingsRoot, "settings.json");
            var global = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(globalPath));
            originalModuleEnabled = global?["enabled"]?[KeyboardManagerTestConstants.ModuleName]?.GetValue<bool>() == true;
        }

        snapshots = KeyboardManagerSettings.ManagedPaths.ToDictionary(path => path, FileSnapshot.Capture);
        try
        {
            KeyboardManagerSettings.ConfigureUnifiedEditorBaseline();
        }
        catch (Exception setupException)
        {
            try
            {
                RestoreSettings();
            }
            catch (Exception restoreException)
            {
                throw new AggregateException(
                    "Keyboard Manager test setup failed and its settings could not be fully restored.",
                    setupException,
                    restoreException);
            }

            throw;
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        if (!KeyboardManagerTestBase.CloseEditor())
        {
            throw new InvalidOperationException("The Keyboard Manager editor process survived class cleanup; settings were not restored to avoid a write race.");
        }

        try
        {
            if (KeyboardManagerTestBase.IsHostRun)
            {
                var settings = Microsoft.PowerToys.UITest.Session.FromProcess("PowerToys.Settings");
                settings.Find<Microsoft.PowerToys.UITest.ToggleSwitch>(Microsoft.PowerToys.UITest.By.Name(KeyboardManagerTestConstants.ModuleName)).Toggle(originalModuleEnabled);
            }
        }
        finally
        {
            RestoreSettings();
        }
    }

    private void RestoreSettings()
    {
        var failures = new List<Exception>();
        foreach (var (path, snapshot) in snapshots)
        {
            try
            {
                snapshot.Restore(path);
            }
            catch (Exception exception)
            {
                failures.Add(new IOException($"Could not restore '{path}'.", exception));
            }
        }

        try
        {
            KeyboardManagerSettings.SignalSettingsChanged();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        if (KeyboardManagerTestBase.IsHostRun && failures.Count == 0)
        {
            try
            {
                RefreshRestoredSettings();
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException("Keyboard Manager settings could not be fully restored.", failures);
        }
    }

    private void RefreshRestoredSettings()
    {
        var originalSettings = snapshots[KeyboardManagerSettings.ModuleSettingsPath].Content;
        var useNewEditor = originalSettings is null ||
            (System.Text.Json.Nodes.JsonNode.Parse(originalSettings)?["properties"]?["useNewEditor"]?.GetValue<bool>() ?? true);
        var settings = Microsoft.PowerToys.UITest.Session.FromProcess("PowerToys.Settings");

        // The borrowed page holds test settings even after the files and engine are restored.
        settings.Find<Microsoft.PowerToys.UITest.NavigationViewItem>(Microsoft.PowerToys.UITest.By.AccessibilityId("GeneralNavItem"), timeoutMS: 10_000)
            .Invoke(msPostAction: 0);
        if (!settings.WaitFor(
            () => !settings.Has<Microsoft.PowerToys.UITest.ToggleSwitch>(Microsoft.PowerToys.UITest.By.Name(KeyboardManagerTestConstants.ModuleName), timeoutMS: 500),
            timeoutMS: 15_000,
            pollIntervalMS: 250))
        {
            throw new InvalidOperationException("Settings did not leave the borrowed Keyboard Manager page during restoration.");
        }

        if (!settings.Has(Microsoft.PowerToys.UITest.By.AccessibilityId("KeyboardManagerNavItem"), timeoutMS: 500))
        {
            settings.Find<Microsoft.PowerToys.UITest.NavigationViewItem>(Microsoft.PowerToys.UITest.By.AccessibilityId("InputOutputNavItem"), timeoutMS: 10_000)
                .Invoke(msPostAction: 0);
        }

        settings.Find<Microsoft.PowerToys.UITest.NavigationViewItem>(Microsoft.PowerToys.UITest.By.AccessibilityId("KeyboardManagerNavItem"), timeoutMS: 10_000)
            .Invoke(msPostAction: 0);
        if (!settings.WaitFor(
            () => settings.Has<Microsoft.PowerToys.UITest.ToggleSwitch>(Microsoft.PowerToys.UITest.By.Name(KeyboardManagerTestConstants.ModuleName), timeoutMS: 500) &&
                settings.Find<Microsoft.PowerToys.UITest.ToggleSwitch>(Microsoft.PowerToys.UITest.By.Name(KeyboardManagerTestConstants.ModuleName), timeoutMS: 500).IsOn == originalModuleEnabled &&
                (useNewEditor
                    ? settings.Has(Microsoft.PowerToys.UITest.By.AccessibilityId("KeyboardManagerLaunchEditorButton"), timeoutMS: 500) ||
                        settings.Has<Microsoft.PowerToys.UITest.Button>(Microsoft.PowerToys.UITest.By.Name("Open editor"), timeoutMS: 500)
                    : settings.Has(Microsoft.PowerToys.UITest.By.Name("KeyboardManagerRemapKeyboardButton"), timeoutMS: 500) ||
                        settings.Has(Microsoft.PowerToys.UITest.By.Name("Remap a key"), timeoutMS: 500)) &&
                snapshots.All(entry => entry.Value.Matches(entry.Key)),
            timeoutMS: 15_000,
            pollIntervalMS: 250))
        {
            throw new InvalidOperationException("The recreated Keyboard Manager page did not retain the original enabled, editor preference, shortcut, and profile settings.");
        }
    }

    private sealed record FileSnapshot(bool Existed, byte[]? Content)
    {
        public static FileSnapshot Capture(string path) =>
            File.Exists(path)
                ? new FileSnapshot(true, File.ReadAllBytes(path))
                : new FileSnapshot(false, null);

        public bool Matches(string path) =>
            Existed
                ? File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(Content)
                : !File.Exists(path);

        public void Restore(string path)
        {
            if (!Existed)
            {
                File.Delete(path);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, Content!);
        }
    }
}
