// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace Peek.UITests;

[TestClass]
public partial class PeekFilePreviewTests : UITestBase
{
    private const string PeekProcessName = "PowerToys.Peek.UI";
    private const string PersonalizeRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValueName = "AppsUseLightTheme";
    private const int ExplorerOpenTimeoutMS = 30_000;
    private const int ExplorerOpenAttempts = 3;
    private const int ExplorerSelectionStableSamples = 4;
    private const int PeekWindowTimeoutMS = 30_000;
    private const int PreviewLoadTimeoutMS = 60_000;
    private const int PreviewOpenAttempts = 3;
    private const int MaxHotkeyAttempts = 3;
    private const int MaxNavigationAttempts = 3;
    private static readonly IDisposable PeekSettings;
    private static readonly string[] PeekModules = { "Peek" };

    private long explorerWindowHandle;
    private string? singleFilePreviewDirectory;
    private IReadOnlyList<string> expectedExplorerSelection = Array.Empty<string>();
    private string? expectedExplorerFocusedPath;

    private static bool appsUseLightThemeValueExisted;
    private static object? originalAppsUseLightThemeValue;
    private static RegistryValueKind originalAppsUseLightThemeValueKind;
    private static bool restoreAppsUseLightTheme;

    public PeekFilePreviewTests()
        : base(PowerToysModule.PowerToysSettings, WindowSize.Small_Vertical, enableModules: PeekModules)
    {
    }

    static PeekFilePreviewTests()
    {
        PeekSettings = SettingsConfigHelper.PreserveModuleSettings("Peek");
        try
        {
            ForcePipelineLightTheme();

            const string DefaultPeekSettings = """
                {
                  "name": "Peek",
                  "version": "1.0",
                  "properties": {}
                }
                """;
            SettingsConfigHelper.UpdateModuleSettings(
                "Peek",
                DefaultPeekSettings,
                settings =>
                {
                    var properties = settings["properties"] as JsonObject ?? new JsonObject();
                    properties["ActivationShortcut"] = new JsonObject
                    {
                        ["win"] = false,
                        ["ctrl"] = true,
                        ["alt"] = false,
                        ["shift"] = false,
                        ["code"] = 32,
                        ["key"] = "Space",
                    };
                    properties["AlwaysRunNotElevated"] = new JsonObject { ["value"] = true };
                    properties["CloseAfterLosingFocus"] = new JsonObject { ["value"] = false };
                    properties["ConfirmFileDelete"] = new JsonObject { ["value"] = true };
                    properties["EnableSpaceToActivate"] = new JsonObject { ["value"] = false };
                    settings["properties"] = properties;
                });
        }
        catch
        {
            PeekSettings.Dispose();
            throw;
        }
    }

