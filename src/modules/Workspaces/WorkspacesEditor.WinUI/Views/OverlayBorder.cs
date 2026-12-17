// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ManagedCommon;
using Windows.Graphics;

namespace WorkspacesEditor.Views
{
    /// <summary>
    /// Creates 4 thin opaque red bar windows forming a border frame around a display area.
    /// Uses native Win32 layered popup windows so they stay non-activating and fully click-through across processes.
    /// </summary>
    internal sealed class OverlayBorder : IDisposable
    {
        internal const int BorderThicknessDip = 4;

        private const uint DefaultDpi = 96;
        private const int MdtEffectiveDpi = 0;
        private const string WindowClassName = "PowerToys.WorkspacesEditor.OverlayBorder";
        private const uint RedColorRef = 0x000000FF; // RGB(255, 0, 0) in 0x00BBGGRR format
        private const uint CsHRedraw = 0x0002;
        private const uint CsVRedraw = 0x0001;
        private const int ErrorClassAlreadyExists = 1410;
        private const uint WsPopup = 0x80000000;
        private const uint WsExTopmost = 0x00000008;
        private const uint WsExTransparent = 0x00000020;
        private const uint WsExToolwindow = 0x00000080;
        private const uint WsExLayered = 0x00080000;
        private const uint WsExNoactivate = 0x08000000;
        private const uint LwaAlpha = 0x00000002;
        private const uint SwpNoactivate = 0x0010;
        private const uint SwpShowwindow = 0x0040;
        private const uint WmPaint = 0x000F;
        private const uint WmEraseBkgnd = 0x0014;
        private const uint WmMouseActivate = 0x0021;
        private const uint WmNcHitTest = 0x0084;
        private const int MaNoActivate = 3;
        private const int HtTransparent = -1;
        private const int DwmwaNcRenderingPolicy = 2;
        private const int DwmncrpDisabled = 1;
        private const int DwmwaExcludedFromPeek = 12;
        private const int DwmwaWindowCornerPreference = 33;
        private const int DwmwcpDoNotRound = 1;
        private const int DwmwaBorderColor = 34;
        private const int DwmwaColorNone = unchecked((int)0xFFFFFFFE);

        private static readonly IntPtr HwndTopmost = new(-1);
        private static readonly object ClassRegistrationLock = new();
        private static readonly WndProcDelegate WndProcCallback = WindowProc;
        private static bool _classRegistered;
        private static IntPtr _redBrush;

        private readonly List<IntPtr> _windowHandles = new();

        internal readonly record struct MonitorOverlayBounds(RectInt32 Bounds, uint Dpi);

        internal IReadOnlyList<IntPtr> WindowHandles => _windowHandles;

        /// <summary>
        /// Gets the bounds and effective DPI of all monitors via Win32 EnumDisplayMonitors.
        /// </summary>
        public static List<MonitorOverlayBounds> GetAllMonitorBounds()
        {
            var monitors = new List<MonitorOverlayBounds>();
            EnumDisplayMonitors(
                IntPtr.Zero,
                IntPtr.Zero,
                (IntPtr hMonitor, IntPtr hdc, ref Rect lprcMonitor, IntPtr dwData) =>
                {
                    uint dpi = DefaultDpi;
                    if (GetDpiForMonitor(hMonitor, MdtEffectiveDpi, out uint dpiX, out _) == 0 && dpiX > 0)
                    {
                        dpi = dpiX;
                    }

                    monitors.Add(new MonitorOverlayBounds(
                        new RectInt32(
                            lprcMonitor.Left,
                            lprcMonitor.Top,
                            lprcMonitor.Right - lprcMonitor.Left,
                            lprcMonitor.Bottom - lprcMonitor.Top),
                        dpi));
                    return true;
                },
                IntPtr.Zero);
            return monitors;
        }

