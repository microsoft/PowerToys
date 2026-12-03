// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.SerializationContext;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using WinRT.Interop;

namespace Microsoft.PowerToys.Settings.UI.Helpers
{
    internal sealed class WindowHelper
    {
        // Upper bound on how long a window stays cloaked if no rendered frame is reported.
        private static readonly TimeSpan UncloakTimeout = TimeSpan.FromSeconds(2);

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

        private static bool SetCloaked(IntPtr hWnd, bool cloaked)
        {
            int value = cloaked ? 1 : 0;
            return NativeMethods.DwmSetWindowAttribute(hWnd, NativeMethods.DWMWA_CLOAK, ref value, sizeof(int)) == 0;
        }
    }
}
