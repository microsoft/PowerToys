// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.Workspaces.UITests
{
    public sealed partial class WorkspacesTests
    {
        [TestMethod]
        [Ignore(WinUiMigrationIgnoreReason)]
        public void CaptureIncludesPackagedUnpackagedAndMinimizedWindows()
        {
            State.Fixture.PreparePackage(TestContext);
            var firstTitle = State.Prefix + "-normal";
            var minimizedTitle = State.Prefix + "-minimized";
            var first = State.Fixture.OpenUnpackaged(firstTitle, TestContext);
            var firstHandle = new IntPtr(first.WindowHandle);
            var initialFirstBounds = WindowHelper.GetWindowBounds(firstHandle);
            WindowHelper.MoveWindow(firstHandle, initialFirstBounds.Left + 140, initialFirstBounds.Top + 90);
            Assert.IsTrue(
                WaitHelper.WaitForStable(
                    () => WindowHelper.GetWindowBounds(firstHandle),
                    bounds => Math.Abs(bounds.Left - initialFirstBounds.Left) >= 100 && Math.Abs(bounds.Top - initialFirstBounds.Top) >= 60,
                    10_000,
                    requiredConsecutiveMatches: 2).Succeeded,
                "The restored fixture did not move away from its default startup bounds before capture.");
            var firstBounds = NormalizedOuterBounds(firstHandle);
            var minimized = State.Fixture.OpenUnpackaged(minimizedTitle, TestContext);
            WindowHelper.MinimizeWindow(new IntPtr(minimized.WindowHandle));
            Assert.IsTrue(
                WaitHelper.WaitForStable(
                    () => NativeMethods.IsIconic(new IntPtr(minimized.WindowHandle)),
                    value => value,
                    10_000,
                    requiredConsecutiveMatches: 2).Succeeded,
                "The minimized fixture did not establish its capture precondition.");

            OpenEditor();
            var capture = StartCapture();
            State.Fixture.OpenPackaged(TestContext);
            var captured = Capture(capture);
            var apps = captured["applications"]!.AsArray();
            var normalApp = AppByTitle(apps, firstTitle);
            var minimizedApp = AppByTitle(apps, minimizedTitle);
            var packagedApp = AppByTitle(apps, TestAppFixture.DefaultTitle);

            Assert.AreEqual(State.Fixture.ExecutablePath, WorkspaceTestState.Text(normalApp, "application-path"), true, CultureInfo.InvariantCulture);
            Assert.AreEqual(string.Empty, WorkspaceTestState.Text(normalApp, "package-full-name"), "The unpackaged app must not acquire package identity.");
            Assert.IsFalse(normalApp["is-elevated"]!.GetValue<bool>(), "The non-elevated fixture was captured as administrator.");
            Assert.IsFalse(normalApp["minimized"]!.GetValue<bool>());
            Assert.IsFalse(normalApp["maximized"]!.GetValue<bool>());
            AssertPosition(normalApp["position"]!, firstBounds.X, firstBounds.Y, firstBounds.Width, firstBounds.Height);
            Assert.IsTrue(minimizedApp["minimized"]!.GetValue<bool>(), "The minimized fixture lost its captured state.");
            Assert.IsFalse(minimizedApp["is-elevated"]!.GetValue<bool>());
            Assert.AreEqual(State.Fixture.PackageFullName, WorkspaceTestState.Text(packagedApp, "package-full-name"), "The app opened after Create Workspace was not captured with its package identity.");
            Assert.AreEqual(State.Fixture.AppUserModelId, WorkspaceTestState.Text(packagedApp, "app-user-model-id"));

            var monitorNumber = minimizedApp["monitor"]!.GetValue<int>();
            var monitor = captured["monitor-configuration"]!.AsArray().Single(node => node!["monitor-number"]!.GetValue<int>() == monitorNumber)!;
            var minimizedBounds = monitor["monitor-rect-dpi-unaware"]!;
            AssertPosition(
                minimizedApp["position"]!,
                minimizedBounds["left"]!.GetValue<int>(),
                minimizedBounds["top"]!.GetValue<int>(),
                minimizedBounds["width"]!.GetValue<int>(),
                minimizedBounds["height"]!.GetValue<int>());

            var name = State.Prefix + "-captured";
            State.TrackShortcut(name);
            Editor.Find<TextBox>(By.AccessibilityId("EditNameTextBox")).SetText(name);
            SaveWorkspace();
            AssertWorkspaceNames(name);
            var saved = WorkspaceTestState.ReadProjects().Single()!.AsObject();
            Assert.AreEqual(name, WorkspaceTestState.Text(saved, "name"));
            var savedApps = saved["applications"]!.AsArray();
            var ownedTitles = new[] { firstTitle, minimizedTitle, TestAppFixture.DefaultTitle };
            var ownedApps = new List<JsonObject>(ownedTitles.Length);
            foreach (var title in ownedTitles)
            {
                var app = AppByTitle(savedApps, title);
                Assert.IsTrue(Guid.TryParse(WorkspaceTestState.Text(app, "id"), out _), $"Saved application '{title}' needs a stable ID.");
                ownedApps.Add(app.DeepClone().AsObject());
            }

            // Retain only the three owned captured fixtures before relaunching so unrelated windows are never started.
            // Snapshot capture leaves command-line arguments empty, so restore each unpackaged fixture's --title argument
            // while keeping the captured geometry, state, and IDs intact.
            ownedApps[0]["command-line-arguments"] = $"--title \"{firstTitle}\"";
            ownedApps[1]["command-line-arguments"] = $"--title \"{minimizedTitle}\"";
            var ownedSaved = saved.DeepClone().AsObject();
            ownedSaved["applications"] = new JsonArray(ownedApps.Select(app => (JsonNode)app).ToArray());
            State.WriteProjects(ownedSaved);

            State.Fixture.CloseAll();
            Assert.IsEmpty(State.Fixture.ProcessIds(), "Owned fixtures must exit before relaunching the saved capture.");

            LaunchWorkspace(name);
            var relaunchedNormal = State.Fixture.WaitForWindow(firstTitle);
            AssertPositioned(relaunchedNormal, ownedApps[0]);
            var relaunchedMinimized = State.Fixture.WaitForWindow(minimizedTitle);
            AssertPositioned(relaunchedMinimized, ownedApps[1]);
            var relaunchedPackaged = State.Fixture.WaitForWindow(TestAppFixture.DefaultTitle);
            Assert.AreEqual(State.Fixture.PackageFullName, NativeMethods.PackageFullName(relaunchedPackaged.ProcessId));
            AssertPositioned(relaunchedPackaged, ownedApps[2]);
            WaitForLaunchCompletion(ownedSaved);
            Assert.AreEqual(3, State.Fixture.ProcessIds().Count, "Relaunching the saved capture must start each owned fixture once.");
        }

        private static JsonObject AppByTitle(JsonArray apps, string title)
        {
            var matches = apps.Where(app => app is not null && WorkspaceTestState.Text(app, "title") == title).ToArray();
            Assert.HasCount(1, matches, $"Expected exactly one captured window titled '{title}'. Actual: {apps}");
            return matches[0]!.AsObject();
        }

        private static void AssertPosition(JsonNode position, int x, int y, int width, int height)
        {
            Assert.AreEqual(x, position["X"]!.GetValue<int>(), 2, $"Unexpected X coordinate: {position}");
            Assert.AreEqual(y, position["Y"]!.GetValue<int>(), 2, $"Unexpected Y coordinate: {position}");
            Assert.AreEqual(width, position["width"]!.GetValue<int>(), 2, $"Unexpected width: {position}");
            Assert.AreEqual(height, position["height"]!.GetValue<int>(), 2, $"Unexpected height: {position}");
        }
    }
}
