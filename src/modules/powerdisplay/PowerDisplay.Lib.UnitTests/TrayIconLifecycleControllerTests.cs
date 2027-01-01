// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerDisplay.Common.Services;

namespace PowerDisplay.UnitTests;

[TestClass]
public sealed class TrayIconLifecycleControllerTests
{
    [TestMethod]
    public void Constructor_NullHost_ThrowsArgumentNullException()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => new TrayIconLifecycleController(null!));
    }

    [TestMethod]
    public void Apply_ShowCalledRepeatedly_InvokesAddOnceAndLogsNoFailures()
    {
        var host = new FakeTrayIconHost();
        var controller = new TrayIconLifecycleController(host);

        controller.Apply(shouldShow: true);
        controller.Apply(shouldShow: true);
        controller.Apply(shouldShow: true);

        Assert.IsTrue(controller.ShouldShow);
        Assert.IsTrue(controller.IsIconAdded);
        Assert.IsTrue(host.ShellHasIcon);
        Assert.AreEqual(1, host.AddCalls);
        Assert.AreEqual(0, host.AddFailureCount);
        Assert.AreEqual(0, host.DeleteCalls);
        Assert.AreEqual(1, host.WindowCreateCount);
        Assert.AreEqual(1, host.IconLoadCount);
        Assert.AreEqual(1, host.PopupMenuCreateCount);
        Assert.AreEqual(3, host.IconReadyCalls);
    }

    [TestMethod]
    public void Destroy_AfterRepeatedApplyShow_InvokesDeleteOnceAndReleasesResources()
    {
        var host = new FakeTrayIconHost();
        var controller = new TrayIconLifecycleController(host);

        controller.Apply(shouldShow: true);
        controller.Apply(shouldShow: true);
        controller.Apply(shouldShow: true);

        controller.Destroy();
        controller.Destroy();

        Assert.IsFalse(controller.ShouldShow);
        Assert.IsFalse(controller.IsIconAdded);
        Assert.IsFalse(host.ShellHasIcon);
        Assert.AreEqual(1, host.AddCalls);
        Assert.AreEqual(0, host.AddFailureCount);
        Assert.AreEqual(1, host.DeleteCalls);
        Assert.AreEqual(0, host.DeleteFailureCount);
        Assert.AreEqual(2, host.BeforeDestroyCalls);
        Assert.AreEqual(0, host.ActiveWindows);
        Assert.AreEqual(0, host.ActiveIcons);
        Assert.AreEqual(0, host.ActiveMenus);
    }

    [TestMethod]
    public void Apply_ToggleOffThenOnThenOff_ReAddsAndDeletesWithoutLeakingResources()
    {
        var host = new FakeTrayIconHost();
        var controller = new TrayIconLifecycleController(host);

        controller.Apply(shouldShow: true);
        Assert.IsTrue(controller.IsIconAdded);
        Assert.AreEqual(1, host.AddCalls);
        Assert.AreEqual(0, host.DeleteCalls);
        Assert.AreEqual(1, host.ActiveWindows);
        Assert.AreEqual(1, host.ActiveIcons);
        Assert.AreEqual(1, host.ActiveMenus);

        controller.Apply(shouldShow: false);
        Assert.IsFalse(controller.ShouldShow);
        Assert.IsFalse(controller.IsIconAdded);
        Assert.IsFalse(host.ShellHasIcon);
        Assert.AreEqual(1, host.AddCalls);
        Assert.AreEqual(1, host.DeleteCalls);
        Assert.AreEqual(0, host.ActiveWindows);
        Assert.AreEqual(0, host.ActiveIcons);
        Assert.AreEqual(0, host.ActiveMenus);

        controller.Apply(shouldShow: true);
        Assert.IsTrue(controller.ShouldShow);
        Assert.IsTrue(controller.IsIconAdded);
        Assert.IsTrue(host.ShellHasIcon);
        Assert.AreEqual(2, host.AddCalls);
        Assert.AreEqual(1, host.DeleteCalls);
        Assert.AreEqual(2, host.WindowCreateCount);
        Assert.AreEqual(2, host.IconLoadCount);
        Assert.AreEqual(2, host.PopupMenuCreateCount);
        Assert.AreEqual(1, host.ActiveWindows);
        Assert.AreEqual(1, host.ActiveIcons);
        Assert.AreEqual(1, host.ActiveMenus);

        controller.Destroy();
        Assert.IsFalse(controller.IsIconAdded);
        Assert.IsFalse(host.ShellHasIcon);
        Assert.AreEqual(2, host.DeleteCalls);
        Assert.AreEqual(0, host.AddFailureCount);
        Assert.AreEqual(0, host.DeleteFailureCount);
        Assert.AreEqual(0, host.ActiveWindows);
        Assert.AreEqual(0, host.ActiveIcons);
        Assert.AreEqual(0, host.ActiveMenus);
    }

    [TestMethod]
    public void HandleTaskbarRestart_WhenShown_ReAddsIconWithoutRecreatingResources()
    {
        var host = new FakeTrayIconHost();
        var controller = new TrayIconLifecycleController(host);

        controller.Apply(shouldShow: true);
        controller.Apply(shouldShow: true);

        host.SimulateExplorerRestart();
        controller.HandleTaskbarRestart();

        // Subsequent settings update after Explorer restart must not duplicate NIM_ADD.
        controller.Apply(shouldShow: true);

        Assert.IsTrue(controller.ShouldShow);
        Assert.IsTrue(controller.IsIconAdded);
        Assert.IsTrue(host.ShellHasIcon);
        Assert.AreEqual(1, host.TaskbarRestartCalls);
        Assert.AreEqual(2, host.AddCalls);
        Assert.AreEqual(0, host.AddFailureCount);
        Assert.AreEqual(1, host.WindowCreateCount);
        Assert.AreEqual(1, host.IconLoadCount);
        Assert.AreEqual(1, host.PopupMenuCreateCount);

        controller.Destroy();
        Assert.AreEqual(1, host.DeleteCalls);
        Assert.IsFalse(host.ShellHasIcon);
        Assert.AreEqual(0, host.ActiveWindows);
        Assert.AreEqual(0, host.ActiveIcons);
        Assert.AreEqual(0, host.ActiveMenus);
    }

    [TestMethod]
    public void HandleTaskbarRestart_WhenHiddenOrDestroyed_DoesNotAddIcon()
    {
        var host = new FakeTrayIconHost();
        var controller = new TrayIconLifecycleController(host);

        // Before icon has ever been shown.
        controller.HandleTaskbarRestart();
        Assert.AreEqual(0, host.AddCalls);
        Assert.AreEqual(0, host.WindowCreateCount);
        Assert.AreEqual(0, host.TaskbarRestartCalls);
        Assert.IsFalse(controller.IsIconAdded);

        // After Destroy().
        controller.Apply(shouldShow: true);
        controller.Destroy();
        controller.HandleTaskbarRestart();
        Assert.AreEqual(1, host.AddCalls);
        Assert.AreEqual(1, host.DeleteCalls);
        Assert.AreEqual(0, host.TaskbarRestartCalls);
        Assert.AreEqual(0, host.ActiveWindows);
        Assert.IsFalse(controller.IsIconAdded);

        // After Apply(false).
        controller.Apply(shouldShow: true);
        controller.Apply(shouldShow: false);
        controller.HandleTaskbarRestart();
        Assert.AreEqual(2, host.AddCalls);
        Assert.AreEqual(2, host.DeleteCalls);
        Assert.AreEqual(0, host.TaskbarRestartCalls);
        Assert.AreEqual(0, host.ActiveWindows);
        Assert.IsFalse(controller.IsIconAdded);
    }

    [TestMethod]
    public void HandleWindowPosChanging_WhenInitialAddFailed_RetriesAndReusesIconHandle()
    {
        var host = new FakeTrayIconHost();
        host.EnqueueAddResults(false, false, true);
        var controller = new TrayIconLifecycleController(host);

        controller.Apply(shouldShow: true);
        Assert.IsTrue(controller.ShouldShow);
        Assert.IsFalse(controller.IsIconAdded);
        Assert.AreEqual(1, host.AddCalls);
        Assert.AreEqual(1, host.AddFailureCount);
        Assert.AreEqual(0, host.PopupMenuCreateCount);
        Assert.AreEqual(0, host.IconReadyCalls);
        Assert.AreEqual(1, host.ActiveWindows);
        Assert.AreEqual(1, host.ActiveIcons);

        controller.HandleWindowPosChanging();
        Assert.IsFalse(controller.IsIconAdded);
        Assert.AreEqual(2, host.AddCalls);
        Assert.AreEqual(2, host.AddFailureCount);
        Assert.AreEqual(1, host.IconLoadCount);

        controller.HandleWindowPosChanging();
        Assert.IsTrue(controller.IsIconAdded);
        Assert.IsTrue(host.ShellHasIcon);
        Assert.AreEqual(3, host.AddCalls);
        Assert.AreEqual(2, host.AddFailureCount);
        Assert.AreEqual(1, host.WindowCreateCount);
        Assert.AreEqual(1, host.IconLoadCount);
        Assert.AreEqual(1, host.PopupMenuCreateCount);
        Assert.AreEqual(1, host.IconReadyCalls);

        // Once added, further WM_WINDOWPOSCHANGING notifications are ignored.
        controller.HandleWindowPosChanging();
        Assert.AreEqual(3, host.AddCalls);
    }

    [TestMethod]
    public void Destroy_WhenInitialAddFailed_SkipsDeleteAndReleasesResources()
    {
        var host = new FakeTrayIconHost();
        host.EnqueueAddResults(false);
        var controller = new TrayIconLifecycleController(host);

        controller.Apply(shouldShow: true);
        Assert.IsFalse(controller.IsIconAdded);
        Assert.AreEqual(1, host.ActiveWindows);
        Assert.AreEqual(1, host.ActiveIcons);

        controller.Destroy();

        Assert.IsFalse(controller.ShouldShow);
        Assert.IsFalse(controller.IsIconAdded);
        Assert.AreEqual(0, host.DeleteCalls);
        Assert.AreEqual(0, host.ActiveWindows);
        Assert.AreEqual(0, host.ActiveIcons);
        Assert.AreEqual(0, host.ActiveMenus);
    }

    [TestMethod]
    public void Destroy_WhenDeleteFails_StillResetsStateAndAllowsCleanReAdd()
    {
        var host = new FakeTrayIconHost();
        var controller = new TrayIconLifecycleController(host);

        controller.Apply(shouldShow: true);
        Assert.IsTrue(controller.IsIconAdded);

        // Explorer crashed right before Destroy(), causing NIM_DELETE to return false.
        host.SimulateExplorerRestart();
        controller.Destroy();

        Assert.IsFalse(controller.ShouldShow);
        Assert.IsFalse(controller.IsIconAdded);
        Assert.AreEqual(1, host.DeleteCalls);
        Assert.AreEqual(1, host.DeleteFailureCount);
        Assert.AreEqual(0, host.ActiveWindows);
        Assert.AreEqual(0, host.ActiveIcons);
        Assert.AreEqual(0, host.ActiveMenus);

        controller.Apply(shouldShow: true);

        Assert.IsTrue(controller.ShouldShow);
        Assert.IsTrue(controller.IsIconAdded);
        Assert.IsTrue(host.ShellHasIcon);
        Assert.AreEqual(2, host.AddCalls);
        Assert.AreEqual(0, host.AddFailureCount);
        Assert.AreEqual(1, host.ActiveWindows);
        Assert.AreEqual(1, host.ActiveIcons);
        Assert.AreEqual(1, host.ActiveMenus);
    }

    [TestMethod]
    public void HandleTaskbarRestart_WhenReAddFails_AllowsRetryOnWindowPosChanging()
    {
        var host = new FakeTrayIconHost();
        var controller = new TrayIconLifecycleController(host);

        controller.Apply(shouldShow: true);
        Assert.IsTrue(controller.IsIconAdded);

        host.SimulateExplorerRestart();
        host.EnqueueAddResults(false, true);

        controller.HandleTaskbarRestart();
        Assert.IsTrue(controller.ShouldShow);
        Assert.IsFalse(controller.IsIconAdded);
        Assert.AreEqual(2, host.AddCalls);
        Assert.AreEqual(1, host.AddFailureCount);

        controller.HandleWindowPosChanging();
        Assert.IsTrue(controller.IsIconAdded);
        Assert.IsTrue(host.ShellHasIcon);
        Assert.AreEqual(3, host.AddCalls);
        Assert.AreEqual(1, host.AddFailureCount);
        Assert.AreEqual(1, host.IconLoadCount);
    }

    [TestMethod]
    public void HandleTaskbarRestart_WhenShellRetainsIcon_FallsBackToModifyAndKeepsIconAdded()
    {
        var host = new FakeTrayIconHost();
        var controller = new TrayIconLifecycleController(host);

        controller.Apply(shouldShow: true);
        Assert.IsTrue(controller.IsIconAdded);

        // Display/DPI changes can broadcast TaskbarCreated while the Shell still keeps the existing icon.
        controller.HandleTaskbarRestart();

        Assert.IsTrue(controller.ShouldShow);
        Assert.IsTrue(controller.IsIconAdded);
        Assert.IsTrue(host.ShellHasIcon);
        Assert.AreEqual(1, host.TaskbarRestartCalls);
        Assert.AreEqual(2, host.AddCalls);
        Assert.AreEqual(1, host.ModifyCalls);
        Assert.AreEqual(0, host.AddFailureCount);

        // Subsequent settings updates skip NIM_ADD, and Destroy() still removes the icon cleanly.
        controller.Apply(shouldShow: true);
        Assert.AreEqual(2, host.AddCalls);
        Assert.AreEqual(1, host.ModifyCalls);

        controller.Destroy();
        Assert.IsFalse(controller.IsIconAdded);
        Assert.IsFalse(host.ShellHasIcon);
        Assert.AreEqual(1, host.DeleteCalls);
        Assert.AreEqual(0, host.DeleteFailureCount);
    }

    [TestMethod]
    public void HandleTaskbarRestart_ReentrantDuringOnIconReady_ReplaysAfterTransitionCompletes()
    {
        var host = new FakeTrayIconHost();
        var controller = new TrayIconLifecycleController(host);
        var simulatedCrash = false;

        host.OnIconReadyCallback = () =>
        {
            if (!simulatedCrash)
            {
                simulatedCrash = true;
                host.SimulateExplorerRestart();
                controller.HandleTaskbarRestart();
            }
        };

        controller.Apply(shouldShow: true);

        Assert.IsTrue(controller.ShouldShow);
        Assert.IsTrue(controller.IsIconAdded);
        Assert.IsTrue(host.ShellHasIcon);
        Assert.AreEqual(1, host.TaskbarRestartCalls);
        Assert.AreEqual(2, host.AddCalls);
        Assert.AreEqual(0, host.AddFailureCount);
        Assert.AreEqual(2, host.IconReadyCalls);
    }

    [TestMethod]
    public void WindowProcNotifications_ReentrantDuringApplyOrDestroy_AreIgnored()
    {
        var host = new FakeTrayIconHost();
        var controller = new TrayIconLifecycleController(host);

        host.OnEnsureWindowCallback = () => controller.HandleWindowPosChanging();
        host.OnReleaseResourcesCallback = () =>
        {
            controller.HandleWindowPosChanging();
            controller.HandleTaskbarRestart();
        };

        controller.Apply(shouldShow: true);
        Assert.IsTrue(controller.IsIconAdded);
        Assert.AreEqual(1, host.AddCalls);
        Assert.AreEqual(0, host.AddFailureCount);

        controller.Destroy();
        Assert.IsFalse(controller.ShouldShow);
        Assert.IsFalse(controller.IsIconAdded);
        Assert.AreEqual(1, host.AddCalls);
        Assert.AreEqual(1, host.DeleteCalls);
        Assert.AreEqual(0, host.ActiveWindows);
        Assert.AreEqual(0, host.ActiveIcons);
        Assert.AreEqual(0, host.ActiveMenus);
    }

    private sealed class FakeTrayIconHost : ITrayIconHost
    {
        private readonly Queue<bool> _addResults = new();

        private int _windowGeneration;
        private int? _shellIconWindowGeneration;

        public bool HasWindow { get; private set; }

        public bool HasIconData { get; private set; }

        public bool HasPopupMenu { get; private set; }

        public bool ShellHasIcon => _shellIconWindowGeneration.HasValue;

        public int WindowCreateCount { get; private set; }

        public int IconLoadCount { get; private set; }

        public int PopupMenuCreateCount { get; private set; }

        public int ActiveWindows { get; private set; }

        public int ActiveIcons { get; private set; }

        public int ActiveMenus { get; private set; }

        public int AddCalls { get; private set; }

        public int ModifyCalls { get; private set; }

        public int AddFailureCount { get; private set; }

        public int DeleteCalls { get; private set; }

        public int DeleteFailureCount { get; private set; }

        public int IconReadyCalls { get; private set; }

        public int TaskbarRestartCalls { get; private set; }

        public int BeforeDestroyCalls { get; private set; }

        public Action? OnEnsureWindowCallback { get; set; }

        public Action? OnIconReadyCallback { get; set; }

        public Action? OnReleaseResourcesCallback { get; set; }

        public void EnqueueAddResults(params bool[] results)
        {
            foreach (var result in results)
            {
                _addResults.Enqueue(result);
            }
        }

        public void SimulateExplorerRestart()
        {
            _shellIconWindowGeneration = null;
        }

        public bool EnsureWindow()
        {
            if (!HasWindow)
            {
                HasWindow = true;
                _windowGeneration++;
                WindowCreateCount++;
                ActiveWindows++;
                OnEnsureWindowCallback?.Invoke();
            }

            return true;
        }

        public bool EnsureIconData()
        {
            if (!HasIconData)
            {
                HasIconData = true;
                IconLoadCount++;
                ActiveIcons++;
            }

            return true;
        }

        public bool TryAddNotifyIcon()
        {
            AddCalls++;

            // Windows Shell returns FALSE for duplicate NIM_ADD with the same (hWnd, uID).
            if (_shellIconWindowGeneration == _windowGeneration)
            {
                return false;
            }

            var succeeded = _addResults.Count > 0 ? _addResults.Dequeue() : true;
            if (succeeded)
            {
                _shellIconWindowGeneration = _windowGeneration;
            }

            return succeeded;
        }

        public bool TryModifyNotifyIcon()
        {
            ModifyCalls++;
            return _shellIconWindowGeneration == _windowGeneration;
        }

        public void OnAddNotifyIconFailed() => AddFailureCount++;

        public void EnsurePopupMenu()
        {
            if (!HasPopupMenu)
            {
                HasPopupMenu = true;
                PopupMenuCreateCount++;
                ActiveMenus++;
            }
        }

        public void OnIconReady()
        {
            IconReadyCalls++;
            OnIconReadyCallback?.Invoke();
        }

        public void OnTaskbarRestart() => TaskbarRestartCalls++;

        public void OnBeforeDestroy() => BeforeDestroyCalls++;

        public bool TryDeleteNotifyIcon()
        {
            DeleteCalls++;

            var succeeded = _shellIconWindowGeneration == _windowGeneration;
            if (succeeded)
            {
                _shellIconWindowGeneration = null;
            }

            return succeeded;
        }

        public void OnDeleteNotifyIconFailed() => DeleteFailureCount++;

        public void ReleaseResources()
        {
            OnReleaseResourcesCallback?.Invoke();

            if (HasPopupMenu)
            {
                HasPopupMenu = false;
                ActiveMenus--;
            }

            if (HasIconData)
            {
                HasIconData = false;
                ActiveIcons--;
            }

            if (HasWindow)
            {
                HasWindow = false;
                ActiveWindows--;
            }
        }
    }
}
