// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.Workspaces.UITests
{
    public sealed partial class WorkspacesTests
    {
        [TestMethod]
        [Ignore(WinUiMigrationIgnoreReason)]
        public void MoveExistingWindowsReusesTheOriginalProcessAndWindow()
        {
            var title = State.Prefix + "-reuse";
            var original = State.Fixture.OpenUnpackaged(title, TestContext);
            var startingBounds = NormalizedOuterBounds(new IntPtr(original.WindowHandle));
            var app = State.Application("Existing fixture", title);
            var target = app["position"]!;
            if (Math.Abs(startingBounds.X - target["X"]!.GetValue<int>()) <= 2 &&
                Math.Abs(startingBounds.Y - target["Y"]!.GetValue<int>()) <= 2)
            {
                target["X"] = target["X"]!.GetValue<int>() + 80;
                target["Y"] = target["Y"]!.GetValue<int>() + 60;
            }

            var project = State.Project("reuse", app);
            State.WriteProjects(project);
            OpenEditor();
            EditWorkspace(WorkspaceTestState.Text(project, "name"));
            SetCheck(Editor.Find<CheckBox>(By.Name("Move existing windows")), true);
            SaveWorkspace();
            LaunchWorkspace(WorkspaceTestState.Text(project, "name"));
            AssertPositioned(original, app);
            WaitForLaunchCompletion(project);
            CollectionAssert.AreEqual(new[] { original.ProcessId }, State.Fixture.ProcessIds().ToArray(), "Move existing windows launched a duplicate application.");
            var reused = State.Fixture.FindWindow(title);
            Assert.IsNotNull(reused, "Move existing windows closed the original window.");
            Assert.AreEqual(original.WindowHandle, reused.Hwnd, "Move existing windows replaced the existing HWND.");
        }

        [TestMethod]
        public void CancelLaunchStopsPendingAppsAndPreservesOpenedWindows()
        {
            var gateName = $@"Local\{State.Prefix}-cancel-gate";
            var startedName = $@"Local\{State.Prefix}-first-started";
            using var gate = new EventWaitHandle(false, EventResetMode.ManualReset, gateName);
            using var started = new EventWaitHandle(false, EventResetMode.ManualReset, startedName);
            var firstTitle = State.Prefix + "-opened";
            var first = State.Application("Opened fixture", firstTitle);
            first["maximized"] = true;
            var applications = new List<JsonObject> { first };
            applications.AddRange(PendingApplications(16, gateName, startedName));
            var project = State.Project("cancel-launch", applications.ToArray());
            State.WriteProjects(project);

            // Read launch attempts and cancellation from the same native log so in-flight Shell calls are allowed.
            var logSettingsPath = Path.Combine(SettingsConfigHelper.PowerToysSettingsRoot, "log_settings.json");
            using var restoreLogSettings = SettingsConfigHelper.PreserveFile(logSettingsPath);
            File.WriteAllText(logSettingsPath, """{"logLevel":"trace"}""");
            var launcherLogs = Path.Combine(WorkspaceTestState.DirectoryPath, "WorkspacesLauncher", "Logs");
            var launcherOffsets = CaptureLogOffsets(launcherLogs);

            // Use the same launcher entry point as a workspace shortcut.
            var productRoot = Path.GetDirectoryName(SessionHelper.GetExecutablePath(PowerToysModule.Runner))!;
            var start = new ProcessStartInfo(Path.Combine(productRoot, "PowerToys.WorkspacesLauncher.exe"))
            {
                UseShellExecute = false,
                WorkingDirectory = productRoot,
            };
            var projectId = WorkspaceTestState.Text(project, "id");
            start.ArgumentList.Add(projectId);
            start.ArgumentList.Add("1"); // InvokePoint.Shortcut
            using var launcher = Process.Start(start);
            Assert.IsNotNull(launcher);
            var opened = State.Fixture.WaitForWindow(firstTitle);
            AssertPositioned(opened, first);
            var openedBounds = WindowHelper.GetWindowBounds(new IntPtr(opened.WindowHandle));
            Assert.IsTrue(started.WaitOne(20_000), "The blocking fixture never reached its startup gate.");
            Step("Cancelling the launch with one window open and more applications pending.");
            var progress = LauncherWindow();
            using var ui = Process.GetProcessById(progress.ProcessId);
            var uiDirectory = Path.Combine(productRoot, "WinUI3Apps");
            Assert.AreEqual(Path.Combine(uiDirectory, "PowerToys.WorkspacesLauncherUI.exe"), NativeMethods.ProcessImagePath(ui), true, "The progress window must belong to the product under test.");
            var logVersion = FileVersionInfo.GetVersionInfo(Path.Combine(uiDirectory, "PowerToys.ManagedCommon.dll")).FileVersion!;
            var logDirectory = Path.Combine(WorkspaceTestState.DirectoryPath, "WorkspacesLauncherUI", logVersion);
            var logOffsets = CaptureLogOffsets(logDirectory);

            progress.Find<Button>(By.AccessibilityId("CancelButton"), 15_000).Invoke(msPostAction: 0);
            Assert.IsTrue(ui.WaitForExit(20_000), "Cancel launch did not close the progress UI.");
            Assert.IsTrue(launcher.WaitForExit(45_000), "Cancel launch did not stop the launch engine.");
            Assert.AreEqual(0, launcher.ExitCode, "The shortcut launcher must exit normally after cancellation.");
            var acknowledgement = $"Workspaces launcher acknowledged cancellation for UI process {ui.Id}.";
            Assert.IsTrue(ReadNewLogLines(logDirectory, logOffsets).Any(line => line.Contains(acknowledgement, StringComparison.Ordinal)), "The progress UI exited without receiving the launcher's cancellation acknowledgement.");
            var remaining = State.Fixture.FindWindow(firstTitle);
            Assert.IsNotNull(remaining, "Cancel launch closed an already-open application.");
            Assert.AreEqual(opened.WindowHandle, remaining.Hwnd, "Cancel launch replaced an already-open application.");
            Assert.AreEqual(openedBounds, WindowHelper.GetWindowBounds(new IntPtr(remaining.Hwnd)), "Cancel launch moved or resized an already-open application.");

            var launcherLines = ReadNewLogLines(launcherLogs, launcherOffsets).Where(line => line.Contains($"[p-{launcher.Id}]", StringComparison.Ordinal));
            AssertNoPendingAppLaunched(launcherLines, projectId, applications, State.Fixture.ProcessIds().Count);
        }

        private static Dictionary<string, long> CaptureLogOffsets(string logDirectory) => Directory.Exists(logDirectory)
            ? Directory.EnumerateFiles(logDirectory, "*.log", SearchOption.AllDirectories).ToDictionary(path => path, path => new FileInfo(path).Length)
            : [];

        private static void AssertNoPendingAppLaunched(IEnumerable<string> launcherLines, string projectId, IReadOnlyList<JsonObject> applications, int fixtureProcessCount)
        {
            var trace = launcherLines.ToList();
            var cancellation = trace.FindIndex(line => line.EndsWith($"Accepted UI cancellation for workspace {projectId}", StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(cancellation >= 0, "The native launcher did not record receiving this workspace's cancellation.");

            var admitted = new HashSet<string>(StringComparer.Ordinal);
            var launched = new HashSet<string>(StringComparer.Ordinal);
            foreach (var app in applications)
            {
                var name = WorkspaceTestState.Text(app, "application");
                var path = WorkspaceTestState.Text(app, "application-path");
                var begin = $"] Launching {name} at {path}";
                var success = $"] {name} launched at {path}";
                int attempt = -1;
                for (int i = 0; i < trace.Count; i++)
                {
                    if (trace[i].EndsWith(begin, StringComparison.OrdinalIgnoreCase))
                    {
                        attempt = i;
                        if (i < cancellation)
                        {
                            admitted.Add(name);
                        }
                    }
                    else if (trace[i].EndsWith(success, StringComparison.OrdinalIgnoreCase))
                    {
                        Assert.IsTrue(attempt >= 0 && attempt < cancellation, $"The launcher started '{name}' without a matching attempt before cancellation.");
                        Assert.IsTrue(launched.Add(name), $"The launcher started '{name}' more than once.");
                        attempt = -1;
                    }
                }
            }

            Assert.IsTrue(admitted.Count < applications.Count, "The workspace must still have pending applications when the launcher accepts cancellation.");
            Assert.AreEqual(launched.Count, fixtureProcessCount, "The launch trace must account for every test-owned fixture process.");
        }

        private static IEnumerable<string> ReadNewLogLines(string logDirectory, IReadOnlyDictionary<string, long> logOffsets)
        {
            foreach (var path in Directory.EnumerateFiles(logDirectory, "*.log", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var offset = logOffsets.GetValueOrDefault(path);
                if (new FileInfo(path).Length <= offset)
                {
                    continue;
                }

                using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                stream.Position = offset;
                using var reader = new StreamReader(stream);
                while (reader.ReadLine() is { } line)
                {
                    yield return line;
                }
            }
        }

        private void LaunchWorkspace(string name)
        {
            var card = WaitForCard(name);
            var launch = LaunchButtonsForCard(card);
            if (launch.Length != 1)
            {
                Step("Re-rendering the workspace list to restore the card's Launch button.");
                CloseEditor();
                OpenEditor();
                card = WaitForCard(name);
                launch = LaunchButtonsForCard(card);
            }

            Assert.HasCount(1, launch, "The workspace Launch button was not uniquely addressable.");
            Step($"Launching workspace '{name}' from its editor card.");
            launch[0].Invoke(msPostAction: 0);
        }

        private Button[] LaunchButtonsForCard(WorkspaceCard card) =>
            [.. Editor.FindAll<Button>(By.Name("Launch"), 5_000)
                .Where(button => button.Name == "Launch" && button.Y >= card.Y && button.Y <= card.Y + card.Height)];

        private Session LauncherWindow()
        {
            var progress = WindowsFinder.WaitForWindowByApp(LauncherUiProcess, window => window.Width > 200 && window.Height > 100, 30_000);
            Assert.IsNotNull(progress, "The launcher progress window did not appear.");
            Assert.IsTrue(progress.Has(By.AccessibilityId("CancelButton"), 15_000), "The progress window did not become interactive.");
            return progress;
        }

        private void SetCheck(CheckBox checkBox, bool value)
        {
            Step($"Setting '{checkBox.Name}' to {value}.");
            Assert.IsTrue(checkBox.IsEnabled, $"'{checkBox.Name}' is not available.");
            if (checkBox.IsChecked != value)
            {
                checkBox.Invoke(msPostAction: 0);
            }

            Assert.IsTrue(checkBox.WaitForProperty("ToggleState", value ? "On" : "Off", 10_000));
        }

        private IEnumerable<JsonObject> PendingApplications(int count, string gate, string? firstStarted = null)
        {
            for (var index = 1; index <= count; index++)
            {
                var title = $"{State.Prefix}-pending-{index:00}";
                var arguments = $"--title \"{title}\" --wait-event \"{gate}\"";
                if (index == 1 && firstStarted is not null)
                {
                    arguments += $" --started-event \"{firstStarted}\"";
                }

                yield return State.Application($"Pending fixture {index:00}", title, arguments);
            }
        }

        private static void WaitForLaunchCompletion(JsonObject project)
        {
            Assert.IsTrue(WaitForProcess(LauncherProcess, false, 60_000), "The workspace launch did not finish.");
            WorkspaceTestState.WaitForProject(
                WorkspaceTestState.Text(project, "id"),
                value => value["last-launched-time"]!.GetValue<long>() > 0);
        }

        private static void AssertPositioned(Session window, JsonObject application)
        {
            var handle = new IntPtr(window.WindowHandle);
            var minimized = application["minimized"]!.GetValue<bool>();
            var maximized = application["maximized"]!.GetValue<bool>();
            var target = application["position"]!;
            var result = WaitHelper.WaitForStable(
                () =>
                {
                    var stamped = WindowHelper.GetWindowPropertyValue(handle, "PowerToys_LaunchedByWorkspaces") != 0;
                    if (minimized || maximized)
                    {
                        return stamped && NativeMethods.IsIconic(handle) == minimized && WindowHelper.IsWindowMaximized(handle) == maximized;
                    }

                    var bounds = NormalizedOuterBounds(handle);
                    return stamped && !NativeMethods.IsIconic(handle) && !WindowHelper.IsWindowMaximized(handle) &&
                        Math.Abs(bounds.X - target["X"]!.GetValue<int>()) <= 2 &&
                        Math.Abs(bounds.Y - target["Y"]!.GetValue<int>()) <= 2 &&
                        Math.Abs(bounds.Width - target["width"]!.GetValue<int>()) <= 2 &&
                        Math.Abs(bounds.Height - target["height"]!.GetValue<int>()) <= 2;
                },
                match => match,
                60_000,
                requiredConsecutiveMatches: 3,
                pollIntervalMS: 150);
            string placementMessage =
                $"Workspaces did not place '{window.WindowTitle}' as configured: {application}. " +
                $"Actual bounds: {WindowHelper.GetWindowBounds(handle)}, minimized: {NativeMethods.IsIconic(handle)}, maximized: {WindowHelper.IsWindowMaximized(handle)}.";
            Assert.IsTrue(result.Succeeded, placementMessage);
        }
    }
}
