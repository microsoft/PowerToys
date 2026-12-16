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
        private const int GwlExStyle = -20;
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

        [TestMethod]
        [TestCategory("Editor.Overlay")]
        public void CreateForAllMonitors_CreatesOpaqueClickThroughNonActivatingStrips()
        {
            IntPtr foregroundBefore = GetForegroundWindow();
            var bounds = new RectInt32(100, 120, 300, 200);

            using var overlay = OverlayBorder.CreateForAllMonitors([bounds]);

            Assert.AreEqual(4, overlay.WindowHandles.Count);

            long requiredExStyle = WsExLayered | WsExTransparent | WsExNoactivate | WsExToolwindow | WsExTopmost;
            var expectedRects = new[]
            {
                (Left: 100, Top: 120, Right: 400, Bottom: 126),
                (Left: 100, Top: 314, Right: 400, Bottom: 320),
                (Left: 100, Top: 120, Right: 106, Bottom: 320),
                (Left: 394, Top: 120, Right: 400, Bottom: 320),
            };

            IntPtr[] createdHandles = new IntPtr[4];
            for (int i = 0; i < 4; i++)
            {
                IntPtr hwnd = overlay.WindowHandles[i];
                createdHandles[i] = hwnd;

                Assert.AreNotEqual(IntPtr.Zero, hwnd);
                Assert.IsTrue(IsWindow(hwnd));
                Assert.IsTrue(IsWindowVisible(hwnd));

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

            Assert.AreEqual(foregroundBefore, GetForegroundWindow());

            overlay.Dispose();
            overlay.Dispose();

            Assert.AreEqual(0, overlay.WindowHandles.Count);
            foreach (IntPtr hwnd in createdHandles)
            {
                Assert.IsFalse(IsWindow(hwnd));
            }
        }

        [TestMethod]
        [TestCategory("Editor.Overlay")]
        public void CreateForAllMonitors_HandlesMultipleMonitorsAndDegenerateRects()
        {
            var monitors = new[]
            {
                new RectInt32(-1920, 0, 1920, 1080),
                new RectInt32(0, 0, 0, 0),
                new RectInt32(0, 0, 800, 600),
            };

            IntPtr[] handles;
            using (var overlay = OverlayBorder.CreateForAllMonitors(monitors))
            {
                Assert.AreEqual(8, overlay.WindowHandles.Count);
                handles = [.. overlay.WindowHandles];
                foreach (IntPtr hwnd in handles)
                {
                    Assert.IsTrue(IsWindow(hwnd));
                }
            }

            foreach (IntPtr hwnd in handles)
            {
                Assert.IsFalse(IsWindow(hwnd));
            }
        }

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr GetForegroundWindow();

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
