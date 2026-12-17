// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Graphics;
using WorkspacesEditor.Views;

namespace WorkspacesEditor.UnitTests
{
    [TestClass]
    [DoNotParallelize]
    public sealed class OverlayBorderTests
    {
        private const int GwlStyle = -16;
        private const int GwlExStyle = -20;
        private const long WsVisible = 0x10000000;
        private const long WsPopup = 0x80000000;
        private const long WsExTopmost = 0x00000008;
        private const long WsExTransparent = 0x00000020;
        private const long WsExToolwindow = 0x00000080;
        private const long WsExLayered = 0x00080000;
        private const long WsExNoactivate = 0x08000000;
        private const uint LwaAlpha = 0x00000002;
        private const uint WmMouseActivate = 0x0021;
        private const uint WmNcHitTest = 0x0084;
        private const long MaNoActivate = 3;
        private const long HtTransparent = -1;

        private static readonly IntPtr DpiAwarenessContextPerMonitorAwareV2 = new(-4);

        [DataTestMethod]
        [TestCategory("Editor.Overlay")]
        [DataRow(96u, 4)]
        [DataRow(120u, 5)]
        [DataRow(144u, 6)]
        [DataRow(168u, 7)]
        [DataRow(192u, 8)]
        [DataRow(0u, 4)]
        public void GetScaledBorderThickness_ScalesWithMonitorDpi(uint dpi, int expectedPixels)
        {
            Assert.AreEqual(expectedPixels, OverlayBorder.GetScaledBorderThickness(dpi));
        }

        [TestMethod]
        [TestCategory("Editor.Overlay")]
        public void GetStripBounds_MixedDpiMonitors_FitsWithinMonitorBoundsWithScaledThickness()
        {
            var primary = new RectInt32(0, 0, 1920, 1080);
            var primaryStrips = OverlayBorder.GetStripBounds(primary, 96);
            Assert.AreEqual(4, primaryStrips.Length);
            Assert.AreEqual(new RectInt32(0, 0, 1920, 4), primaryStrips[0]);
            Assert.AreEqual(new RectInt32(0, 1076, 1920, 4), primaryStrips[1]);
            Assert.AreEqual(new RectInt32(0, 0, 4, 1080), primaryStrips[2]);
            Assert.AreEqual(new RectInt32(1916, 0, 4, 1080), primaryStrips[3]);

            var secondary = new RectInt32(-2560, 0, 2560, 1440);
            var secondaryStrips = OverlayBorder.GetStripBounds(secondary, 192);
            Assert.AreEqual(4, secondaryStrips.Length);
            Assert.AreEqual(new RectInt32(-2560, 0, 2560, 8), secondaryStrips[0]);
            Assert.AreEqual(new RectInt32(-2560, 1432, 2560, 8), secondaryStrips[1]);
            Assert.AreEqual(new RectInt32(-2560, 0, 8, 1440), secondaryStrips[2]);
            Assert.AreEqual(new RectInt32(-8, 0, 8, 1440), secondaryStrips[3]);
        }

        [TestMethod]
        [TestCategory("Editor.Overlay")]
        public void GetStripBounds_EmptyMonitorRect_ReturnsEmpty()
        {
            Assert.AreEqual(0, OverlayBorder.GetStripBounds(new RectInt32(0, 0, 0, 1080), 96).Length);
            Assert.AreEqual(0, OverlayBorder.GetStripBounds(new RectInt32(0, 0, 1920, 0), 96).Length);
        }

