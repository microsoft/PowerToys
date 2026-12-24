// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#if PEEK_RENDERED_NAVIGATION_CANDIDATE
using System.Drawing;
using System.Globalization;
using System.IO.Compression;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Peek.UITests;

public partial class PeekFilePreviewTests
{
    [TestMethod(DisplayName = "Peek.Candidate.RenderedNavigation")]
    [TestCategory("Rendered navigation candidate")]
    public void RenderedNavigationCandidate()
    {
        // Keep the original folder-navigation entry and every physical transition.
        // C++/ZIP observations reuse visits already required; no extra activation/setup.
        var files = GetTestAssetFiles();
        var window = OpenPeekWindow(files[0]);
        var originalHandle = window.WindowHandle;
        using var resident = System.Diagnostics.Process.GetProcessById(window.ProcessId);
        _ = resident.SafeHandle;
        for (var index = 1; index < files.Count; index++)
        {
            window = NavigateToFileWithRetry(window, Key.Right, files[index]);
            Assert.AreEqual(originalHandle, window.WindowHandle, "Rendering must not replace the original navigation HWND.");
            Assert.AreEqual(resident.Id, window.ProcessId);
            Assert.IsFalse(resident.HasExited);
            if (Path.GetExtension(files[index]).Equals(".cpp", StringComparison.OrdinalIgnoreCase))
            {
                AssertCodeContentRegion(window);
            }
            else if (Path.GetExtension(files[index]).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                AssertArchiveContent(window, files[index]);
            }
        }

        window = NavigateToFileWithRetry(window, Key.Left, files[^2]);
        Assert.AreEqual(originalHandle, window.WindowHandle);
        Assert.AreEqual(resident.Id, window.ProcessId);
        Assert.IsFalse(resident.HasExited);
    }

    private void AssertCodeContentRegion(Session window)
    {
        // This is the shipped Peek WebView, not an installed COM-handler fallback.
        var browser = window.Find<Element>(By.AccessibilityId("PreviewBrowser"), 10_000);
        Assert.IsTrue(bool.TryParse(browser.GetProperty("IsOffscreen"), out var offscreen) && !offscreen);
        const int CueWidth = 420;
        const int CueHeight = 128;
        Assert.IsTrue(browser.Width >= CueWidth && browser.Height >= CueHeight, "The visible WebView must fit the unscaled code cue.");
        var assembly = typeof(PeekFilePreviewTests).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(name =>
            name.EndsWith($"PeekFilePreviewTests_TestSingleFilePreview_5_{EnvironmentConfig.Platform}.png", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource);
        using var expected = new Bitmap(stream!);

        // The existing golden's content starts below its title bar, not at a
        // work-area-dependent center. Keep syntax colors, text and line numbers;
        // exclude only the OS frame/title/association and unused white canvas.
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

    private static void AssertArchiveContent(Session window, string archivePath)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var entries = archive.Entries.Where(entry => !entry.FullName.EndsWith('/')).ToArray();
        Assert.AreEqual(4, entries.Length, "Keep the original ZIP fixture; this is not a new archive conformance suite.");
        var root = window.Find<Element>(By.Name("TestAssets"), 5_000);
        Assert.AreEqual("TreeItem", root.ControlType);
        Assert.AreEqual("TestAssets", root.Name);
        AssertVisible(root);
        foreach (var entry in entries)
        {
            var item = root.Find<Element>(By.Name(entry.Name));
            Assert.AreEqual("TreeItem", item.ControlType);
            Assert.AreEqual(entry.Name, item.Name);
            AssertVisible(item);
            var bytes = $"({entry.Length.ToString("N0", CultureInfo.CurrentCulture)} bytes)";
            AssertVisible(item.Find<TextBlock>(By.Name(bytes)));
        }

        AssertVisible(window.Find<TextBlock>(By.Name("1 directories")));
        AssertVisible(window.Find<TextBlock>(By.Name("4 files")));
        var compressed = new FileInfo(archivePath).Length.ToString("N0", CultureInfo.CurrentCulture);
        var extracted = entries.Sum(entry => entry.Length).ToString("N0", CultureInfo.CurrentCulture);
        var summary = window.FindAll<TextBlock>(By.Name($"({compressed} bytes)")).Single(text =>
            text.Name.Contains($"({extracted} bytes)", StringComparison.Ordinal));
        AssertVisible(summary);
    }

    private static void AssertVisible(Element element)
    {
        Assert.IsTrue(
            bool.TryParse(element.GetProperty("IsOffscreen"), out var offscreen) && !offscreen &&
            element.Width > 0 && element.Height > 0,
            $"Expected a visibly realized content element: '{element.Name}'.");
    }
}

#endif
