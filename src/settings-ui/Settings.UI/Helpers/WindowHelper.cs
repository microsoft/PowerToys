// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.SerializationContext;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
using WinRT.Interop;

namespace Microsoft.PowerToys.Settings.UI.Helpers
{
    internal sealed class WindowHelper
    {
        // Upper bound on how long a window stays cloaked if no rendered frame is reported.
        private static readonly TimeSpan UncloakTimeout = TimeSpan.FromSeconds(2);

        private static readonly UIntPtr SizeLimitsSubclassId = 1;

        // Kept in a static field so the delegate passed to native code is never collected.
        private static readonly NativeMethods.SubclassProc SizeLimitsSubclassProc = SizeLimitsWindowProc;

        private static readonly Dictionary<IntPtr, SizeLimits> SizeLimitsByWindow = new();

        private static string _placementPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\PowerToys\settings-placement.json");

        /// <summary>
        /// Keeps the window cloaked from its first show until a frame with its loaded content is on screen.
        /// WinUI lays out and renders a window's content only once the window is shown, so without this
        /// the user sees an empty (white) window while the first frame is built.
        /// Call it before the window is shown for the first time.
        /// </summary>
        public static void CloakUntilContentRendered(Window window)
        {
            var hWnd = WindowNative.GetWindowHandle(window);
            if (!SetCloaked(hWnd, true))
            {
                return;
            }

            var isCloaked = true;
            var uncloakTimer = window.DispatcherQueue.CreateTimer();
            EventHandler<RenderedEventArgs> onRendered = null;
            TypedEventHandler<object, WindowEventArgs> onClosed = null;

            void Uncloak()
            {
                if (!isCloaked)
                {
                    return;
                }

                isCloaked = false;
                CompositionTarget.Rendered -= onRendered;
                window.Closed -= onClosed;
                uncloakTimer.Stop();
                SetCloaked(hWnd, false);
            }

            onRendered = async (_, _) =>
            {
                // Rendered is raised for every window on this thread, so wait for this window's content.
                if (window.Content is FrameworkElement { IsLoaded: false })
                {
                    return;
                }

                CompositionTarget.Rendered -= onRendered;

                try
                {
                    // Rendered fires when XAML submits the frame; the compositor needs a commit before it is
                    // on screen. Uncloaking earlier shows a blank window for a few frames.
                    await window.Compositor.RequestCommitAsync();
                }
                catch (Exception ex)
                {
                    Logger.LogError("Waiting for the first window frame failed", ex);
                }

                Uncloak();
            };

            onClosed = (_, _) => Uncloak();

            CompositionTarget.Rendered += onRendered;
            window.Closed += onClosed;

            uncloakTimer.Interval = UncloakTimeout;
            uncloakTimer.IsRepeating = false;
            uncloakTimer.Tick += (_, _) => Uncloak();
            uncloakTimer.Start();
        }

        public static WINDOWPLACEMENT DeserializePlacementOrDefault(IntPtr handle)
        {
            try
            {
                var json = File.ReadAllText(_placementPath);
                var placement = JsonSerializer.Deserialize<WINDOWPLACEMENT>(json, SourceGenerationContextContext.Default.WINDOWPLACEMENT);

                placement.Length = Marshal.SizeOf<WINDOWPLACEMENT>();
                placement.Flags = 0;
                placement.ShowCmd = (placement.ShowCmd == NativeMethods.SW_SHOWMAXIMIZED) ? NativeMethods.SW_SHOWMAXIMIZED : NativeMethods.SW_SHOWNORMAL;
                return placement;
            }
            catch (Exception)
            {
            }

            _ = NativeMethods.GetWindowPlacement(handle, out var defaultPlacement);
            return defaultPlacement;
        }

        public static void SerializePlacement(IntPtr handle)
        {
            _ = NativeMethods.GetWindowPlacement(handle, out var placement);
            try
            {
                var json = JsonSerializer.Serialize(placement, SourceGenerationContextContext.Default.WINDOWPLACEMENT);
                File.WriteAllText(_placementPath, json);
            }
            catch (Exception)
            {
            }
        }

        public static void SetTheme(Window window, ElementTheme theme)
        {
            if (window.Content is FrameworkElement rootElement)
            {
                rootElement.RequestedTheme = theme;
            }
        }

        /// <summary>
        /// Resizes the window to the given size in device-independent pixels.
        /// </summary>
        public static void SetSize(Window window, double width, double height)
        {
            var scale = GetScale(WindowNative.GetWindowHandle(window));
            window.AppWindow.Resize(new SizeInt32((int)(width * scale), (int)(height * scale)));
        }