        [TestMethod]
        [TestCategory("Editor.Overlay")]
        public void CreateForAllMonitors_CreatesOpaqueClickThroughNonActivatingStrips()
        {
            IntPtr previousDpiContext = SetThreadDpiAwarenessContext(DpiAwarenessContextPerMonitorAwareV2);
            try
            {
                var bounds = new RectInt32(100, 120, 300, 200);
                var monitor = new OverlayBorder.MonitorOverlayBounds(bounds, 96);

                using var overlay = OverlayBorder.CreateForAllMonitors([monitor]);

                Assert.AreEqual(4, overlay.WindowHandles.Count);

                bool desktopIsVisible = IsWindowVisible(GetDesktopWindow());
                long requiredStyle = WsPopup | WsVisible;
                long requiredExStyle = WsExLayered | WsExTransparent | WsExNoactivate | WsExToolwindow | WsExTopmost;
                var expectedRects = new[]
                {
                    (Left: 100, Top: 120, Right: 400, Bottom: 124),
                    (Left: 100, Top: 316, Right: 400, Bottom: 320),
                    (Left: 100, Top: 120, Right: 104, Bottom: 320),
                    (Left: 396, Top: 120, Right: 400, Bottom: 320),
                };

                IntPtr[] createdHandles = new IntPtr[4];
                for (int i = 0; i < 4; i++)
                {
                    IntPtr hwnd = overlay.WindowHandles[i];
                    createdHandles[i] = hwnd;

                    Assert.AreNotEqual(IntPtr.Zero, hwnd);
                    Assert.IsTrue(IsWindow(hwnd));

                    long style = GetWindowLongPtrW(hwnd, GwlStyle).ToInt64();
                    Assert.AreEqual(requiredStyle, style & requiredStyle, $"Strip {i} Style 0x{style:X} is missing required WS_POPUP/WS_VISIBLE flags.");

                    // On non-interactive Windows service WindowStations (WSF_NOIO), GetDesktopWindow() lacks WS_VISIBLE,
                    // causing IsWindowVisible(hwnd) to return false for every top-level window even when WS_VISIBLE is set.
                    if (desktopIsVisible)
                    {
                        Assert.IsTrue(IsWindowVisible(hwnd), $"Strip {i} should report IsWindowVisible=true on an interactive desktop.");
                    }

                    long exStyle = GetWindowLongPtrW(hwnd, GwlExStyle).ToInt64();
                    Assert.AreEqual(requiredExStyle, exStyle & requiredExStyle, $"Strip {i} ExStyle 0x{exStyle:X} is missing required click-through/non-activating flags.");

                    Assert.IsTrue(GetLayeredWindowAttributes(hwnd, out _, out byte alpha, out uint flags));
                    Assert.AreNotEqual(0u, flags & LwaAlpha);
                    Assert.AreEqual((byte)255, alpha);

                    Assert.AreEqual(HtTransparent, SendMessageW(hwnd, WmNcHitTest, UIntPtr.Zero, IntPtr.Zero).ToInt64());
                    Assert.AreEqual(MaNoActivate, SendMessageW(hwnd, WmMouseActivate, UIntPtr.Zero, IntPtr.Zero).ToInt64());
                    Assert.AreNotEqual(hwnd, GetForegroundWindow());

                    Assert.IsTrue(GetWindowRect(hwnd, out Rect actual));
                    Assert.AreEqual(expectedRects[i].Left, actual.Left);
                    Assert.AreEqual(expectedRects[i].Top, actual.Top);
                    Assert.AreEqual(expectedRects[i].Right, actual.Right);
                    Assert.AreEqual(expectedRects[i].Bottom, actual.Bottom);
                }

                IntPtr foregroundAfter = GetForegroundWindow();
                foreach (IntPtr hwnd in createdHandles)
                {
                    Assert.AreNotEqual(hwnd, foregroundAfter);
                }

                overlay.Dispose();
                overlay.Dispose();

                Assert.AreEqual(0, overlay.WindowHandles.Count);
                foreach (IntPtr hwnd in createdHandles)
                {
                    Assert.IsFalse(IsWindow(hwnd));
                }
            }
            finally
            {
                if (previousDpiContext != IntPtr.Zero)
                {
                    _ = SetThreadDpiAwarenessContext(previousDpiContext);
                }
            }
        }

        [TestMethod]
        [TestCategory("Editor.Overlay")]
        public void CreateForAllMonitors_HandlesMultipleMonitorsAndDegenerateRects()
        {
            using (var emptyOverlay = OverlayBorder.CreateForAllMonitors(null))
            {
                Assert.AreEqual(0, emptyOverlay.WindowHandles.Count);
            }

            var monitors = new[]
            {
                new OverlayBorder.MonitorOverlayBounds(new RectInt32(-1920, 0, 1920, 1080), 192),
                new OverlayBorder.MonitorOverlayBounds(new RectInt32(0, 0, 0, 0), 96),
                new OverlayBorder.MonitorOverlayBounds(new RectInt32(0, 0, 800, 600), 96),
            };

            IntPtr[] handles;
            using (var overlay = OverlayBorder.CreateForAllMonitors(monitors))
            {
                Assert.AreEqual(8, overlay.WindowHandles.Count);
                handles = [.. overlay.WindowHandles];
                foreach (IntPtr hwnd in handles)
                {
                    Assert.IsTrue(IsWindow(hwnd));
                    long style = GetWindowLongPtrW(hwnd, GwlStyle).ToInt64();
                    Assert.AreEqual(WsVisible, style & WsVisible);
                }
            }

            foreach (IntPtr hwnd in handles)
            {
                Assert.IsFalse(IsWindow(hwnd));
            }
        }

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr GetDesktopWindow();

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint pcrKey, out byte pbAlpha, out uint pdwFlags);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, UIntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hWnd, out Rect lpRect);

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }
    }
}
