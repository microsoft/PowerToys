// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Drawing;
using System.Globalization;
using System.IO.Compression;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Peek.UITests;

public partial class PeekFilePreviewTests
{
    private void RunRenderedNavigationWitness(bool consolidateExplorer = false)
    {
        const string PdfFixture = "6a.pdf";
        const string HtmlFixture = "6b.html";

        // Keep the original folder-navigation entry and every physical transition.
        // C++/ZIP observations reuse visits already required; no extra activation/setup.
        var files = GetTestAssetFiles();
        var names = files.Select(Path.GetFileName).ToArray();
        CollectionAssert.Contains(names, PdfFixture);
        CollectionAssert.Contains(names, HtmlFixture);
        var window = OpenPeekWindow(files[0]);
        if (consolidateExplorer)
        {
            AssertImageContent(window, "2");
        }

        var originalHandle = window.WindowHandle;
        var originalExplorer = explorerWindowHandle;
        using var resident = System.Diagnostics.Process.GetProcessById(window.ProcessId);
        _ = resident.SafeHandle;
        for (var index = 1; index < files.Count; index++)
        {
            window = NavigateToFileWithRetry(window, Key.Right, files[index]);
            EnsurePeekReady(window);
            TestContext.WriteLine($"Preview ready: {Path.GetFileName(files[index])}; HWND={window.WindowHandle}, PID={window.ProcessId}.");
            Assert.AreEqual(originalHandle, window.WindowHandle, "Rendering must not replace the original navigation HWND.");
            Assert.AreEqual(resident.Id, window.ProcessId);
            Assert.IsFalse(resident.HasExited);
            if (Path.GetExtension(files[index]).Equals(".cpp", StringComparison.OrdinalIgnoreCase))
            {
                AssertCodeContentRegion(window);
            }
            else if (Path.GetExtension(files[index]).Equals(".md", StringComparison.OrdinalIgnoreCase))
            {
                AssertMarkdownContent(window);
            }
            else if (names[index] == PdfFixture)
            {
                AssertPdfContent(window);
            }
            else if (names[index] == HtmlFixture)
            {
                AssertHtmlContent(window);
            }
            else if (Path.GetExtension(files[index]).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                AssertArchiveContent(window, files[index]);
            }
            else if (consolidateExplorer && Path.GetFileName(files[index]) == "8.png")
            {
                // The PNG checklist also checks Open with on a desktop with the default PNG association.
                AssertImageContent(window, "8");
                AssertVisible(window.Find<Button>(By.AccessibilityId("LaunchAppButton")));
                AssertExplorerForegroundRecovery(window, files[index]);
            }
            else if (consolidateExplorer && Path.GetFileName(files[index]) == "4.qoi")
            {
                AssertImageContent(window, "4");
            }
        }

        window = NavigateToFileWithRetry(window, Key.Left, files[^2]);
        Assert.AreEqual(originalHandle, window.WindowHandle);
        Assert.AreEqual(resident.Id, window.ProcessId);
        Assert.IsFalse(resident.HasExited);
        if (consolidateExplorer)
        {
            Assert.IsTrue(WindowControl.TryCloseByApp(PeekProcessName, timeoutMS: 10_000), "Close only the owned Peek before the distinct multi-selection activation.");
            var selectedFiles = files.Take(3).ToList();
            SetExplorerSelection(explorerWindowHandle, selectedFiles, selectedFiles[^1]);
            window = AssertSelectedFilesNavigation(selectedFiles);
            Assert.AreEqual(originalExplorer, explorerWindowHandle, "The multi-selection phase must reuse the original Explorer.");
            Assert.AreEqual(originalHandle, window.WindowHandle);
            Assert.AreEqual(resident.Id, window.ProcessId);
            Assert.IsFalse(resident.HasExited);
            var selection = WaitHelper.WaitForStable(
                () => ExplorerShell.TryGetSelection(new IntPtr(originalExplorer)),
                sample => sample is not null && sample.SelectedPaths.SetEquals(selectedFiles) &&
                    string.Equals(sample.FocusedPath, selectedFiles[^1], StringComparison.OrdinalIgnoreCase),
                ExplorerOpenTimeoutMS,
                ExplorerSelectionStableSamples);
            Assert.IsTrue(selection.Succeeded, "Multi-selection arrows must not rewrite the owned Shell subset or focused file.");
        }
    }

