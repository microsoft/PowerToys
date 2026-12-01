// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.PowerToys.UITest.Next;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.EnvironmentVariables.UITests;

[TestClass]
[TestCategory("EnvironmentVariables")]
[DoNotParallelize]
public sealed class EnvironmentVariablesTests : UITestBase
{
    private static TestState state = null!;
    private static bool ownsPreparedScope;
    private EditorUi editor = null!;
    private string prefix = string.Empty;

    public EnvironmentVariablesTests()
        : base(PowerToysModule.PowerToysSettings, enableModules: ["EnvironmentVariables"])
    {
    }

    [ClassInitialize]
    public static void InitializeState(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        state = new TestState();
    }

    [ClassCleanup(ClassCleanupBehavior.EndOfClass)]
    public static void RestoreState()
    {
        try
        {
            // Initialization can fail before per-test cleanup runs; retain the owned-scope safety net.
            StopPreparedScope();
        }
        finally
        {
            state?.Dispose();
        }
    }

    protected override void PrepareTestState()
    {
        // CI agents can launch the test host elevated. Use the Runner's supported opt-out before
        // attaching Settings, rather than attempting to invoke its disabled administrator switch.
        // TestState journals the original global settings before this baseline is changed.
        TestState.ConfigureNonElevatedRunner();
        ownsPreparedScope = true;
        StartRunner("--dont-elevate");
        var ready = WaitHelper.WaitForStable(
            () =>
            {
                var processes = Process.GetProcessesByName("PowerToys");
                try
                {
                    return processes.Length == 1 && ElevationHelper.IsProcessElevated(processes[0].Id) == false;
                }
                finally
                {
                    foreach (var process in processes)
                    {
                        process.Dispose();
                    }
                }
            },
            match => match,
            timeoutMS: 60_000,
            requiredConsecutiveMatches: 3,
            pollIntervalMS: 200);
        Assert.IsTrue(ready.Succeeded, "The Runner did not establish a non-elevated instance.");

        StartRunner("--open-settings");
        var settings = WindowsFinder.WaitForWindowByApp("PowerToys.Settings", window => window.Width > 400 && window.Height > 300, timeoutMS: 90_000);
        Assert.IsNotNull(settings, "The non-elevated Runner did not open Settings.");
        Assert.IsFalse(settings.IsElevated, "Settings must be non-elevated so the administrator launch option is editable.");
    }

    private void StartRunner(string arguments)
    {
        string executable = SessionHelper.GetExecutablePath(PowerToysModule.Runner);
        TestContext.WriteLine($"[{DateTime.UtcNow:HH:mm:ss.fff}] Starting Runner {arguments}");
        using var process = Process.Start(new ProcessStartInfo(executable, arguments)
        {
            WorkingDirectory = Path.GetDirectoryName(executable),
            UseShellExecute = true,
        });
        Assert.IsNotNull(process, "The Runner launch did not return a process.");
    }

    private static void StopPreparedScope()
    {
        if (!ownsPreparedScope)
        {
            return;
        }

        Assert.IsTrue(WindowControl.TryKillProcessTreeByNameAndWait("PowerToys.Settings", 10_000), "Could not close the test-owned Settings process.");
        Assert.IsTrue(WindowControl.TryKillProcessTreeByNameAndWait("PowerToys", 10_000), "Could not close the test-owned Runner process.");
        ownsPreparedScope = false;
    }

    [TestInitialize]
    public void OpenEditor()
    {
        state.Reset();
        prefix = $"PTUITest_{Guid.NewGuid():N}";
        LaunchEditor();
    }

    [TestCleanup]
    public async Task RestoreTestState()
    {
        try
        {
            await CaptureFailureArtifactsBeforeCleanupAsync();
            if (TestContext.CurrentTestOutcome != UnitTestOutcome.Passed && editor is not null)
            {
                TryCaptureEditorTree();
            }
        }
        finally
        {
            try
            {
                state.Reset();
            }
            finally
            {
                StopPreparedScope();
            }
        }
    }

