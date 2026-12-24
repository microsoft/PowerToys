// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.PowerRename.UITests;

/// <summary>
/// One Explorer-to-window selection-transfer smoke. Layered tests own settings/menu permutations.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed partial class PowerRenameTests : PowerRenameTestBase
{
    private const string ModernPackageName = "PowerRenameContextMenu";
    private const int ExplorerTimeoutMS = 30_000;
    private const int MenuSurfaceTimeoutMS = 25_000;
    private const int MenuAttemptTimeoutMS = 90_000;

    private static bool explorerRefreshedForRegistration;
    private bool contextMenuTest;

    [TestCleanup]
    public async Task CleanupContextMenuTest()
    {
        if (!contextMenuTest)
        {
            return;
        }

        // Capture first: the base cleanup runs last, and by then Explorer is already gone.
        await CaptureFailureArtifactsBeforeCleanupAsync(TimeSpan.FromSeconds(2));
        KeyboardHelper.SendKeys(Key.Esc);
        ExplorerControl.CloseFileWindows();
    }

    [TestMethod(DisplayName = "PowerRename.ContextMenu.OpensWindowWithSelection")]
    [TestCategory("PowerRename")]
    public void InvokingTheContextMenuOpensPowerRenameWithTheSelection()
    {
        PrepareContextMenuTest();

        // The real user path: Explorer streams the selection to the UI over a pipe, not on argv.
        var folder = CreateTestFolder();
        var first = CreateFile(folder, "alpha.txt");
        var second = CreateFile(folder, "beta.txt");
        var explorer = OpenExplorer(folder);

        var menu = OpenMenuWithRetry(
            explorer,
            new[] { first, second },
            ModernSurfaceAvailable() ? ContextMenuSurface.Modern : ContextMenuSurface.Classic);
        var entry = ShellMenu.FindVisibleMenuItem(menu, ContextMenuCaption, timeoutMS: MenuSurfaceTimeoutMS);
        Assert.IsNotNull(entry, $"Explorer did not offer '{ContextMenuCaption}' for the selected files.");
        Step($"Invoking '{ContextMenuCaption}'");
        entry!.Invoke(msPostAction: 500);

        var window = WindowsFinder.WaitForWindowByApp(
            PowerRenameProcessName,
            info => info.Width > 0 && info.Height > 0,
            timeoutMS: WindowTimeoutMS);
        Assert.IsNotNull(window, "The PowerRename window did not open from the context menu.");

        var session = Session.FromProcess(PowerRenameProcessName, PowerToysModule.PowerRename, timeoutMS: WindowTimeoutMS);
        Assert.IsTrue(
            session.WaitFor(
                () => session.Has(By.AccessibilityId(SearchBoxAutomationId), timeoutMS: 1_000),
                WindowTimeoutMS,
                pollIntervalMS: 500),
            "The PowerRename window opened from the context menu but never became ready.");

        Assert.IsTrue(
            session.WaitFor(
                () => FindRowCheckBox(session, "alpha.txt", 500) is not null && FindRowCheckBox(session, "beta.txt", 500) is not null,
                timeoutMS: PreviewTimeoutMS,
                pollIntervalMS: 250),
            "The PowerRename window did not list both selected files.");
    }

    private static bool ModernPackageRegistered()
    {
        try
        {
            return new Windows.Management.Deployment.PackageManager()
                .FindPackagesForUser(string.Empty)
                .Any(package => package.Id.Name.Contains(ModernPackageName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    private enum ContextMenuSurface
    {
        /// <summary>The Windows 11 tier-1 (sparse-MSIX, <c>IExplorerCommand</c>) menu.</summary>
        Modern,

        /// <summary>The classic <c>#32768</c> menu, reached through "Show more options" on Windows 11.</summary>
        Classic,
    }

    private static bool ModernSurfaceAvailable() => IsWindows11OrNewer && ModernPackageRegistered();

    private static bool HasEntry(IReadOnlyList<string>? captions) =>
        captions?.Any(caption => caption.Equals(ContextMenuCaption, StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>
    /// Open the requested context-menu surface, re-establishing the Explorer selection before every
    /// attempt and reopening a stale window: a slow agent re-renders the file view asynchronously and
    /// silently drops the selection the gesture needs.
    /// </summary>
    private Session OpenMenuWithRetry(Session explorer, string[] paths, ContextMenuSurface surface)
    {
        var folder = Path.GetDirectoryName(paths[0])!;
        var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(MenuAttemptTimeoutMS);
        var selectionFailures = 0;

        do
        {
            KeyboardHelper.SendKeys(Key.Esc);
            var selected = TrySelectStable(explorer, paths);
            if (selected is null)
            {
                if (++selectionFailures >= 2)
                {
                    selectionFailures = 0;
                    explorer = OpenExplorer(folder);
                }

                Thread.Sleep(300);
                continue;
            }

            selectionFailures = 0;
            explorer = selected;

            var menu = surface == ContextMenuSurface.Classic
                ? OpenClassicMenu(explorer)
                : OpenModernMenu(explorer);
            if (menu is not null && MenuHasEntry(menu, surface))
            {
                return menu;
            }

            Thread.Sleep(300);
        }
        while (DateTime.UtcNow < deadline);

        Assert.Fail(
            $"Explorer never opened the {surface} context menu" +
            $" carrying '{ContextMenuCaption}' " +
            $"for [{string.Join(", ", paths.Select(Path.GetFileName))}]. " +
            $"Current foreground: {WindowControl.GetForegroundWindowInfo()}.");
        return null!;
    }

    private static bool MenuHasEntry(Session menu, ContextMenuSurface surface) =>
        surface == ContextMenuSurface.Classic
            ? HasEntry(ShellMenu.TryReadClassicItemCaptions(new IntPtr(menu.WindowHandle)))
            : ShellMenu.FindVisibleMenuItem(menu, ContextMenuCaption, timeoutMS: 5_000) is not null;

    private Session? OpenModernMenu(Session explorer)
    {
        TryEnsureExplorerForeground(explorer);
        Step("Opening the tier-1 Explorer context menu");
        var menu = ShellMenu.OpenForFocusedControl(explorer, timeoutMS: MenuSurfaceTimeoutMS);
        return menu is not null && WindowsFinder.ListByApp(ExplorerControl.ProcessName).Any(window =>
            window.Hwnd == menu.WindowHandle && ShellMenu.IsModernWindow(window))
            ? menu
            : null;
    }

    /// <summary>
    /// Reach the classic menu on either OS, using "Show more options" on Windows 11.
    /// </summary>
    private Session? OpenClassicMenu(Session explorer)
    {
        TryEnsureExplorerForeground(explorer);
        Step("Opening the classic Explorer context menu");
        return ShellMenu.OpenForFocusedControl(
            explorer,
            useClassicMenu: true,
            timeoutMS: MenuSurfaceTimeoutMS);
    }

    private void PrepareContextMenuTest()
    {
        contextMenuTest = true;
        Assert.IsTrue(ExplorerControl.CloseFileWindows(), "Stale Explorer file windows could not be closed before the test.");
    }

    private Session OpenExplorer(string folderPath)
    {
        EnsureContextMenuHandlersLoaded();
        ExplorerControl.CloseFileWindows();

        Step($"Opening Explorer at '{folderPath}'");
        var explorer = ExplorerControl.OpenFolder(folderPath, timeoutMS: ExplorerTimeoutMS);
        Assert.IsNotNull(explorer, $"Explorer did not open '{folderPath}'.");

        TryEnsureExplorerForeground(explorer!);
        return explorer!;
    }

    /// <summary>
    /// Both handlers register when the module is enabled. Restart Explorer once so it loads them.
    /// </summary>
    private static void EnsureContextMenuHandlersLoaded()
    {
        if (explorerRefreshedForRegistration)
        {
            return;
        }

        explorerRefreshedForRegistration = false;
        Thread.Sleep(3_000);
        Assert.IsTrue(
            ExplorerControl.RestartShell(timeoutMS: ExplorerTimeoutMS),
            "Explorer did not expose a taskbar in a fresh process after registering the PowerRename context-menu handlers.");
        explorerRefreshedForRegistration = true;
        Thread.Sleep(2_000);
    }

    private static Session? TrySelectStable(Session explorer, string[] paths)
    {
        if (ExplorerShell.SetSelectionAndWaitForStable(
                new IntPtr(explorer.WindowHandle), paths, paths[0], timeoutMS: 12_000, requiredConsecutiveMatches: 4).Succeeded)
        {
            return explorer;
        }

        var replacement = ExplorerControl.FindReplacementWindow(explorer, Path.GetDirectoryName(paths[0])!);
        if (replacement is not null &&
            ExplorerShell.SetSelectionAndWaitForStable(
                new IntPtr(replacement.WindowHandle), paths, paths[0], timeoutMS: 12_000, requiredConsecutiveMatches: 4).Succeeded)
        {
            return replacement;
        }

        return null;
    }

    private void TryEnsureExplorerForeground(Session explorer)
    {
        if (!WindowControl.WaitForForeground(new IntPtr(explorer.WindowHandle), ExplorerTimeoutMS, requiredConsecutiveMatches: 3))
        {
            Step(
                $"Explorer HWND {explorer.WindowHandle} did not become stable foreground; continuing. " +
                $"Current foreground: {WindowControl.GetForegroundWindowInfo()}.");
        }
    }
}