        /// <summary>
        /// Creates overlay borders around all monitors.
        /// </summary>
        public static OverlayBorder CreateForAllMonitors(IEnumerable<MonitorOverlayBounds> monitorBounds)
        {
            var overlay = new OverlayBorder();
            if (monitorBounds == null)
            {
                return overlay;
            }

            try
            {
                foreach (var monitor in monitorBounds)
                {
                    overlay.CreateBorderForRect(monitor.Bounds, monitor.Dpi);
                }

                return overlay;
            }
            catch
            {
                overlay.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            foreach (IntPtr hwnd in _windowHandles)
            {
                if (hwnd != IntPtr.Zero && IsWindow(hwnd))
                {
                    _ = DestroyWindow(hwnd);
                }
            }

            _windowHandles.Clear();
        }

        /// <summary>
        /// Computes the physical border thickness in pixels for a given monitor DPI.
        /// </summary>
        internal static int GetScaledBorderThickness(uint dpi)
        {
            uint effectiveDpi = dpi == 0 ? DefaultDpi : dpi;
            double scale = effectiveDpi / (double)DefaultDpi;
            return Math.Max(1, (int)Math.Round(BorderThicknessDip * scale, MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// Computes the 4 strip window rectangles (top, bottom, left, right) for a monitor bounds and DPI.
        /// </summary>
        internal static RectInt32[] GetStripBounds(RectInt32 bounds, uint dpi)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return [];
            }

            int thickness = GetScaledBorderThickness(dpi);
            int horizontalBarHeight = Math.Min(thickness, bounds.Height);
            int verticalBarWidth = Math.Min(thickness, bounds.Width);

            return
            [
                new RectInt32(bounds.X, bounds.Y, bounds.Width, horizontalBarHeight),
                new RectInt32(bounds.X, bounds.Y + bounds.Height - horizontalBarHeight, bounds.Width, horizontalBarHeight),
                new RectInt32(bounds.X, bounds.Y, verticalBarWidth, bounds.Height),
                new RectInt32(bounds.X + bounds.Width - verticalBarWidth, bounds.Y, verticalBarWidth, bounds.Height),
            ];
        }

        /// <summary>
        /// Creates 4 strip windows (top, bottom, left, right) forming a red frame.
        /// All bars extend to full length so corners connect cleanly.
        /// </summary>
        private void CreateBorderForRect(RectInt32 bounds, uint dpi)
        {
            foreach (var strip in GetStripBounds(bounds, dpi))
            {
                CreateStrip(strip.X, strip.Y, strip.Width, strip.Height);
            }
        }

        private void CreateStrip(int x, int y, int width, int height)
        {
            if (width <= 0 || height <= 0 || !EnsureClassRegistered())
            {
                return;
            }

            uint exStyle = WsExLayered | WsExTransparent | WsExNoactivate | WsExToolwindow | WsExTopmost;
            IntPtr hInstance = GetModuleHandleW(null);
            IntPtr hwnd = CreateWindowExW(
                exStyle,
                WindowClassName,
                string.Empty,
                WsPopup,
                x,
                y,
                width,
                height,
                IntPtr.Zero,
                IntPtr.Zero,
                hInstance,
                IntPtr.Zero);

            if (hwnd == IntPtr.Zero)
            {
                Logger.LogError($"Failed to create overlay border window: {Marshal.GetLastWin32Error()}");
                return;
            }

            if (!SetLayeredWindowAttributes(hwnd, 0, 255, LwaAlpha))
            {
                Logger.LogError($"Failed to set layered attributes on overlay border window: {Marshal.GetLastWin32Error()}");
                _ = DestroyWindow(hwnd);
                return;
            }

            int ncrpDisabled = DwmncrpDisabled;
            _ = DwmSetWindowAttribute(hwnd, DwmwaNcRenderingPolicy, ref ncrpDisabled, sizeof(int));

            int excludedFromPeek = 1;
            _ = DwmSetWindowAttribute(hwnd, DwmwaExcludedFromPeek, ref excludedFromPeek, sizeof(int));

            int cornerPref = DwmwcpDoNotRound;
            _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));

            int colorNone = DwmwaColorNone;
            _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref colorNone, sizeof(int));

            _ = SetWindowPos(hwnd, HwndTopmost, x, y, width, height, SwpNoactivate | SwpShowwindow);
            _ = UpdateWindow(hwnd);

