// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Graphics;

namespace WorkspacesEditor.UnitTests
{
    /// <summary>
    /// Tests for MainWindow configuration constants and constraints.
    /// </summary>
    [TestClass]
    public class MainWindowConstraintTests
    {
        [TestMethod]
        [TestCategory("Window.Constraints")]
        public void MinWindowWidth_IsAtLeast750()
        {
            Assert.IsGreaterThanOrEqualTo(750, MainWindow.MinWindowWidth, "Min width must be at least 750 to fit all UI elements.");
        }

        [TestMethod]
        [TestCategory("Window.Constraints")]
        public void MinWindowHeight_IsAtLeast680()
        {
            Assert.IsGreaterThanOrEqualTo(680, MainWindow.MinWindowHeight, "Min height must be at least 680 to fit all UI elements.");
        }

        [TestMethod]
        [TestCategory("Window.Constraints")]
        public void MinWindowDimensions_AreReasonable()
        {
            // Ensure min size isn't accidentally set too large (e.g., exceeding common displays)
            Assert.IsLessThanOrEqualTo(1024, MainWindow.MinWindowWidth, "Min width should not exceed 1024.");
            Assert.IsLessThanOrEqualTo(768, MainWindow.MinWindowHeight, "Min height should not exceed 768.");
        }

        [TestMethod]
        [TestCategory("Window.Constraints")]
        public void InitialWindowBounds_StandardDisplay_CentersDefaultSize()
        {
            var workArea = new RectInt32(0, 0, 1920, 1040);
            var bounds = MainWindow.GetInitialWindowBounds(workArea, 96);

            Assert.AreEqual(MainWindow.DefaultWindowWidth, bounds.Width);
            Assert.AreEqual(MainWindow.DefaultWindowHeight, bounds.Height);
            Assert.AreEqual(410, bounds.X);
            Assert.AreEqual(140, bounds.Y);
        }

        [TestMethod]
        [TestCategory("Window.Constraints")]
        [DataRow(0, 0, 1920, 1040, 144u)] // 1080p @ 150% DPI (1100x760 DIPs = 1650x1140 px > 1040 px work area)
        [DataRow(0, 0, 1366, 720, 120u)] // 768p @ 125% DPI
        [DataRow(0, 0, 1280, 680, 192u)] // High-DPI small work area
        [DataRow(-1920, -200, 1280, 720, 144u)] // Negative-origin secondary display
        public void InitialWindowBounds_SmallOrHighDpiDisplay_ClampsWithinWorkArea(
            int workAreaX,
            int workAreaY,
            int workAreaWidth,
            int workAreaHeight,
            uint dpi)
        {
            var workArea = new RectInt32(workAreaX, workAreaY, workAreaWidth, workAreaHeight);
            var bounds = MainWindow.GetInitialWindowBounds(workArea, dpi);

            Assert.IsTrue(bounds.Width <= workArea.Width, $"Width {bounds.Width} exceeded work area {workArea.Width}.");
            Assert.IsTrue(bounds.Height <= workArea.Height, $"Height {bounds.Height} exceeded work area {workArea.Height}.");
            Assert.IsTrue(bounds.X >= workArea.X, $"X {bounds.X} clipped left of work area {workArea.X}.");
            Assert.IsTrue(bounds.Y >= workArea.Y, $"Y {bounds.Y} clipped above work area {workArea.Y}.");
            Assert.IsTrue(bounds.X + bounds.Width <= workArea.X + workArea.Width);
            Assert.IsTrue(bounds.Y + bounds.Height <= workArea.Y + workArea.Height);
        }

        [TestMethod]
        [TestCategory("Window.Constraints")]
        public void WindowPlacementStorage_SerializeAndDeserializeRoundTripsAndRejectsNonObject()
        {
            var storage = new System.Collections.Generic.Dictionary<string, object>(System.StringComparer.Ordinal)
            {
                ["WorkspacesEditor"] = "100,120,1100,760",
                ["IgnoredNumber"] = 42,
            };

            string json = WorkspacesEditor.Helpers.WindowPlacementStorage.Serialize(storage);
            var roundTripped = WorkspacesEditor.Helpers.WindowPlacementStorage.Deserialize(json);

            Assert.AreEqual(1, roundTripped.Count);
            Assert.AreEqual("100,120,1100,760", roundTripped["WorkspacesEditor"]);
            Assert.ThrowsExactly<System.Text.Json.JsonException>(() => WorkspacesEditor.Helpers.WindowPlacementStorage.Deserialize("[]"));
        }

        [TestMethod]
        [TestCategory("Window.Constraints")]
        [DataRow(true, true, false, nameof(MainWindow.ActivationOutcome.CloseApplication))]
        [DataRow(true, true, true, nameof(MainWindow.ActivationOutcome.CloseApplication))]
        [DataRow(true, false, true, nameof(MainWindow.ActivationOutcome.FocusSnapshotWindow))]
        [DataRow(true, false, false, nameof(MainWindow.ActivationOutcome.FocusMainWindow))]
        [DataRow(false, true, true, nameof(MainWindow.ActivationOutcome.FocusSnapshotWindow))]
        [DataRow(false, true, false, nameof(MainWindow.ActivationOutcome.FocusMainWindow))]
        [DataRow(false, false, true, nameof(MainWindow.ActivationOutcome.FocusSnapshotWindow))]
        [DataRow(false, false, false, nameof(MainWindow.ActivationOutcome.FocusMainWindow))]
        public void ResolveActivationOutcome_RoutesSnapshotAndToggleCorrectly(
            bool isToggle,
            bool isApplicationInFocus,
            bool hasSnapshotWindow,
            string expected)
        {
            Assert.AreEqual(expected, MainWindow.ResolveActivationOutcome(isToggle, isApplicationInFocus, hasSnapshotWindow).ToString());
        }
    }
}
