// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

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
            var app = State.Application("Existing fixture", title);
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