    private void AssertImageContent(Session window, string fixture)
    {
        var image = window.Find<Element>(By.AccessibilityId("ImagePreview"), 5_000);
        AssertVisible(image);
        AssertVisible(window.Find<Button>(By.AccessibilityId("PinButton")));
        if (!EnvironmentConfig.IsInPipeline)
        {
            TestContext.WriteLine("Image pixel comparison requires the configured visual platform; nonvisual content/control checks remain enabled.");
            return;
        }

        // Golden inputs: original TestAssets/{fixture} bytes and matching
        // TestSingleFilePreview_{fixture}_{Platform}.png, composed on that OS/DPI/theme.
        // For intentional UI changes, review actual source pixels before regenerating;
        // preserve unscaled crops/blank-image controls, then live-rerun this journey and
        // the full Peek suite. See the Peek profile's Fixture maintenance steps.
        var assembly = typeof(PeekFilePreviewTests).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(name =>
            name.EndsWith($"PeekFilePreviewTests_TestSingleFilePreview_{fixture}_{EnvironmentConfig.Platform}.png", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource);
        using var expected = new Bitmap(stream!);

        var path = Path.Combine(TestContext.TestResultsDirectory ?? Path.GetTempPath(), $"Peek-image-{fixture}.png");

        // Loaded can precede decoding/composition. Retry observation only, never the navigation or hotkey.
        var result = PeekImageCue.WaitForMatch(
            expected,
            () =>
            {
                window.ScreenshotVisibleWindow(path);
                return new Bitmap(path);
            },
            (size, score) => TestContext.WriteLine(
                $"Image {fixture}: frame={size}, whole preview-body similarity={score?.ToString("F2", CultureInfo.InvariantCulture) ?? "region not yet available"}."),
            timeoutMS: 15_000);
        TestContext.AddResultFile(path);
        Assert.IsTrue(result, $"Actual image {fixture} preview-body did not reach 95% similarity to the unchanged golden.");
    }

    private void AssertCodeContentRegion(Session window)
    {
        // This is the shipped Peek WebView, not an installed COM-handler fallback.
        var browser = window.Find<Element>(By.AccessibilityId("PreviewBrowser"), 10_000);
        Assert.IsTrue(bool.TryParse(browser.GetProperty("IsOffscreen"), out var offscreen) && !offscreen);
        const int CueWidth = 420;
        const int CueHeight = 128;
        Assert.IsTrue(browser.Width >= CueWidth && browser.Height >= CueHeight, "The visible WebView must fit the unscaled code cue.");
        if (!EnvironmentConfig.IsInPipeline)
        {
            TestContext.WriteLine("Code pixel comparison requires the configured visual platform; actual shipped browser/visibility checks remain enabled.");
            return;
        }

        var assembly = typeof(PeekFilePreviewTests).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(name =>
            name.EndsWith($"PeekFilePreviewTests_TestSingleFilePreview_5_{EnvironmentConfig.Platform}.png", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource);
        using var expected = new Bitmap(stream!);

        // The existing golden's content starts below its title bar, not at a
        // work-area-dependent center. Keep syntax colors, text and line numbers;
        // exclude only the OS frame/title/association and unused white canvas.
        // Intentional cue/golden changes must use TestAssets/5.cpp and the matching
        // platform's composed TestSingleFilePreview_5 golden, retaining text/gutter/syntax
        // negative controls. Review real UI first; rerun TestSwitchFilesWithArrowKeys
        // and the full live suite after regeneration (profile: Fixture maintenance).
        var expectedRegion = new Rectangle(1, 49, CueWidth, CueHeight);
        var path = Path.Combine(TestContext.TestResultsDirectory ?? Path.GetTempPath(), "Peek-code-content.png");
        var deadline = DateTime.UtcNow.AddSeconds(15);
        double similarity = 0;
        do
        {
            window.ScreenshotVisibleWindow(path);
            using var actual = new Bitmap(path);
            var origin = WindowHelper.GetVisibleBounds(new IntPtr(window.WindowHandle));
            var region = new Rectangle(browser.X - origin.Left, browser.Y - origin.Top, CueWidth, CueHeight);
            var score = PeekCodeCue.Score(expected, expectedRegion, actual, region);
            similarity = score.Text;
            TestContext.WriteLine($"Code cue sample: region={region}, text={score.Text:F2}%, gutter={score.Gutter:F2}%, syntax={score.Syntax:P1}.");
            if (score.Matches)
            {
                TestContext.WriteLine($"Actual shipped code cue: HWND={window.WindowHandle}, PID={window.ProcessId}, region={region}, text={score.Text:F2}%, gutter={score.Gutter:F2}%, syntax={score.Syntax:P1}.");
                TestContext.AddResultFile(path);
                return;
            }

            Thread.Sleep(250);
        }
        while (DateTime.UtcNow < deadline);
        TestContext.AddResultFile(path);
        Assert.Fail($"Code text/syntax/line-number content did not match the unchanged golden crop: {similarity:F2}%.");
    }

    private static void AssertMarkdownContent(Session window)
    {
        // A prepared URI/Loaded callback can still display an empty document.
        // Require the fixture's real visible rendered heading, not a container or title.
        var browser = window.Find<Element>(By.AccessibilityId("PreviewBrowser"), 5_000);
        AssertVisible(browser);
        const string Heading = "简单的 C++ 示例";
        var heading = window.FindWithin<Element>(browser, By.Name(Heading), 10_000);
        Assert.AreEqual(Heading, heading.Name, "The rendered heading must not be raw Markdown or an unrelated document.");
        AssertVisible(heading);
    }

    private void AssertPdfContent(Session window)
    {
        var browser = window.Find<Element>(By.AccessibilityId("PreviewBrowser"), 5_000);
        AssertVisible(browser);
        var marker = FindVisibleDocumentText(window, browser, "Peek PDF rendering marker");
        const string ZoomIn = "Zoom in";
        var zoom = window.FindWithin<Button>(browser, By.Name(ZoomIn), 10_000);
        Assert.IsTrue(
            zoom.Name == ZoomIn || (zoom.Name.StartsWith(ZoomIn + " (", StringComparison.Ordinal) && zoom.Name.EndsWith(')')),
            $"Expected the PDF viewer's {ZoomIn} button, with or without a shortcut hint; found '{zoom.Name}'.");
        AssertVisible(zoom);
        TestContext.WriteLine($"PDF page text '{marker.Name}' and viewer button '{zoom.Name}' visible in Peek HWND={window.WindowHandle}.");
    }

    private void AssertHtmlContent(Session window)
    {
        var browser = window.Find<Element>(By.AccessibilityId("PreviewBrowser"), 5_000);
        AssertVisible(browser);
        var heading = FindVisibleDocumentText(window, browser, "Peek HTML heading marker");
        var body = FindVisibleDocumentText(window, browser, "Peek HTML body reference");

        // Relative visible text sizes distinguish the styled H1 from plain text without a DPI-specific golden.
        Assert.IsTrue(heading.Height >= 2 * body.Height, "The fixture heading must render larger than the body text, not as raw markup.");
        TestContext.WriteLine($"HTML heading '{heading.Name}' ({heading.Height}px) and body '{body.Name}' ({body.Height}px) visible in Peek HWND={window.WindowHandle}.");
    }

    private static Element FindVisibleDocumentText(Session window, Element browser, string expectedText)
    {
        var text = window.FindWithin<Element>(browser, By.Name(expectedText), 10_000);
        Assert.AreEqual(expectedText, text.Name, "The expected text must be rendered, not embedded in raw markup or replaced by an error.");
        AssertVisible(text);
        return text;
    }

    private static void AssertArchiveContent(Session window, string archivePath)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var entries = archive.Entries.Where(entry => !entry.FullName.EndsWith('/')).ToArray();
        Assert.AreEqual(4, entries.Length, "Keep the original ZIP fixture; this is not a new archive conformance suite.");
        var tree = window.Find<Element>(By.AccessibilityId("ListControl"), 5_000);
        Assert.AreEqual("Tree", tree.ControlType);
        AssertVisible(tree);
        var root = window.FindWithin<Element>(tree, By.Name("TestAssets"));
        Assert.AreEqual("TreeItem", root.ControlType);
        Assert.AreEqual("TestAssets", root.Name);
        AssertVisible(root);
        foreach (var entry in entries)
        {
            // WinUI exposes expanded rows as siblings in the Tree's UIA collection,
            // not as descendants of the directory TreeItem.
            var item = window.FindWithin<Element>(tree, By.Name(entry.Name));
            Assert.AreEqual("TreeItem", item.ControlType);
            Assert.AreEqual(entry.Name, item.Name);
            AssertVisible(item);

            // The shipped label has a readable size before the exact byte count.
            var bytes = PeekArchiveSizeCue.GetByteCountSuffix(entry.Length, CultureInfo.CurrentCulture);
            var size = window.FindWithin<TextBlock>(item, By.Name(bytes));
            Assert.IsTrue(
                PeekArchiveSizeCue.HasByteCountSuffix(size.Name, bytes),
                $"Expected a readable size ending with '{bytes}' on archive row '{entry.Name}', but found '{size.Name}'.");
            AssertVisible(size);
        }

        AssertArchiveCount(window, "ArchiveDirectoryCount", 1);
        AssertArchiveCount(window, "ArchiveFileCount", entries.Length);
        var compressed = new FileInfo(archivePath).Length.ToString("N0", CultureInfo.CurrentCulture);
        var extracted = entries.Sum(entry => entry.Length).ToString("N0", CultureInfo.CurrentCulture);
        var summary = window.FindAll<TextBlock>(By.Name($"({compressed} bytes)")).Single(text =>
            text.Name.Contains($"({extracted} bytes)", StringComparison.Ordinal));
        AssertVisible(summary);
    }

    private static void AssertArchiveCount(Session window, string automationId, int expected)
    {
        var count = window.Find<TextBlock>(By.AccessibilityId(automationId));
        AssertVisible(count);
        Assert.IsTrue(
            PeekArchiveCountCue.HasExpectedCount(count.Name, expected),
            $"Expected {automationId} to show {expected}, but it showed '{count.Name}'.");
    }

    private static void AssertVisible(Element element)
    {
        Assert.IsTrue(
            bool.TryParse(element.GetProperty("IsOffscreen"), out var offscreen) && !offscreen &&
            element.Width > 0 && element.Height > 0,
            $"Expected a visibly realized content element: '{element.Name}'.");
    }
}