        /// <summary>
        /// Limits how small and how large the user can make the window, in device-independent pixels,
        /// and fits the current size within the limits. A maximum of 0 means no limit.
        /// </summary>
        /// <remarks>
        /// The limits are applied through WM_GETMINMAXINFO with the DPI current at that time, so they keep
        /// their effective size when the window moves to a monitor with another scale.
        /// OverlappedPresenter.PreferredMinimumWidth and similar take physical pixels and don't follow DPI changes.
        /// </remarks>
        public static void SetSizeLimits(Window window, double minWidth, double minHeight, double maxWidth = 0, double maxHeight = 0)
        {
            var hWnd = WindowNative.GetWindowHandle(window);
            if (!SizeLimitsByWindow.ContainsKey(hWnd) && !NativeMethods.SetWindowSubclass(hWnd, SizeLimitsSubclassProc, SizeLimitsSubclassId, UIntPtr.Zero))
            {
                Logger.LogError("Failed to subclass the window to limit its size");
                return;
            }

            var limits = new SizeLimits(minWidth, minHeight, maxWidth, maxHeight);
            SizeLimitsByWindow[hWnd] = limits;

            var scale = GetScale(hWnd);
            var min = limits.GetMinSize(scale);
            var max = limits.GetMaxSize(scale);
            var size = window.AppWindow.Size;
            var width = Math.Clamp(size.Width, min.X, max.X);
            var height = Math.Clamp(size.Height, min.Y, max.Y);
            if (width != size.Width || height != size.Height)
            {
                window.AppWindow.Resize(new SizeInt32(width, height));
            }
        }

        public static void DisableMinimizeAndMaximize(Window window)
        {
            if (window.AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsMinimizable = false;
                presenter.IsMaximizable = false;
            }
        }

        private static double GetScale(IntPtr hWnd) => NativeMethods.GetDpiForWindow(hWnd) / 96d;

        private static IntPtr SizeLimitsWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, UIntPtr dwRefData)
        {
            if (msg == NativeMethods.WM_GETMINMAXINFO && SizeLimitsByWindow.TryGetValue(hWnd, out var limits))
            {
                var result = NativeMethods.DefSubclassProc(hWnd, msg, wParam, lParam);

                var scale = GetScale(hWnd);
                var min = limits.GetMinSize(scale);
                var max = limits.GetMaxSize(scale);
                var info = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                info.MinTrackSize = new POINT(Math.Max(min.X, info.MinTrackSize.X), Math.Max(min.Y, info.MinTrackSize.Y));
                info.MaxTrackSize = new POINT(Math.Min(max.X, info.MaxTrackSize.X), Math.Min(max.Y, info.MaxTrackSize.Y));
                Marshal.StructureToPtr(info, lParam, false);
                return result;
            }

            if (msg == NativeMethods.WM_NCDESTROY)
            {
                NativeMethods.RemoveWindowSubclass(hWnd, SizeLimitsSubclassProc, uIdSubclass);
                SizeLimitsByWindow.Remove(hWnd);
            }

            return NativeMethods.DefSubclassProc(hWnd, msg, wParam, lParam);
        }

        private static bool SetCloaked(IntPtr hWnd, bool cloaked)
        {
            int value = cloaked ? 1 : 0;
            return NativeMethods.DwmSetWindowAttribute(hWnd, NativeMethods.DWMWA_CLOAK, ref value, sizeof(int)) == 0;
        }

        private readonly struct SizeLimits
        {
            private readonly double _minWidth;
            private readonly double _minHeight;
            private readonly double _maxWidth;
            private readonly double _maxHeight;

            public SizeLimits(double minWidth, double minHeight, double maxWidth, double maxHeight)
            {
                _minWidth = minWidth;
                _minHeight = minHeight;
                _maxWidth = maxWidth;
                _maxHeight = maxHeight;
            }

            public POINT GetMinSize(double scale) => new((int)(_minWidth * scale), (int)(_minHeight * scale));

            // A maximum below the minimum is raised to the minimum.
            public POINT GetMaxSize(double scale) => new(
                _maxWidth > 0 ? (int)(Math.Max(_maxWidth, _minWidth) * scale) : int.MaxValue,
                _maxHeight > 0 ? (int)(Math.Max(_maxHeight, _minHeight) * scale) : int.MaxValue);
        }
    }
}
