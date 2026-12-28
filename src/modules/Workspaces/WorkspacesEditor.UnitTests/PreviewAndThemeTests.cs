// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Drawing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WorkspacesCsharpLibrary.Data;
using WorkspacesEditor.Helpers;
using WorkspacesEditor.Models;
using WorkspacesEditor.Utils;

namespace WorkspacesEditor.UnitTests
{
    [TestClass]
    public sealed class PreviewAndThemeTests
    {
        [TestMethod]
        public void RenderPreviewIconsBitmap_UnresolvedAppMonitor_StillRendersAllApplicationIcons()
        {
            var wrapper = new ProjectWrapper
            {
                Id = $"{{{Guid.NewGuid()}}}",
                Name = "Unresolved Monitor Workspace",
                Applications =
                [
                    new ApplicationWrapper
                    {
                        Application = "Notepad",
                        ApplicationPath = @"C:\Windows\System32\notepad.exe",
                        Position = new ApplicationWrapper.WindowPositionWrapper { X = 10, Y = 10, Width = 640, Height = 480 },
                        Monitor = 2,
                    },
                ],
                MonitorConfiguration =
                [
                    new MonitorConfigurationWrapper
                    {
                        MonitorNumber = 1,
                        Dpi = 96,
                        MonitorRectDpiAware = new MonitorConfigurationWrapper.MonitorRectWrapper { Left = 0, Top = 0, Width = 1920, Height = 1080 },
                    },
                ],
            };

            var project = new Project(wrapper);
            Assert.IsTrue(project.HasUnresolvedMonitors);

            using Bitmap iconsBitmap = DrawHelper.RenderPreviewIconsBitmap(project);
            Assert.IsNotNull(iconsBitmap);
            Assert.AreEqual(32, iconsBitmap.Width);
            Assert.AreEqual(24, iconsBitmap.Height);
        }

        [TestMethod]
        public void RenderPreviewBitmap_ZeroApplicationsWithValidMonitors_RendersMonitorOutline()
        {
            var wrapper = new ProjectWrapper
            {
                Id = $"{{{Guid.NewGuid()}}}",
                Name = "Empty Desktop",
                Applications = [],
                MonitorConfiguration =
                [
                    new MonitorConfigurationWrapper
                    {
                        MonitorNumber = 1,
                        Dpi = 96,
                        MonitorRectDpiAware = new MonitorConfigurationWrapper.MonitorRectWrapper { Left = 0, Top = 0, Width = 1920, Height = 1080 },
                    },
                ],
            };

            var project = new Project(wrapper);
            Assert.IsFalse(project.CanBeSaved);
            Assert.IsFalse(project.HasUnresolvedMonitors);

            using Bitmap preview = DrawHelper.RenderPreviewBitmap(project, new Rectangle(0, 0, 1920, 1080), isDarkTheme: true);
            Assert.IsNotNull(preview);
            Assert.AreEqual(192, preview.Width);
            Assert.AreEqual(129, preview.Height);
            Assert.IsTrue(preview.GetPixel(50, 50).A > 0, "Monitor rectangle should be rendered even when no applications are present.");
        }

        [TestMethod]
        public void RenderPreviewBitmap_ExcludingAllApps_PreservesPreviewDimensions()
        {
            var wrapper = new ProjectWrapper
            {
                Id = $"{{{Guid.NewGuid()}}}",
                Name = "Dimension Stability",
                Applications =
                [
                    new ApplicationWrapper
                    {
                        Application = "Notepad",
                        ApplicationPath = @"C:\Windows\System32\notepad.exe",
                        Position = new ApplicationWrapper.WindowPositionWrapper { X = 100, Y = 100, Width = 640, Height = 480 },
                        Monitor = 1,
                    },
                ],
                MonitorConfiguration =
                [
                    new MonitorConfigurationWrapper
                    {
                        MonitorNumber = 1,
                        Dpi = 96,
                        MonitorRectDpiAware = new MonitorConfigurationWrapper.MonitorRectWrapper { Left = 0, Top = 0, Width = 1920, Height = 1080 },
                    },
                ],
            };

            var project = new Project(wrapper);
            var bounds = new Rectangle(0, 0, 1920, 1080);

            using Bitmap withApp = DrawHelper.RenderPreviewBitmap(project, bounds, isDarkTheme: true);
            project.Applications[0].IsIncluded = false;
            using Bitmap withoutApp = DrawHelper.RenderPreviewBitmap(project, bounds, isDarkTheme: true);

            Assert.IsNotNull(withApp);
            Assert.IsNotNull(withoutApp);
            Assert.AreEqual(withApp.Size, withoutApp.Size);
        }

        [TestMethod]
        public void ThemeHelper_IsDarkTheme_DoesNotThrowHeadless()
        {
            _ = ThemeHelper.IsDarkTheme();
        }
    }
}