    [ClassCleanup]
    public static void RestoreClassState()
    {
        try
        {
            if (!restoreAppsUseLightTheme)
            {
                return;
            }

            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(PersonalizeRegistryPath);
                if (appsUseLightThemeValueExisted)
                {
                    key.SetValue(AppsUseLightThemeValueName, originalAppsUseLightThemeValue!, originalAppsUseLightThemeValueKind);
                }
                else
                {
                    key.DeleteValue(AppsUseLightThemeValueName, throwOnMissingValue: false);
                }
            }
            catch
            {
            }
        }
        finally
        {
            PeekSettings.Dispose();
        }
    }

    protected override IReadOnlyList<string> StaleProcessNames { get; } = new[]
    {
        "PowerToys",
        "PowerToys.Settings",
        "PowerToys.FancyZonesEditor",
        PeekProcessName,
    };

    [TestInitialize]
    public void PreparePeekTest()
    {
        CloseTestWindows();
        WindowControl.TryCloseByApp("PowerToys.Settings");
    }

    [TestCleanup]
    public async Task CleanupPeekTest()
    {
        await CaptureFailureArtifactsBeforeCleanupAsync(TimeSpan.FromSeconds(2));
        CloseTestWindows(preservePeekProcess: singleFilePreviewDirectory is null && pinSessionWitnessDirectory is null);
        if (singleFilePreviewDirectory is not null)
        {
            Directory.Delete(singleFilePreviewDirectory, recursive: true);
            singleFilePreviewDirectory = null;
        }

        if (pinSessionWitnessDirectory is not null)
        {
            Directory.Delete(pinSessionWitnessDirectory, recursive: true);
            pinSessionWitnessDirectory = null;
        }
    }

    [TestMethod(DisplayName = "Peek.FilePreview.Folder")]
    [TestCategory("Preview files")]
    public void PeekFolderFilePreview()
    {
        var folderPath = Path.GetFullPath(@".\TestAssets");
        var peekWindow = OpenPeekWindow(folderPath);

        peekWindow.Find<TextBlock>(By.Name("File Type: File folder"), 5_000);
    }

    [TestMethod(DisplayName = "Peek.FilePreview.JPEGImage")]
    [TestCategory("Preview files")]
    public void PeekJPEGImagePreview()
    {
        TestSingleFilePreview(Path.GetFullPath(@".\TestAssets\2.jpg"), "2");
    }

    [TestMethod(DisplayName = "Peek.FilePreview.QOIImage")]
    [TestCategory("Preview files")]
    public void PeekQOIImagePreview()
    {
        TestSingleFilePreview(Path.GetFullPath(@".\TestAssets\4.qoi"), "4");
    }

    [TestMethod(DisplayName = "Peek.FilePreview.CPPSourceCode")]
    [TestCategory("Preview files")]
    public void PeekCPPSourceCodePreview()
    {
        TestSingleFilePreview(Path.GetFullPath(@".\TestAssets\5.cpp"), "5");
    }

    [TestMethod(DisplayName = "Peek.FilePreview.MarkdownDocument")]
    [TestCategory("Preview files")]
    public void PeekMarkdownDocumentPreview()
    {
        TestSingleFilePreview(Path.GetFullPath(@".\TestAssets\6.md"), "6");
    }

    [TestMethod(DisplayName = "Peek.FilePreview.ZIPArchive")]
    [TestCategory("Preview files")]
    public void PeekZIPArchivePreview()
    {
        TestSingleFilePreview(Path.GetFullPath(@".\TestAssets\7.zip"), "7");
    }

    [TestMethod(DisplayName = "Peek.FilePreview.PNGImage")]
    [TestCategory("Preview files")]
    public void PeekPNGImagePreview()
    {
        TestSingleFilePreview(Path.GetFullPath(@".\TestAssets\8.png"), "8");
    }

    [TestMethod(DisplayName = "Peek.WindowPinning.PinAndSwitchImages")]
    [TestCategory("Window Pinning")]
    public void TestPinWindowAndSwitchImages()
    {
        var firstImagePath = Path.GetFullPath(@".\TestAssets\8.png");
        var secondImagePath = Path.GetFullPath(@".\TestAssets\2.jpg");
        var runPinSessionWitness = string.Equals(
            Environment.GetEnvironmentVariable(PinSessionWitnessEnvironmentVariable),
            "1",
            StringComparison.Ordinal);
        if (runPinSessionWitness)
        {
            (firstImagePath, secondImagePath) = PreparePinSessionWitnessImages(firstImagePath, secondImagePath);
        }

        var initialWindow = OpenPeekWindow(firstImagePath);
        using var pinSessionResident = runPinSessionWitness ? Process.GetProcessById(initialWindow.ProcessId) : null;
        if (runPinSessionWitness)
        {
            _ = pinSessionResident!.SafeHandle; // Hold the original kernel process identity through every close/reopen.
            TestContext.WriteLine($"OPT-IN resident captured before any close: pid={initialWindow.ProcessId}, start={pinSessionResident!.StartTime:O}.");
            ObservePinSession(initialWindow, initialWindow, firstImagePath, pinned: false, "initial unpinned preview");
        }

        var movedBounds = MoveWindowBy(initialWindow, 100, 50);

        ClickPinButton(initialWindow);
        CloseTestWindows();

        var secondWindow = OpenPeekWindow(secondImagePath);
        AssertBoundsEqual(movedBounds, GetWindowBounds(secondWindow), "when switching images while pinned");
        if (runPinSessionWitness)
        {
            RunPinSessionWitness(initialWindow, secondWindow, firstImagePath, secondImagePath, movedBounds, pinSessionResident!);
        }
    }

    [TestMethod(DisplayName = "Peek.Explorer.ForegroundRecovery")]
    public void ExplorerRegainsForegroundWithoutClosingPeek()
    {
        var imagePath = Path.GetFullPath(@".\TestAssets\8.png");
        var peek = OpenPeekWindow(imagePath);
        var explorer = new IntPtr(explorerWindowHandle);
        var peekHandle = new IntPtr(peek.WindowHandle);
        WindowHelper.MoveWindow(explorer, 20, 20);
        WindowHelper.MoveWindow(peekHandle, 400, 200);
        Assert.IsTrue(WindowControl.WaitForForeground(peekHandle), "Peek should own foreground before the Explorer recovery.");

        Assert.IsTrue(
            WindowControl.TryClickExposedCaption(explorer, message => TestContext.WriteLine(message)),
            "Explorer should expose a safe caption for physical activation.");

        // Observe only: another activation or selection write would hide a missed caption click.
        var restored = WaitHelper.WaitForStable(
            () => WindowControl.GetForegroundWindowHandle() == explorer ? ExplorerShell.TryGetSelection(explorer) : null,
            selection => selection is not null && selection.SelectedPaths.SetEquals([imagePath]) &&
                string.Equals(selection.FocusedPath, imagePath, StringComparison.OrdinalIgnoreCase),
            ExplorerOpenTimeoutMS,
            ExplorerSelectionStableSamples);
        Assert.IsTrue(restored.Succeeded, "The caption click should restore the original Explorer foreground without changing its selection or focused item.");
        Assert.IsTrue(
            WindowsFinder.ListByApp(PeekProcessName).Any(window => window.Hwnd == peek.WindowHandle),
            "Foreground recovery must not close or restart the existing Peek window.");
    }

    [TestMethod(DisplayName = "Peek.WindowPinning.PinAndReopen")]
    [TestCategory("Window Pinning")]
    public void TestPinWindowAndReopen()
    {
        var imagePath = Path.GetFullPath(@".\TestAssets\8.png");
        var initialWindow = OpenPeekWindow(imagePath);
        var movedBounds = MoveWindowBy(initialWindow, 150, 75);

        ClickPinButton(initialWindow);
        CloseTestWindows();

        var reopenedWindow = OpenPeekWindow(imagePath);
        AssertBoundsEqual(movedBounds, GetWindowBounds(reopenedWindow), "after reopening while pinned");
    }

    [TestMethod(DisplayName = "Peek.WindowPinning.UnpinAndSwitchFiles")]
    [TestCategory("Window Pinning")]
    public void TestUnpinWindowAndSwitchFiles()
    {
        var firstFilePath = Path.GetFullPath(@".\TestAssets\8.png");
        var secondFilePath = Path.GetFullPath(@".\TestAssets\2.jpg");
        var pinnedWindow = OpenPeekWindow(firstFilePath);
        var movedBounds = MoveWindowBy(pinnedWindow, 200, 100);
        var movedCenter = movedBounds.Center;

        ClickPinButton(pinnedWindow);
        ClickPinButton(pinnedWindow);
        CloseTestWindows(preservePeekProcess: false);

        var unpinnedWindow = OpenPeekWindow(secondFilePath);
        var unpinnedBounds = GetWindowBounds(unpinnedWindow);
        var unpinnedCenter = unpinnedBounds.Center;

        var sizeChanged = Math.Abs(movedBounds.Width - unpinnedBounds.Width) > 10 ||
                          Math.Abs(movedBounds.Height - unpinnedBounds.Height) > 10;
        var centerChanged = Math.Abs(movedCenter.X - unpinnedCenter.X) > 50 ||
                            Math.Abs(movedCenter.Y - unpinnedCenter.Y) > 50;

        Assert.IsTrue(sizeChanged, "Window size should be different for different file types.");
        Assert.IsTrue(centerChanged, "Window center should move to its default position when unpinned.");
    }

    [TestMethod(DisplayName = "Peek.WindowPinning.UnpinAndReopen")]
    [TestCategory("Window Pinning")]
    public void TestUnpinWindowAndReopen()
    {
        var imagePath = Path.GetFullPath(@".\TestAssets\8.png");
        var initialWindow = OpenPeekWindow(imagePath);
        var runColdWitness = string.Equals(
            Environment.GetEnvironmentVariable(ColdUnpinWitnessEnvironmentVariable),
            "1",
            StringComparison.Ordinal);
        using var coldOriginal = runColdWitness ? Process.GetProcessById(initialWindow.ProcessId) : null;
        var coldOriginalStart = runColdWitness ? coldOriginal!.StartTime : default;
        if (runColdWitness)
        {
            _ = coldOriginal!.SafeHandle;
        }

        var movedBounds = MoveWindowBy(initialWindow, 250, 125);

        ClickPinButton(initialWindow);
        ClickPinButton(initialWindow);
        CloseTestWindows(preservePeekProcess: false);

        var reopenedWindow = OpenPeekWindow(imagePath);
        var reopenedBounds = GetWindowBounds(reopenedWindow);
        var openedAtDefault = Math.Abs(movedBounds.Left - reopenedBounds.Left) > 50 ||
                              Math.Abs(movedBounds.Top - reopenedBounds.Top) > 50;

        Assert.IsTrue(openedAtDefault, "Unpinned window should open at its default position.");
        if (runColdWitness)
        {
            AssertColdPeekReplacement(initialWindow, coldOriginal!, coldOriginalStart, reopenedWindow, "PNG to PNG");
            TestContext.WriteLine($"Cold same-file bounds: moved={movedBounds}; fresh PNG={reopenedBounds}.");
            RunColdUnpinSwitchFromFreshPng(reopenedWindow, Path.GetFullPath(@".\TestAssets\2.jpg"));
        }
    }

    [TestMethod(DisplayName = "Peek.OpenWithDefaultProgram.ClickButton")]
    [TestCategory("Open with default program")]
    public void TestOpenWithDefaultProgramByButton()
    {
        var zipPath = Path.GetFullPath(@".\TestAssets\7.zip");
        var peekWindow = OpenPeekWindow(zipPath);

        peekWindow.Find<Button>(By.AccessibilityId("LaunchAppButton"), 5_000).Invoke();

        Assert.IsTrue(
            WaitForExplorerTitle(Path.GetFileNameWithoutExtension(zipPath), 10_000),
            "The default program did not open the ZIP archive after clicking the launch button.");
    }

    [TestMethod(DisplayName = "Peek.OpenWithDefaultProgram.PressEnter")]
    [TestCategory("Open with default program")]
    public void TestOpenWithDefaultProgramByEnter()
    {
        var zipPath = Path.GetFullPath(@".\TestAssets\7.zip");
        var peekWindow = OpenPeekWindow(zipPath);

        peekWindow.Find<Button>(By.AccessibilityId("LaunchAppButton"), 5_000).Focus();
        KeyboardHelper.SendKeys(Key.Enter);

        Assert.IsTrue(
            WaitForExplorerTitle(Path.GetFileNameWithoutExtension(zipPath), 10_000),
            "The default program did not open the ZIP archive after pressing Enter.");
    }

    [TestMethod(DisplayName = "Peek.FileNavigation.SwitchFilesWithArrowKeys")]
    [TestCategory("File Navigation")]
    public void TestSwitchFilesWithArrowKeys()
    {
        var testFiles = GetTestAssetFiles();
        var peekWindow = OpenPeekWindow(testFiles[0]);

        for (var index = 1; index < testFiles.Count; index++)
        {
            peekWindow = NavigateToFileWithRetry(peekWindow, Key.Right, testFiles[index]);
        }

        // Every real Shell item and format was visited above. Keep the first
        // reverse transition to witness the physical Left binding and the actual
        // Shell-to-preview path. Remaining reverse permutations and both end wraps
        // are proved by SessionTests.FolderCyclePreservesOrderAndDeferredSelectionInBothDirections.
        // Format rendering assertions stay in the individual visual tests.
        NavigateToFileWithRetry(peekWindow, Key.Left, testFiles[^2]);
    }

    [TestMethod(DisplayName = "Peek.FileNavigation.SwitchBetweenSelectedFiles")]
    [TestCategory("File Navigation")]
    public void TestSwitchBetweenSelectedFiles()
    {
        var selectedFiles = GetTestAssetFiles().Take(3).ToList();
        var explorerWindow = OpenExplorerAndSelect(selectedFiles[0]);
        SetExplorerSelection(explorerWindow, selectedFiles, selectedFiles[^1]);

        var peekWindow = SendPeekHotkeyWithRetry(selectedFiles[2]);
        EnsurePeekWindowInteractive(peekWindow);
        var expectedNames = selectedFiles.Select(path => Path.GetFileNameWithoutExtension(path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var visitedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            FileNameFromTitle(peekWindow.WindowTitle, expectedNames),
        };

        const int maxAttempts = 10;
        for (var attempt = 1; attempt <= maxAttempts && visitedNames.Count < expectedNames.Count; attempt++)
        {
            var previousTitle = peekWindow.WindowTitle;
            EnsurePeekWindowInteractive(peekWindow);
            EnsurePeekWindowForeground(peekWindow);
            KeyboardHelper.SendKeys(Key.Left);
            var changedWindow = WaitForSelectedFileChange(previousTitle, expectedNames, timeoutMS: 2_000);
            if (changedWindow is null)
            {
                TestContext.WriteLine(
                    $"Selected-file navigation attempt {attempt}/{maxAttempts} made no progress from '{previousTitle}'. Retrying.");
                continue;
            }

            peekWindow = changedWindow;
            visitedNames.Add(FileNameFromTitle(peekWindow.WindowTitle, expectedNames));
        }

        CollectionAssert.AreEquivalent(
            expectedNames.ToList(),
            visitedNames.ToList(),
            $"Peek should visit every selected file and no unselected files. Visited: {string.Join(", ", visitedNames)}.");
    }

    private Session OpenPeekWindow(string filePath)
    {
        OpenExplorerAndSelect(filePath);

        for (var attempt = 1; attempt <= PreviewOpenAttempts; attempt++)
        {
            try
            {
                var peekWindow = SendPeekHotkeyWithRetry(filePath);
                EnsurePeekReady(peekWindow);
                return peekWindow;
            }
            catch (AssertFailedException ex) when (attempt < PreviewOpenAttempts)
            {
                TestContext.WriteLine(
                    $"Peek activation/readiness attempt {attempt}/{PreviewOpenAttempts} failed for " +
                    $"'{Path.GetFileName(filePath)}': {ex.Message}. Restarting Peek before retrying activation.");
                WindowControl.TryCloseByApp(PeekProcessName, timeoutMS: 10_000);
                Assert.IsTrue(StopPeekProcess(), "Peek did not stop before the next activation attempt.");
            }
        }

        Assert.Fail($"Peek did not become ready for '{Path.GetFileName(filePath)}'.");
        return null!;
    }

    private Session OpenExplorerAndSelect(string filePath)
    {
        Assert.IsTrue(File.Exists(filePath) || Directory.Exists(filePath), $"Test asset does not exist: {filePath}");

        var normalizedPath = filePath.TrimEnd(Path.DirectorySeparatorChar);
        var selectedItemName = Path.GetFileName(normalizedPath);
        TestContext.WriteLine(GetActivationDiagnostics($"Opening Explorer for '{normalizedPath}'"));

        for (var attempt = 1; attempt <= ExplorerOpenAttempts; attempt++)
        {
            CloseExplorerFileWindows();

            var existingHandles = WindowsFinder.ListByApp("explorer")
                .Where(IsExplorerFileWindow)
                .Select(window => window.Hwnd)
                .ToHashSet();

            using var launchProcess = Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/n,/select,\"{normalizedPath}\"",
                UseShellExecute = true,
            });
            TestContext.WriteLine(
                $"Explorer launch attempt {attempt}/{ExplorerOpenAttempts}: " +
                $"launcherPid={launchProcess?.Id.ToString(CultureInfo.InvariantCulture) ?? "unknown"}, existingHwnds=[{string.Join(", ", existingHandles)}].");

            var explorerWindow = WindowsFinder.WaitForWindowByApp(
                "explorer",
                window => IsExplorerFileWindow(window) && !existingHandles.Contains(window.Hwnd),
                ExplorerOpenTimeoutMS);

            if (explorerWindow is null)
            {
                TestContext.WriteLine(GetActivationDiagnostics($"No fresh Explorer HWND after launch attempt {attempt}"));
                continue;
            }

            var expectedExplorerTitle = Path.GetFileName(Path.GetDirectoryName(normalizedPath));
            Assert.IsNotNull(expectedExplorerTitle, $"Test asset '{normalizedPath}' has no parent folder for Explorer to open.");
            if (!WaitForExplorerWindowTitle(explorerWindow.WindowHandle, expectedExplorerTitle, ExplorerOpenTimeoutMS))
            {
                TestContext.WriteLine(
                    GetActivationDiagnostics(
                        $"Explorer HWND {explorerWindow.WindowHandle} did not navigate to '{expectedExplorerTitle}' after launch attempt {attempt}"));
                continue;
            }

            if (!SetAndWaitForExplorerSelection(
                    explorerWindow.WindowHandle,
                    [normalizedPath],
                    normalizedPath,
                    ExplorerOpenTimeoutMS))
            {
                TestContext.WriteLine(
                    GetActivationDiagnostics(
                        $"Explorer HWND {explorerWindow.WindowHandle} did not become foreground with a stable '{selectedItemName}' selection after launch attempt {attempt}"));
                continue;
            }

            explorerWindowHandle = explorerWindow.WindowHandle;
            expectedExplorerSelection = [normalizedPath];
            expectedExplorerFocusedPath = normalizedPath;
            TestContext.WriteLine(
                $"Explorer ready for '{selectedItemName}': hwnd={explorerWindow.WindowHandle}, " +
                $"pid={explorerWindow.ProcessId}, title='{explorerWindow.WindowTitle}', " +
                $"session={GetProcessSessionId(explorerWindow.ProcessId)}, elevated={FormatElevation(explorerWindow.IsElevated)}.");
            return explorerWindow;
        }

        Assert.Fail(
            $"Explorer did not establish its window, folder, foreground and exact selection for {selectedItemName} after {ExplorerOpenAttempts} attempts." +
            Environment.NewLine + GetActivationDiagnostics("Explorer readiness failed"));
        return null!;
    }

    private static bool WaitForExplorerWindowTitle(long windowHandle, string expectedTitle, int timeoutMS)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMS);

        while (DateTime.UtcNow < deadline)
        {
            var window = WindowControl.EnumerateAllWindows()
                .FirstOrDefault(candidate => candidate.Hwnd.ToInt64() == windowHandle);
            if (window.Hwnd != IntPtr.Zero &&
                window.Title.Contains(expectedTitle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            Thread.Sleep(250);
        }

        return false;
    }

    private void SetExplorerSelection(
        Session explorerWindow,
        IReadOnlyList<string> selectedPaths,
        string focusedPath)
    {
        var normalizedPaths = selectedPaths.Select(NormalizePath).ToList();
        var normalizedFocusedPath = NormalizePath(focusedPath);

        bool selectionEstablished = SetAndWaitForExplorerSelection(
            explorerWindow.WindowHandle,
            normalizedPaths,
            normalizedFocusedPath,
            ExplorerOpenTimeoutMS);
        string selectionMessage =
            $"Explorer did not establish the expected selection [{string.Join(", ", normalizedPaths.Select(Path.GetFileName))}] " +
            $"with '{Path.GetFileName(normalizedFocusedPath)}' focused.";
        Assert.IsTrue(selectionEstablished, selectionMessage);

        explorerWindowHandle = explorerWindow.WindowHandle;
        expectedExplorerSelection = normalizedPaths;
        expectedExplorerFocusedPath = normalizedFocusedPath;
    }

    private static bool SetAndWaitForExplorerSelection(
        long windowHandle,
        IReadOnlyList<string> selectedPaths,
        string focusedPath,
        int timeoutMS)
    {
        var timer = Stopwatch.StartNew();
        var window = new IntPtr(windowHandle);
        if (!WindowControl.WaitForForeground(window, timeoutMS: Math.Min(2_000, timeoutMS)))
        {
            Console.WriteLine($"Peek Explorer foreground recovery: target={windowHandle}; current={WindowControl.GetForegroundWindowInfo()}.");
            bool clicked = WindowControl.TryClickExposedCaption(window);
            Console.WriteLine($"Peek Explorer caption click issued={clicked}; current={WindowControl.GetForegroundWindowInfo()}.");
        }

        var remaining = timeoutMS - (int)timer.ElapsedMilliseconds;
        if (remaining <= 0)
        {
            Console.WriteLine($"Peek Explorer readiness budget expired during foreground recovery for HWND {windowHandle}.");
            return false;
        }

        var result = ExplorerShell.SetSelectionAndWaitForStable(
            window,
            selectedPaths,
            focusedPath,
            remaining,
            ExplorerSelectionStableSamples);
        if (!result.Succeeded)
        {
            string selection = result.LastObservation is null
                ? "(unavailable)"
                : string.Join(", ", result.LastObservation.SelectedPaths);
            Console.WriteLine(
                $"Peek Explorer selection readiness failed: target={windowHandle}; foreground={WindowControl.GetForegroundWindowInfo()}; " +
                $"selected=[{selection}]; " +
                $"focused={result.LastObservation?.FocusedPath}; error={result.LastException}.");
        }

        return result.Succeeded;
    }

    private static string NormalizePath(string path)
    {
        return Path.GetFullPath(path.TrimEnd(Path.DirectorySeparatorChar));
    }

    private Session SendPeekHotkeyWithRetry(string expectedPath)
    {
        for (var attempt = 1; attempt <= MaxHotkeyAttempts; attempt++)
        {
            var visiblePeekWindows = WindowsFinder.ListByApp(PeekProcessName);
            var visiblePeekWindow = visiblePeekWindows.Count > 0 ? visiblePeekWindows[0] : null;
            if (visiblePeekWindow is not null)
            {
                return WaitForInitializedPeekWindow(
                    expectedPath,
                    visiblePeekWindow.Hwnd,
                    visiblePeekWindow.ProcessId,
                    visiblePeekWindow.Title,
                    ElevationHelper.IsProcessElevated(visiblePeekWindow.ProcessId),
                    attempt);
            }

            Assert.IsFalse(
                expectedExplorerSelection.Count == 0 || string.IsNullOrEmpty(expectedExplorerFocusedPath),
                "Explorer selection expectations were not initialized before Peek activation.");
            var explorerReady = explorerWindowHandle != 0 &&
                                SetAndWaitForExplorerSelection(
                    explorerWindowHandle,
                    expectedExplorerSelection,
                    expectedExplorerFocusedPath!,
                    ExplorerOpenTimeoutMS);
            Assert.IsTrue(
                explorerReady,
                $"Explorer did not become foreground with the expected stable selection before Peek hotkey attempt {attempt}.");

            TestContext.WriteLine(
                $"Peek hotkey attempt {attempt}/{MaxHotkeyAttempts} for '{Path.GetFileName(expectedPath)}': " +
                $"explorerHwnd={explorerWindowHandle}, explorerReady={explorerReady}, " +
                $"foregroundHwnd={WindowControl.GetForegroundWindowHandle().ToInt64()}.");
            KeyboardHelper.SendKeys(Key.Ctrl, Key.Space);
            var appearedWindow = WindowsFinder.WaitForWindowByApp(
                PeekProcessName,
                _ => true,
                PeekWindowTimeoutMS);
            if (appearedWindow is not null)
            {
                return WaitForInitializedPeekWindow(
                    expectedPath,
                    appearedWindow.WindowHandle,
                    appearedWindow.ProcessId,
                    appearedWindow.WindowTitle,
                    appearedWindow.IsElevated,
                    attempt);
            }

            TestContext.WriteLine(GetActivationDiagnostics($"No matching Peek window after hotkey attempt {attempt}"));
        }

        Assert.Fail(
            $"Peek did not open {Path.GetFileName(expectedPath)} after {MaxHotkeyAttempts} hotkey attempts." +
            Environment.NewLine + GetActivationDiagnostics("Peek activation failed"));
        return null!;
    }

    private Session WaitForInitializedPeekWindow(
        string expectedPath,
        long windowHandle,
        int processId,
        string initialTitle,
        bool? isElevated,
        int hotkeyAttempt)
    {
        TestContext.WriteLine(
            $"Peek window appeared after hotkey attempt {hotkeyAttempt}: hwnd={windowHandle}, " +
            $"pid={processId}, initialTitle='{initialTitle}', " +
            $"session={GetProcessSessionId(processId)}, elevated={FormatElevation(isElevated)}. " +
            $"Waiting for expected title without resending the hotkey.");

        EnsurePeekWindowForeground(windowHandle);
        var initializedWindow = WaitForPeekWindow(expectedPath, PeekWindowTimeoutMS);
        if (initializedWindow is not null)
        {
            EnsurePeekWindowForeground(initializedWindow);
            TestContext.WriteLine(
                $"Peek initialized after hotkey attempt {hotkeyAttempt}: hwnd={initializedWindow.WindowHandle}, " +
                $"pid={initializedWindow.ProcessId}, title='{initializedWindow.WindowTitle}', " +
                $"session={GetProcessSessionId(initializedWindow.ProcessId)}, elevated={FormatElevation(initializedWindow.IsElevated)}.");
            return initializedWindow;
        }

        Assert.Fail(
            $"Peek window appeared after hotkey attempt {hotkeyAttempt}, but did not initialize for " +
            $"{Path.GetFileName(expectedPath)} within {PeekWindowTimeoutMS / 1_000}s." +
            Environment.NewLine + GetActivationDiagnostics("Peek window initialization failed"));
        return null!;
    }

    private string GetActivationDiagnostics(string stage)
    {
        var output = new StringBuilder();
        using var testHost = Process.GetCurrentProcess();
        var foreground = WindowControl.GetForegroundWindowInfo();
        output.AppendLine(CultureInfo.InvariantCulture, $"[{DateTime.UtcNow:O}] {stage}");
        output
            .Append(CultureInfo.InvariantCulture, $"Test host: pid={testHost.Id}, session={GetProcessSessionId(testHost.Id)}, ")
            .AppendLine(CultureInfo.InvariantCulture, $"elevated={ElevationHelper.IsCurrentProcessElevated()}.");
        output
            .Append(CultureInfo.InvariantCulture, $"Foreground: hwnd={foreground.Hwnd.ToInt64()}, pid={foreground.ProcessId}, ")
            .Append(CultureInfo.InvariantCulture, $"process='{foreground.ProcessName}', class='{foreground.ClassName}', title='{foreground.Title}', ")
            .AppendLine(CultureInfo.InvariantCulture, $"elevated={FormatElevation(foreground.IsElevated)}.");
        output
            .Append(CultureInfo.InvariantCulture, $"Settings session: pid={Session.ProcessId}, session={GetProcessSessionId(Session.ProcessId)}, ")
            .AppendLine(CultureInfo.InvariantCulture, $"elevated={FormatElevation(Session.IsElevated)}.");
        output
            .Append(CultureInfo.InvariantCulture, $"Configured Peek shortcut: Ctrl+Space; AlwaysRunNotElevated=true; EnableSpaceToActivate=false; ")
            .AppendLine(CultureInfo.InvariantCulture, $"AppsUseLightTheme={ReadAppsUseLightTheme()?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}.");
        AppendProcessDiagnostics(output, "PowerToys");
        AppendProcessDiagnostics(output, "explorer");
        AppendProcessDiagnostics(output, PeekProcessName);
        AppendWindowDiagnostics(output, "explorer");
        AppendWindowDiagnostics(output, PeekProcessName);
        return output.ToString();
    }

    private static void AppendProcessDiagnostics(StringBuilder output, string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        if (processes.Length == 0)
        {
            output.AppendLine(CultureInfo.InvariantCulture, $"Process '{processName}': none.");
            return;
        }

        foreach (var process in processes)
        {
            using (process)
            {
                output
                    .Append(CultureInfo.InvariantCulture, $"Process '{processName}': pid={process.Id}, session={GetProcessSessionId(process.Id)}, ")
                    .Append(CultureInfo.InvariantCulture, $"elevated={FormatElevation(ElevationHelper.IsProcessElevated(process.Id))}, ")
                    .AppendLine(CultureInfo.InvariantCulture, $"mainHwnd={GetMainWindowHandle(process)}.");
            }
        }
    }

    private static void AppendWindowDiagnostics(StringBuilder output, string appName)
    {
        var windows = WindowsFinder.ListByApp(appName);
        if (windows.Count == 0)
        {
            output.AppendLine(CultureInfo.InvariantCulture, $"Windows for '{appName}': none.");
            return;
        }

        foreach (var window in windows)
        {
            output
                .Append(CultureInfo.InvariantCulture, $"Window for '{appName}': hwnd={window.Hwnd}, pid={window.ProcessId}, ")
                .AppendLine(CultureInfo.InvariantCulture, $"class='{window.ClassName}', title='{window.Title}', size={window.Width}x{window.Height}.");
        }
    }

    private static int? GetProcessSessionId(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.SessionId;
        }
        catch
        {
            return null;
        }
    }

    private static long? GetMainWindowHandle(Process process)
    {
        try
        {
            return process.MainWindowHandle.ToInt64();
        }
        catch
        {
            return null;
        }
    }

    private static string FormatElevation(bool? elevated) => elevated?.ToString() ?? "unknown";

    private static void ForcePipelineLightTheme()
    {
        if (!EnvironmentConfig.IsInPipeline)
        {
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(PersonalizeRegistryPath);
            appsUseLightThemeValueExisted = key.GetValueNames()
                .Contains(AppsUseLightThemeValueName, StringComparer.OrdinalIgnoreCase);
            if (appsUseLightThemeValueExisted)
            {
                originalAppsUseLightThemeValue = key.GetValue(AppsUseLightThemeValueName);
                originalAppsUseLightThemeValueKind = key.GetValueKind(AppsUseLightThemeValueName);
            }

            key.SetValue(AppsUseLightThemeValueName, 1, RegistryValueKind.DWord);
            restoreAppsUseLightTheme = true;
        }
        catch
        {
        }
    }

    private static int? ReadAppsUseLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeRegistryPath);
            return key?.GetValue(AppsUseLightThemeValueName) is int value ? value : null;
        }
        catch
        {
            return null;
        }
    }

    private static Session? WaitForPeekWindow(string filePath, int timeoutMS)
    {
        return WindowsFinder.WaitForWindowByApp(
            PeekProcessName,
            window => WindowTitleMatches(window.Title, filePath),
            timeoutMS);
    }

    private static Session? WaitForSelectedFileChange(string previousTitle, HashSet<string> expectedNames, int timeoutMS)
    {
        return WindowsFinder.WaitForWindowByApp(
            PeekProcessName,
            window => !string.Equals(window.Title, previousTitle, StringComparison.OrdinalIgnoreCase) &&
                      expectedNames.Any(name => TitleMatchesName(window.Title, name)),
            timeoutMS);
    }

    private static bool WindowTitleMatches(string title, string filePath)
    {
        return TitleMatchesName(title, Path.GetFileName(filePath)) ||
               TitleMatchesName(title, Path.GetFileNameWithoutExtension(filePath));
    }

    private static bool TitleMatchesName(string title, string name)
    {
        return string.Equals(title, name, StringComparison.OrdinalIgnoreCase) ||
               title.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase) ||
               title.StartsWith(name + " -", StringComparison.OrdinalIgnoreCase);
    }

    private Session NavigateToFileWithRetry(Session peekWindow, Key key, string expectedPath)
    {
        for (var attempt = 1; attempt <= MaxNavigationAttempts; attempt++)
        {
            var expectedWindow = WaitForPeekWindow(expectedPath, timeoutMS: 500);
            if (expectedWindow is not null)
            {
                return expectedWindow;
            }

            EnsurePeekWindowInteractive(peekWindow);
            EnsurePeekWindowForeground(peekWindow);
            KeyboardHelper.SendKeys(key);

            expectedWindow = WaitForPeekWindow(expectedPath, PeekWindowTimeoutMS);
            if (expectedWindow is not null)
            {
                return expectedWindow;
            }
        }

        Assert.Fail(
            $"Peek did not navigate to {Path.GetFileName(expectedPath)} after " +
            $"{MaxNavigationAttempts} {key} key attempts.");
        return null!;
    }

    private void EnsurePeekWindowForeground(Session peekWindow)
    {
        EnsurePeekWindowForeground(peekWindow.WindowHandle);
    }

    private void EnsurePeekWindowForeground(long windowHandle)
    {
        var nativeWindowHandle = new IntPtr(windowHandle);
        bool isForeground = WindowControl.WaitForForeground(nativeWindowHandle, PeekWindowTimeoutMS, pollIntervalMS: 250);
        string foregroundMessage =
            $"Peek HWND {windowHandle} did not become the foreground window within " +
            $"{PeekWindowTimeoutMS / 1_000}s." + Environment.NewLine +
            GetActivationDiagnostics("Peek foreground activation failed");
        Assert.IsTrue(isForeground, foregroundMessage);
    }

    private static void EnsurePeekReady(Session peekWindow)
    {
        EnsurePeekWindowInteractive(peekWindow);

        var previewState = peekWindow.Find<Element>(By.AccessibilityId("PreviewStateAutomationPeer"), 15_000);
        bool loaded = previewState.WaitForValue("Loaded", timeoutMS: PreviewLoadTimeoutMS);
        string loadedMessage =
            $"Peek did not finish loading '{peekWindow.WindowTitle}' within {PreviewLoadTimeoutMS / 1_000}s. " +
            $"Last preview state: '{previewState.GetValue()}'.";
        Assert.IsTrue(loaded, loadedMessage);

        var loadingIndicator = peekWindow
            .FindAll<Element>(By.AccessibilityId("LoadingIndicator"), 1_000)
            .FirstOrDefault();

        if (loadingIndicator is not null)
        {
            Assert.IsTrue(
                loadingIndicator.WaitForGone(PreviewLoadTimeoutMS),
                $"Peek's loading indicator did not disappear for '{peekWindow.WindowTitle}'.");
        }
    }

    private static void EnsurePeekWindowInteractive(Session peekWindow)
    {
        peekWindow.Find<Button>(By.AccessibilityId("PinButton"), 15_000);
    }

    private static string FileNameFromTitle(string title, HashSet<string> expectedNames)
    {
        var match = expectedNames.FirstOrDefault(name => TitleMatchesName(title, name));
        Assert.IsFalse(string.IsNullOrEmpty(match), $"Unexpected Peek window title '{title}'.");
        return match!;
    }

    private static bool WaitForExplorerTitle(string title, int timeoutMS)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMS);
        while (DateTime.UtcNow < deadline)
        {
            if (WindowsFinder.ListByApp("explorer").Any(window => TitleMatchesName(window.Title, title)))
            {
                return true;
            }

            Thread.Sleep(250);
        }

        return false;
    }

    private void TestSingleFilePreview(string filePath, string expectedFileName)
    {
        // A single Explorer selection can still include neighboring files in Peek's title counter.
        singleFilePreviewDirectory = Path.Combine(Path.GetTempPath(), "PowerToys.Peek.UITests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(singleFilePreviewDirectory);
        var isolatedFilePath = Path.Combine(singleFilePreviewDirectory, Path.GetFileName(filePath));
        File.Copy(filePath, isolatedFilePath);

        var previewWindow = OpenPeekWindow(isolatedFilePath);
        VisualAssert.AreEqual(TestContext, previewWindow, expectedFileName);
    }

    private static WindowBounds MoveWindowBy(Session window, int offsetX, int offsetY)
    {
        var originalBounds = GetWindowBounds(window);
        WindowHelper.MoveWindow(
            new IntPtr(window.WindowHandle),
            originalBounds.Left + offsetX,
            originalBounds.Top + offsetY);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        WindowBounds movedBounds;
        do
        {
            movedBounds = GetWindowBounds(window);
            if (Math.Abs(movedBounds.Left - (originalBounds.Left + offsetX)) <= 5 &&
                Math.Abs(movedBounds.Top - (originalBounds.Top + offsetY)) <= 5)
            {
                return movedBounds;
            }

            Thread.Sleep(100);
        }
        while (DateTime.UtcNow < deadline);

        Assert.Fail("Peek window did not move to the requested position.");
        return default;
    }

    private static WindowBounds GetWindowBounds(Session window)
    {
        var (left, top, right, bottom) = WindowHelper.GetWindowBounds(new IntPtr(window.WindowHandle));
        Assert.IsTrue(right > left && bottom > top, "Peek window has invalid bounds.");
        return new WindowBounds(left, top, right - left, bottom - top);
    }

    private static void AssertBoundsEqual(WindowBounds expected, WindowBounds actual, string scenario)
    {
        Assert.AreEqual(expected.Left, actual.Left, 5, $"Window X position should remain the same {scenario}.");
        Assert.AreEqual(expected.Top, actual.Top, 5, $"Window Y position should remain the same {scenario}.");
        Assert.AreEqual(expected.Width, actual.Width, 10, $"Window width should remain the same {scenario}.");
        Assert.AreEqual(expected.Height, actual.Height, 10, $"Window height should remain the same {scenario}.");
    }

    private static void ClickPinButton(Session peekWindow)
    {
        peekWindow.Find<Button>(By.AccessibilityId("PinButton"), 5_000).Click(msPostAction: 500);
    }

    private static List<string> GetTestAssetFiles()
    {
        var testAssetsPath = Path.GetFullPath(@".\TestAssets");
        return Directory.GetFiles(testAssetsPath, "*.*", SearchOption.TopDirectoryOnly)
            .Where(file => !Path.GetFileName(file).StartsWith('.'))
            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void CloseTestWindows(bool preservePeekProcess = true)
    {
        var peekClosed = WindowControl.TryCloseByApp(PeekProcessName, timeoutMS: 10_000);
        var peekSettled = preservePeekProcess ? WaitForPeekProcessInputIdle() : StopPeekProcess();
        var explorerClosed = CloseExplorerFileWindows();

        if (!peekClosed || !peekSettled)
        {
            TestContext.WriteLine(
                preservePeekProcess
                    ? "Cleanup could not close Peek and wait for its UI thread to become idle within 10 seconds."
                    : "Cleanup could not close and stop Peek within 10 seconds.");
        }

        if (!explorerClosed)
        {
            TestContext.WriteLine("Cleanup could not close every File Explorer window within 10 seconds.");
        }

        explorerWindowHandle = 0;
        expectedExplorerSelection = Array.Empty<string>();
        expectedExplorerFocusedPath = null;
    }

    private static bool WaitForPeekProcessInputIdle()
    {
        var processes = Process.GetProcessesByName(PeekProcessName);
        try
        {
            foreach (var process in processes)
            {
                if (!process.WaitForInputIdle(10_000))
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    private static bool StopPeekProcess()
    {
        return WindowControl.TryKillProcessTreeByNameAndWait(PeekProcessName);
    }

    private static bool CloseExplorerFileWindows()
    {
        return WindowControl.TryCloseByApp("explorer", IsExplorerFileWindow, timeoutMS: 10_000);
    }

    private static bool IsExplorerFileWindow(WindowsFinder.WindowInfo window)
    {
        return string.Equals(window.ClassName, "CabinetWClass", StringComparison.OrdinalIgnoreCase);
    }

    private readonly record struct WindowBounds(int Left, int Top, int Width, int Height)
    {
        public (int X, int Y) Center => (Left + (Width / 2), Top + (Height / 2));
    }
}