    private void TryCaptureEditorTree()
    {
        try
        {
            string? directory = TestContext.TestRunResultsDirectory;
            if (string.IsNullOrWhiteSpace(directory))
            {
                TestContext.WriteLine("The test results directory is unavailable; using temporary storage for the editor diagnostic.");
                directory = Path.GetTempPath();
            }

            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, $"{TestContext.TestName}-{Guid.NewGuid():N}-editor.json");
            File.WriteAllText(path, editor.Session.Inspect(depth: 30).GetRawText());
            TestContext.AddResultFile(path);
        }
        catch (Exception error) when (error is AssertFailedException or IOException or UnauthorizedAccessException or TimeoutException or Win32Exception or InvalidOperationException or ArgumentException or JsonException)
        {
            TestContext.WriteLine($"Could not capture the editor UIA diagnostic: {error.Message}");
        }
    }

    [TestMethod]
    public void StandardUserCannotEditSystemVariables()
    {
        Assert.IsTrue(
            WindowHelper.IsWindowMaximized(new IntPtr(editor.Session.WindowHandle)),
            "The editor must be maximized, matching the Settings window's default state.");
        Assert.IsFalse(editor.Session.IsElevated, "Launch as administrator OFF must launch a non-elevated editor.");
        Assert.IsTrue(editor.Session.Find<Button>(By.AccessibilityId("AddDefaultVariableUserBtn")).IsEnabled);
        Assert.IsFalse(editor.Session.Find<Button>(By.AccessibilityId("AddDefaultVariableSystemBtn")).IsEnabled);

        // Off-screen variable rows can legitimately have empty bounds. Exercise the CLI geometry
        // contract on the visible window, independently of list length, scroll position, or DPI.
        var root = editor.Session.Inspect(depth: 1).GetProperty("windows")[0].GetProperty("elements")[0];
        var rootSelector = EditorUi.Property(root, "selector");
        var liveBounds = editor.Session.Find<Window>(By.Slug(rootSelector));
        Assert.IsTrue(
            liveBounds.Width > 0 && liveBounds.Height > 0,
            $"Live winapp ui inspect must preserve visible window bounds for {rootSelector}; got {liveBounds.Width}x{liveBounds.Height}.");

        var system = editor.ExpandDefaultSet(EnvironmentVariableTarget.Machine);
        var path = editor.VariableCard(system, "Path");
        editor.Step($"Checking System PATH editability independently of row geometry ({path.Width}x{path.Height}).");
        var options = editor.Child<Button>(path, "Button", automationId: "VariableOptionsButton");
        Assert.IsFalse(options.IsEnabled, "System variables must be read-only.");
        Assert.IsFalse(string.IsNullOrWhiteSpace(options.Name), "Variable options must expose an accessible name.");
    }

    [TestMethod]
    public void UserVariableCrudUpdatesAppliedVariables()
    {
        string name = Track("User");
        editor.AddUserVariableAndVerify(name, "original");
        editor.VariableMenu(EnvironmentVariableTarget.User, name, "Edit");
        editor.Session.Find<TextBox>(By.AccessibilityId("EditVariableDialogValueTxtBox")).SetText("edited");
        editor.SaveDialog();
        EditorUi.AssertUserVariable(name, "edited");
        editor.AssertAppliedVariable(name, "edited");
        editor.VariableMenu(EnvironmentVariableTarget.User, name, "Remove");
        editor.ConfirmRemoval();
        EditorUi.AssertUserVariable(name, null);
        editor.AssertAppliedVariable(name, null);
    }

    [TestMethod]
    public void ProfilePathRowEditPersistsAcrossReopen()
    {
        string profile = prefix + "_PathEditor";
        editor.CreateProfileAndVerify(profile, false, ("PATH", "path1;path2;path3"));
        editor.AssertPathList(profile, "path1", "path2", "path3");
        editor.VariableMenu(profile, "PATH", "Edit");

        editor.PathEntryMenu(1, "InsertBefore");
        editor.SetPathEntry(1, "before");
        editor.AssertPathEditor("path1;before;path2;path3");
        editor.SaveDialog();
        editor.AssertProfile(profile, false, ("PATH", "path1;before;path2;path3"));

        editor.Step("Closing and reopening the editor to read persisted profile state");
        WindowControl.TryCloseByApp(TestState.ProcessName);
        EditorUi.Wait(() => WindowsFinder.ListByApp(TestState.ProcessName).Count == 0, "The editor window did not close.");
        LaunchEditor();
        editor.AssertProfile(profile, false, ("PATH", "path1;before;path2;path3"));
        Assert.IsFalse(editor.Child<ToggleSwitch>(editor.Expander(profile), "ToggleSwitch").IsOn);
        editor.AssertPathList(profile, "path1", "before", "path2", "path3");

        editor.RemoveProfileAndVerify(profile);
    }

    private void LaunchEditor()
    {
        TestContext.WriteLine($"[{DateTime.UtcNow:HH:mm:ss.fff}] Launching Environment Variables from Settings with administrator mode OFF.");
        if (!Session.Has(By.AccessibilityId("EnvironmentVariablesNavItem"), 500))
        {
            Session.Find<NavigationViewItem>(By.AccessibilityId("AdvancedNavItem")).Click(msPostAction: 0);
        }

        Session.Find<NavigationViewItem>(By.AccessibilityId("EnvironmentVariablesNavItem")).Click(msPostAction: 0);
        var settings = new EditorUi(Session, TestContext);
        var adminCard = Session.Find<Element>(By.AccessibilityId("EnvironmentVariablesToggleLaunchAdministrator"));
        EditorUi.SetToggle(settings.Child<ToggleSwitch>(adminCard, "ToggleSwitch"), false);
        var launchCard = Session.Find<Element>(By.AccessibilityId("EnvironmentVariablesLaunchButtonControl"));
        launchCard.Focus();
        Assert.IsTrue(
            WindowControl.WaitForForeground(new IntPtr(Session.WindowHandle), timeoutMS: 10_000),
            $"Settings must own foreground before clicking its launch card: {WindowControl.GetForegroundWindowInfo()}");
        launchCard.Click(msPostAction: 0);
        var window = WindowsFinder.WaitForWindowByApp(TestState.ProcessName, candidate => candidate.Width > 400 && candidate.Height > 300, timeoutMS: 30_000);
        Assert.IsNotNull(window, "Environment Variables did not launch from Settings.");
        WindowHelper.MaximizeWindow(new IntPtr(window.WindowHandle));
        editor = new EditorUi(window, TestContext);
        Assert.IsTrue(window.WaitForElement(By.AccessibilityId("AddDefaultVariableUserBtn"), 15_000), "The editor did not become ready.");
    }

    private string Track(string suffix)
    {
        string name = prefix + "_" + suffix;
        state.TrackUserVariable(name);
        Assert.IsNull(TestState.ReadUserVariable(name), "The unique fixture name must not replace an existing variable.");
        return name;
    }
}
