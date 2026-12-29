// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;

using ManagedCommon;
using Microsoft.UI.Xaml;
using Peek.UI.Helpers;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;
using WinUIEx;

namespace Peek.UI.Extensions
{
    public static class WindowExtensions
    {
        public static double GetMonitorScale(this Window window)
        {
            var hwnd = new HWND(window.GetWindowHandle());
            return hwnd.GetMonitorScale();
        }

        internal static bool IsOnSameMonitor(this Window window, HWND otherWindow)
        {
            var hwnd = new HWND(window.GetWindowHandle());
            var windowMonitor = PInvoke_PeekUI.MonitorFromWindow(hwnd, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
            var otherMonitor = PInvoke_PeekUI.MonitorFromWindow(otherWindow, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
            return windowMonitor == otherMonitor;
        }

        internal static void CenterOnMonitor(this Window window, HWND hwndDesktop, double? width = null, double? height = null, bool keepCenter = false)
        {
            var hwndToCenter = new HWND(window.GetWindowHandle());

            // If the window is maximized, restore to normal state before change its size
            var placement = default(WINDOWPLACEMENT);
            if (PInvoke_PeekUI.GetWindowPlacement(hwndToCenter, ref placement))
            {
                if (placement.showCmd == SHOW_WINDOW_CMD.SW_MAXIMIZE)
                {
                    placement.showCmd = SHOW_WINDOW_CMD.SW_SHOWNORMAL;
                    if (!PInvoke_PeekUI.SetWindowPlacement(hwndToCenter, in placement))
                    {
                        Logger.LogError($"SetWindowPlacement failed with error {Marshal.GetLastWin32Error()}");
                    }
                }
            }
            else
            {
                Logger.LogError($"GetWindowPlacement failed with error {Marshal.GetLastWin32Error()}");
            }

            var monitor = PInvoke_PeekUI.MonitorFromWindow(hwndDesktop, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
            MONITORINFO info = default(MONITORINFO);
            info.cbSize = 40;
            PInvoke_PeekUI.GetMonitorInfo(monitor, ref info);
            PInvoke_PeekUI.GetWindowRect(hwndToCenter, out RECT windowRect);

            var currentWidth = Math.Max(1, windowRect.right - windowRect.left);
            var currentHeight = Math.Max(1, windowRect.bottom - windowRect.top);
            var monitorWidth = Math.Max(1, info.rcMonitor.right - info.rcMonitor.left);
            var monitorHeight = Math.Max(1, info.rcMonitor.bottom - info.rcMonitor.top);
            var cx = (info.rcMonitor.left + info.rcMonitor.right) / 2;
            var cy = (info.rcMonitor.bottom + info.rcMonitor.top) / 2;

            const SET_WINDOW_POS_FLAGS placementFlags =
                SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER;

            void MoveToTargetMonitor()
            {
                // Keep the window within the target monitor so Windows updates Peek's
                // monitor and DPI even when moving a large window onto a smaller display.
                var moveWidth = Math.Min(currentWidth, monitorWidth);
                var moveHeight = Math.Min(currentHeight, monitorHeight);
                var moveLeft = cx - (moveWidth / 2);
                var moveTop = cy - (moveHeight / 2);

                if (moveWidth == currentWidth && moveHeight == currentHeight)
                {
                    SetWindowPosOrThrow(
                        hwndToCenter, default, moveLeft, moveTop, 0, 0, placementFlags | SET_WINDOW_POS_FLAGS.SWP_NOSIZE);
                }
                else
                {
                    SetWindowPosOrThrow(
                        hwndToCenter, default, moveLeft, moveTop, moveWidth, moveHeight, placementFlags);
                }
            }

            if (!width.HasValue && !height.HasValue)
            {
                MoveToTargetMonitor();
                return;
            }

            var currentMonitor = PInvoke_PeekUI.MonitorFromWindow(hwndToCenter, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
            WindowPlacementHelper.Apply(
                currentMonitor != monitor,
                MoveToTargetMonitor,
                () =>
                {
                    // Use Peek's own DPI after relocation rather than hwndDesktop's DPI,
                    // since the invoking window may have a different DPI awareness context.
                    var dpi = PInvoke_PeekUI.GetDpiForWindow(hwndToCenter);
                    var scalingFactor = dpi > 0 ? dpi / 96d : 1d;

                    // Quantize requested size to the nearest physical pixel so content sizing stays stable
                    // and does not alternate between under/over-allocation during repeated resizes.
                    var w = width.HasValue
                        ? Math.Max(1, (int)Math.Round(width.Value * scalingFactor, MidpointRounding.AwayFromZero))
                        : currentWidth;
                    var h = height.HasValue
                        ? Math.Max(1, (int)Math.Round(height.Value * scalingFactor, MidpointRounding.AwayFromZero))
                        : currentHeight;
                    var left = cx - (w / 2);
                    var top = cy - (h / 2);

                    if (keepCenter && hwndDesktop == hwndToCenter)
                    {
                        // While navigating, resize around Peek's own center, inside the work area.
                        left = Math.Max(info.rcWork.left, Math.Min(((windowRect.left + windowRect.right) >> 1) - (w / 2), info.rcWork.right - w));
                        top = Math.Max(info.rcWork.top, Math.Min(((windowRect.top + windowRect.bottom) >> 1) - (h / 2), info.rcWork.bottom - h));
                    }

                    SetWindowPosOrThrow(
                        hwndToCenter, default, left, top, w, h, placementFlags);
                });
        }

        private static void SetWindowPosOrThrow(HWND hWnd, HWND hWndInsertAfter, int x, int y, int cx, int cy, SET_WINDOW_POS_FLAGS uFlags)
        {
            bool result = PInvoke_PeekUI.SetWindowPos(hWnd, hWndInsertAfter, x, y, cx, cy, uFlags);
            if (!result)
            {
                Marshal.ThrowExceptionForHR(Marshal.GetLastWin32Error());
            }
        }
    }
}
