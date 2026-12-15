// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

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
    }
}