            _windowHandles.Add(hwnd);
        }

        private static bool EnsureClassRegistered()
        {
            lock (ClassRegistrationLock)
            {
                if (_classRegistered)
                {
                    return true;
                }

                if (_redBrush == IntPtr.Zero)
                {
                    _redBrush = CreateSolidBrush(RedColorRef);
                    if (_redBrush == IntPtr.Zero)
                    {
                        Logger.LogError($"Failed to create overlay border brush: {Marshal.GetLastWin32Error()}");
                        return false;
                    }
                }

                var wcex = new WndClassEx
                {
                    CbSize = (uint)Marshal.SizeOf<WndClassEx>(),
                    Style = CsHRedraw | CsVRedraw,
                    LpfnWndProc = Marshal.GetFunctionPointerForDelegate(WndProcCallback),
                    HInstance = GetModuleHandleW(null),
                    HbrBackground = _redBrush,
                    LpszClassName = WindowClassName,
                };

                ushort atom = RegisterClassExW(ref wcex);
                if (atom == 0 && Marshal.GetLastWin32Error() != ErrorClassAlreadyExists)
                {
                    Logger.LogError($"Failed to register overlay border window class: {Marshal.GetLastWin32Error()}");
                    return false;
                }

                _classRegistered = true;
                return true;
            }
        }

        private static IntPtr WindowProc(IntPtr hwnd, uint msg, UIntPtr wParam, IntPtr lParam)
        {
            switch (msg)
            {
                case WmEraseBkgnd:
                    return new IntPtr(1);
                case WmPaint:
                    IntPtr hdc = BeginPaint(hwnd, out PaintStruct ps);
                    if (hdc != IntPtr.Zero)
                    {
                        try
                        {
                            if (_redBrush != IntPtr.Zero)
                            {
                                _ = FillRect(hdc, ref ps.RcPaint, _redBrush);
                            }
                        }
                        finally
                        {
                            _ = EndPaint(hwnd, ref ps);
                        }
                    }

                    return IntPtr.Zero;
                case WmMouseActivate:
                    return new IntPtr(MaNoActivate);
                case WmNcHitTest:
                    return new IntPtr(HtTransparent);
                default:
                    return DefWindowProcW(hwnd, msg, wParam, lParam);
            }
        }

        private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, UIntPtr wParam, IntPtr lParam);

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref Rect lprcMonitor, IntPtr dwData);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr GetModuleHandleW(string lpModuleName);

        [DllImport("gdi32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr CreateSolidBrush(uint color);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern ushort RegisterClassExW(ref WndClassEx lpwcx);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr CreateWindowExW(
            uint dwExStyle,
            string lpClassName,
            string lpWindowName,
            uint dwStyle,
            int x,
            int y,
            int nWidth,
            int nHeight,
            IntPtr hWndParent,
            IntPtr hMenu,
            IntPtr hInstance,
            IntPtr lpParam);

        [DllImport("user32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UpdateWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, UIntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr BeginPaint(IntPtr hwnd, out PaintStruct lpPaint);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EndPaint(IntPtr hwnd, ref PaintStruct lpPaint);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int FillRect(IntPtr hDC, ref Rect lprc, IntPtr hbr);

        [DllImport("dwmapi.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

        [DllImport("shcore.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WndClassEx
        {
            public uint CbSize;
            public uint Style;
            public IntPtr LpfnWndProc;
            public int CbClsExtra;
            public int CbWndExtra;
            public IntPtr HInstance;
            public IntPtr HIcon;
            public IntPtr HCursor;
            public IntPtr HbrBackground;
            public string LpszMenuName;
            public string LpszClassName;
            public IntPtr HIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [InlineArray(32)]
        private struct PaintReservedBytes
        {
            private byte _element0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PaintStruct
        {
            public IntPtr Hdc;
            public int FErase;
            public Rect RcPaint;
            public int FRestore;
            public int FIncUpdate;
            public PaintReservedBytes RgbReserved;
        }
    }
}
