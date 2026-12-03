// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

using Point = System.Windows.Point;

namespace PowerLauncher.Helper
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.NamingRules", "SA1310:Field names should not contain underscore", Justification = "Matching COM")]
    public static class WindowsInteropHelper
    {
        private const int GWL_STYLE = -16; // WPF's Message code for Title Bar's Style
        private const int GWL_EX_STYLE = -20;
        private const int WS_SYSMENU = 0x80000; // WPF's Message code for System Menu
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private static IntPtr _hwnd_shell;
        private static IntPtr _hwnd_desktop;

        // Accessors for shell and desktop handlers
        // Will set the variables once and then will return them
        private static IntPtr HWND_SHELL
        {
            get
            {
                return _hwnd_shell != IntPtr.Zero ? _hwnd_shell : _hwnd_shell = NativeMethods.GetShellWindow();
            }
        }

        private static IntPtr HWND_DESKTOP
        {
            get
            {
                return _hwnd_desktop != IntPtr.Zero ? _hwnd_desktop : _hwnd_desktop = NativeMethods.GetDesktopWindow();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct INPUT
        {
            public INPUTTYPE Type;
            public InputUnion Data;

            public static int Size
            {
                get { return Marshal.SizeOf(typeof(INPUT)); }
            }
        }

        [StructLayout(LayoutKind.Explicit)]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.NamingRules", "SA1307:Accessible fields should begin with upper-case letter", Justification = "Matching COM")]
        internal struct InputUnion
        {
            [FieldOffset(0)]
            internal MOUSEINPUT mi;
            [FieldOffset(0)]
            internal KEYBDINPUT ki;
            [FieldOffset(0)]
            internal HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.NamingRules", "SA1307:Accessible fields should begin with upper-case letter", Justification = "Matching COM")]
        internal struct MOUSEINPUT
        {
            internal int dx;
            internal int dy;
            internal int mouseData;
            internal uint dwFlags;
            internal uint time;
            internal UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.NamingRules", "SA1307:Accessible fields should begin with upper-case letter", Justification = "Matching COM")]
        internal struct KEYBDINPUT
        {
            internal short wVk;
            internal short wScan;
            internal uint dwFlags;
            internal int time;
            internal UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.NamingRules", "SA1307:Accessible fields should begin with upper-case letter", Justification = "Matching COM")]
        internal struct HARDWAREINPUT
        {
            internal int uMsg;
            internal short wParamL;
            internal short wParamH;
        }

        internal enum INPUTTYPE : uint
        {
            INPUTMOUSE = 0,
            INPUTKEYBOARD = 1,
            INPUTHARDWARE = 2,
        }

        private const string WindowClassConsole = "ConsoleWindowClass";
        private const string WindowClassWinTab = "Flip3D";
        private const string WindowClassProgman = "Progman";
        private const string WindowClassWorkerW = "WorkerW";

        public static bool IsWindowFullscreen()
        {
            // First, check to see if a game is fullscreen, if so, we definitely have
            // a full-screen window
            UserNotificationState state;
            if (Marshal.GetExceptionForHR(NativeMethods.SHQueryUserNotificationState(out state)) == null &&
                state == UserNotificationState.QUNS_RUNNING_D3D_FULL_SCREEN)
            {
                return true;
            }

            // get current active window
            IntPtr hWnd = NativeMethods.GetForegroundWindow();

            if (hWnd != IntPtr.Zero && !hWnd.Equals(IntPtr.Zero))
            {
                // if current active window is NOT desktop or shell
                if (!(hWnd.Equals(HWND_DESKTOP) || hWnd.Equals(HWND_SHELL)))
                {
                    StringBuilder sb = new StringBuilder(256);
                    _ = NativeMethods.GetClassName(hWnd, sb, sb.Capacity);
                    string windowClass = sb.ToString();

                    // for Win+Tab (Flip3D)
                    if (windowClass == WindowClassWinTab)
                    {
                        return false;
                    }

                    _ = NativeMethods.GetWindowRect(hWnd, out RECT appBounds);

                    // for console (ConsoleWindowClass), we have to check for negative dimensions
                    if (windowClass == WindowClassConsole)
                    {
                        return appBounds.Top < 0 && appBounds.Bottom < 0;
                    }

                    // for desktop (Progman or WorkerW, depends on the system), we have to check
                    if (windowClass == WindowClassProgman || windowClass == WindowClassWorkerW)
                    {
                        IntPtr hWndDesktop = NativeMethods.FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                        hWndDesktop = NativeMethods.FindWindowEx(hWndDesktop, IntPtr.Zero, "SysListView32", "FolderView");
                        if (hWndDesktop != IntPtr.Zero && !hWndDesktop.Equals(IntPtr.Zero))
                        {
                            return false;
                        }
                    }

                    if (TryGetMonitorInfo(NativeMethods.MonitorFromWindow(hWnd, NativeMethods.MonitorDefaultToNearest), out MONITORINFO monitorInfo))
                    {
                        int screenWidth = monitorInfo.RcMonitor.Right - monitorInfo.RcMonitor.Left;
                        int screenHeight = monitorInfo.RcMonitor.Bottom - monitorInfo.RcMonitor.Top;
                        if ((appBounds.Bottom - appBounds.Top) == screenHeight && (appBounds.Right - appBounds.Left) == screenWidth)
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        /// <summary>
        ///     disable windows toolbar's control box
        ///     this will also disable system menu with Alt+Space hotkey
        /// </summary>
        public static void DisableControlBox(Window win)
        {
            var hwnd = new WindowInteropHelper(win).Handle;
            _ = NativeMethods.SetWindowLong(hwnd, GWL_STYLE, NativeMethods.GetWindowLong(hwnd, GWL_STYLE) & ~WS_SYSMENU);
        }

        /// <summary>
        /// Set WS_EX_TOOLWINDOW to make FancyZones ignoring the Window
        /// </summary>
        internal static void SetToolWindowStyle(Window win)
        {
            var hwnd = new WindowInteropHelper(win).Handle;
            _ = NativeMethods.SetWindowLong(hwnd, GWL_EX_STYLE, NativeMethods.GetWindowLong(hwnd, GWL_EX_STYLE) | WS_EX_TOOLWINDOW);
        }

        /// <summary>
        /// Transforms pixels to Device Independent Pixels used by WPF
        /// </summary>
        /// <param name="visual">current window, required to get presentation source</param>
        /// <param name="unitX">horizontal position in pixels</param>
        /// <param name="unitY">vertical position in pixels</param>
        /// <returns>point containing device independent pixels</returns>
        public static Point TransformPixelsToDIP(Visual visual, double unitX, double unitY)
        {
            var matrix = GetCompositionTarget(visual).TransformFromDevice;

            return new Point((int)(matrix.M11 * unitX), (int)(matrix.M22 * unitY));
        }

        private static CompositionTarget GetCompositionTarget(Visual visual)
        {
            var presentationSource = PresentationSource.FromVisual(visual);
            if (presentationSource != null)
            {
                return presentationSource.CompositionTarget;
            }
            else
            {
                using var hwndSource = new HwndSource(default);
                return hwndSource.CompositionTarget;
            }
        }

        internal static bool TryGetMonitorWorkingArea(ManagedCommon.StartupPosition position, out Rectangle workingArea)
        {
            IntPtr hMonitor;
            switch (position)
            {
                case ManagedCommon.StartupPosition.PrimaryMonitor:
                    hMonitor = NativeMethods.MonitorFromPoint(default, NativeMethods.MonitorDefaultToPrimary);
                    break;
                case ManagedCommon.StartupPosition.Focus:
                    IntPtr foregroundWindowHandle = NativeMethods.GetForegroundWindow();
                    hMonitor = foregroundWindowHandle != IntPtr.Zero
                        ? NativeMethods.MonitorFromWindow(foregroundWindowHandle, NativeMethods.MonitorDefaultToNearest)
                        : NativeMethods.MonitorFromPoint(default, NativeMethods.MonitorDefaultToPrimary);
                    break;
                case ManagedCommon.StartupPosition.Cursor:
                default:
                    hMonitor = NativeMethods.GetCursorPos(out POINT cursorPos)
                        ? NativeMethods.MonitorFromPoint(cursorPos, NativeMethods.MonitorDefaultToNearest)
                        : NativeMethods.MonitorFromPoint(default, NativeMethods.MonitorDefaultToPrimary);
                    break;
            }

            if (TryGetMonitorInfo(hMonitor, out MONITORINFO monitorInfo) &&
                TryCreateWorkingArea(monitorInfo.RcWork, out workingArea))
            {
                return true;
            }

            if (position != ManagedCommon.StartupPosition.PrimaryMonitor)
            {
                IntPtr primaryMonitor = NativeMethods.MonitorFromPoint(default, NativeMethods.MonitorDefaultToPrimary);
                if (primaryMonitor != hMonitor &&
                    TryGetMonitorInfo(primaryMonitor, out monitorInfo) &&
                    TryCreateWorkingArea(monitorInfo.RcWork, out workingArea))
                {
                    return true;
                }
            }

            if (NativeMethods.SystemParametersInfo(NativeMethods.SpiGetWorkArea, 0, out RECT workArea, 0) &&
                TryCreateWorkingArea(workArea, out workingArea))
            {
                return true;
            }

            workingArea = Rectangle.Empty;
            return false;
        }

        private static bool TryCreateWorkingArea(RECT rcWork, out Rectangle workingArea)
        {
            int width = rcWork.Right - rcWork.Left;
            int height = rcWork.Bottom - rcWork.Top;
            if (width > 0 && height > 0)
            {
                workingArea = new Rectangle(rcWork.Left, rcWork.Top, width, height);
                return true;
            }

            workingArea = Rectangle.Empty;
            return false;
        }

        private static bool TryGetMonitorInfo(IntPtr hMonitor, out MONITORINFO monitorInfo)
        {
            if (hMonitor == IntPtr.Zero)
            {
                monitorInfo = default;
                return false;
            }

            monitorInfo = new MONITORINFO
            {
                CbSize = (uint)Marshal.SizeOf<MONITORINFO>(),
            };

            return NativeMethods.GetMonitorInfo(hMonitor, ref monitorInfo);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MONITORINFO
        {
            public uint CbSize;
            public RECT RcMonitor;
            public RECT RcWork;
            public uint DwFlags;
        }
    }
}
