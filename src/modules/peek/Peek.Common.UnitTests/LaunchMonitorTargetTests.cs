// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.UI.Helpers;

namespace Peek.Common.UnitTests
{
    [TestClass]
    public class LaunchMonitorTargetTests
    {
        [TestMethod]
        public void ReopenSlowImageOnDifferentDpiMonitor_TargetsLaunchMonitorThenFollowsMovedWindow()
        {
            const nint peekWindow = 0x1001;
            const nint explorerOnMonitorB = 0x2002;
            const int monitorADpi = 96;
            const int monitorBDpi = 144;
            const int monitorCDpi = 120;

            var windowDpi = new Dictionary<nint, int>
            {
                [peekWindow] = monitorADpi,
                [explorerOnMonitorB] = monitorBDpi,
            };

            var target = new LaunchMonitorTarget();

            // Window was closed on monitor A (96 DPI), then reopened from Explorer on
            // monitor B (144 DPI).
            target.BeginInitialization(explorerOnMonitorB);

            // Reopening an unpinned hidden window relocates to monitor B before showing,
            // and the delayed PreviewSizeChanged arrives after Peek is already foreground.
            var initialResizeTarget = target.ResolveForSizeUpdate(
                isPinned: false,
                fallbackWindowHandle: peekWindow,
                isValidWindow: windowDpi.ContainsKey);

            Assert.AreEqual(explorerOnMonitorB, initialResizeTarget);
            Assert.AreEqual(monitorBDpi, windowDpi[initialResizeTarget]);

            // User later drags Peek to monitor C (120 DPI) and navigates to the next file.
            windowDpi[peekWindow] = monitorCDpi;

            var subsequentResizeTarget = target.ResolveForSizeUpdate(
                isPinned: false,
                fallbackWindowHandle: peekWindow,
                isValidWindow: windowDpi.ContainsKey);

            Assert.AreEqual(peekWindow, subsequentResizeTarget);
            Assert.AreEqual(monitorCDpi, windowDpi[subsequentResizeTarget]);
        }

        [TestMethod]
        public void ResolveForSizeUpdate_WhenPinned_UsesFallbackAndClearsPendingTarget()
        {
            const nint peekWindow = 0x1001;
            const nint explorerOnMonitorB = 0x2002;

            var target = new LaunchMonitorTarget();
            target.BeginInitialization(explorerOnMonitorB);

            var pinnedTarget = target.ResolveForSizeUpdate(
                isPinned: true,
                fallbackWindowHandle: peekWindow,
                isValidWindow: _ => true);

            Assert.AreEqual(peekWindow, pinnedTarget);

            // Unpinning later should not jump to the stale launch monitor from before.
            var afterUnpinTarget = target.ResolveForSizeUpdate(
                isPinned: false,
                fallbackWindowHandle: peekWindow,
                isValidWindow: _ => true);

            Assert.AreEqual(peekWindow, afterUnpinTarget);
        }

        [TestMethod]
        public void ResolveForSizeUpdate_WhenLaunchWindowIsInvalid_FallsBackToForeground()
        {
            const nint peekWindow = 0x1001;
            const nint closedExplorerWindow = 0x2002;

            var target = new LaunchMonitorTarget();
            target.BeginInitialization(closedExplorerWindow);

            var resolved = target.ResolveForSizeUpdate(
                isPinned: false,
                fallbackWindowHandle: peekWindow,
                isValidWindow: handle => handle == peekWindow);

            Assert.AreEqual(peekWindow, resolved);
        }

        [TestMethod]
        public void Clear_DropsPendingLaunchMonitorTarget()
        {
            const nint peekWindow = 0x1001;
            const nint explorerOnMonitorB = 0x2002;

            var target = new LaunchMonitorTarget();
            target.BeginInitialization(explorerOnMonitorB);
            target.Clear();

            var resolved = target.ResolveForSizeUpdate(
                isPinned: false,
                fallbackWindowHandle: peekWindow,
                isValidWindow: _ => true);

            Assert.AreEqual(peekWindow, resolved);
        }
    }
}
