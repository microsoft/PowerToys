// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.PowerToys.Settings.UI;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Settings.UI.UnitTests
{
    [TestClass]
    public class ScoobeReleaseTests
    {
        [TestMethod]
        public void CreateReleaseGroupsHidesPrereleasesByDefault()
        {
            var groups = ScoobeWindow.CreateReleaseGroups(CreateReleases(), false);

            Assert.AreEqual(2, groups.Count);
            Assert.IsTrue(groups.SelectMany(group => group).All(release => !release.IsPrerelease));
        }

        [TestMethod]
        public void CreateReleaseGroupsSeparatesPrereleasesWhenEnabled()
        {
            var groups = ScoobeWindow.CreateReleaseGroups(CreateReleases(), true);

            Assert.AreEqual(3, groups.Count);
            Assert.IsTrue(groups[0].All(release => release.IsPrerelease));
            Assert.IsTrue(groups.Skip(1).SelectMany(group => group).All(release => !release.IsPrerelease));
        }

        [TestMethod]
        public void UpdatingSettingsReadsPrereleaseState()
        {
            var settings = JsonSerializer.Deserialize<UpdatingSettings>("""{"state":2,"isPrerelease":true}""");

            Assert.IsNotNull(settings);
            Assert.IsTrue(settings.IsPrerelease);
        }

        [TestMethod]
        public async Task RetryWithBackoffRetriesTransientFailuresWithExponentialDelay()
        {
            int calls = 0;
            var delays = new List<TimeSpan>();

            var result = await ScoobeWindow.RetryWithBackoffAsync(
                () =>
                {
                    calls++;
                    return calls < ScoobeWindow.MaxReleaseFetchAttempts
                        ? throw new HttpRequestException("network down")
                        : Task.FromResult("ok");
                },
                delay =>
                {
                    delays.Add(delay);
                    return Task.CompletedTask;
                });

            Assert.AreEqual("ok", result);
            Assert.AreEqual(ScoobeWindow.MaxReleaseFetchAttempts, calls);
            CollectionAssert.AreEqual(
                new[] { ScoobeWindow.InitialReleaseFetchRetryDelay, ScoobeWindow.InitialReleaseFetchRetryDelay * 2 },
                delays);
        }

        [TestMethod]
        public async Task RetryWithBackoffGivesUpAfterMaxAttempts()
        {
            int calls = 0;

            await Assert.ThrowsExactlyAsync<HttpRequestException>(() => ScoobeWindow.RetryWithBackoffAsync<string>(
                () =>
                {
                    calls++;
                    throw new HttpRequestException("server error", null, HttpStatusCode.ServiceUnavailable);
                },
                _ => Task.CompletedTask));

            Assert.AreEqual(ScoobeWindow.MaxReleaseFetchAttempts, calls);
        }

        [TestMethod]
        public async Task RetryWithBackoffDoesNotRetryRateLimit()
        {
            int calls = 0;

            await Assert.ThrowsExactlyAsync<HttpRequestException>(() => ScoobeWindow.RetryWithBackoffAsync<string>(
                () =>
                {
                    calls++;
                    throw new HttpRequestException("rate limited", null, HttpStatusCode.Forbidden);
                },
                _ => Task.CompletedTask));

            Assert.AreEqual(1, calls);
        }

        [TestMethod]
        public void IsTransientFetchFailureClassifiesErrors()
        {
            Assert.IsTrue(ScoobeWindow.IsTransientFetchFailure(new HttpRequestException("dns")));
            Assert.IsTrue(ScoobeWindow.IsTransientFetchFailure(new TaskCanceledException()));
            Assert.IsTrue(ScoobeWindow.IsTransientFetchFailure(new HttpRequestException(null, null, HttpStatusCode.BadGateway)));
            Assert.IsTrue(ScoobeWindow.IsTransientFetchFailure(new HttpRequestException(null, null, HttpStatusCode.TooManyRequests)));
            Assert.IsFalse(ScoobeWindow.IsTransientFetchFailure(new HttpRequestException(null, null, HttpStatusCode.Forbidden)));
            Assert.IsFalse(ScoobeWindow.IsTransientFetchFailure(new HttpRequestException(null, null, HttpStatusCode.NotFound)));
            Assert.IsFalse(ScoobeWindow.IsTransientFetchFailure(new JsonException()));
        }

        [TestMethod]
        [DataRow("[!NOTE]", ReleaseNotesMarkdownParser.AlertKind.Note)]
        [DataRow("[!TIP]", ReleaseNotesMarkdownParser.AlertKind.Tip)]
        [DataRow("[!IMPORTANT]", ReleaseNotesMarkdownParser.AlertKind.Important)]
        [DataRow("[!WARNING]", ReleaseNotesMarkdownParser.AlertKind.Warning)]
        [DataRow("[!CAUTION]", ReleaseNotesMarkdownParser.AlertKind.Caution)]
        [DataRow("[!important]", ReleaseNotesMarkdownParser.AlertKind.Important)]
        public void ParseRecognizesAllGfmAlertTypes(string marker, ReleaseNotesMarkdownParser.AlertKind expectedKind)
        {
            string markdown = $"## Highlights\r\n\r\n> {marker}\r\n> Alert body line.\r\n\r\n## Next section";

            var segments = ReleaseNotesMarkdownParser.Parse(markdown);

            Assert.AreEqual(3, segments.Count);
            Assert.IsFalse(segments[0].IsAlert);
            Assert.AreEqual("## Highlights", segments[0].Markdown);
            Assert.IsTrue(segments[1].IsAlert);
            Assert.AreEqual(expectedKind, segments[1].Alert);
            Assert.AreEqual("Alert body line.", segments[1].Markdown);
            Assert.IsFalse(segments[2].IsAlert);
            Assert.AreEqual("## Next section", segments[2].Markdown);
        }

        [TestMethod]
        public void ParseHandlesMultiParagraphAlertAndStripsQuotePrefix()
        {
            string markdown =
                "> [!IMPORTANT]\r\n" +
                "> **Microsoft Store users:** Update might not show up yet.\r\n" +
                ">\r\n" +
                "> **Mouse Without Borders:** Update all PCs.\r\n";

            var segments = ReleaseNotesMarkdownParser.Parse(markdown);

            Assert.AreEqual(1, segments.Count);
            Assert.IsTrue(segments[0].IsAlert);
            Assert.AreEqual(ReleaseNotesMarkdownParser.AlertKind.Important, segments[0].Alert);
            Assert.AreEqual(
                "**Microsoft Store users:** Update might not show up yet.\r\n\r\n**Mouse Without Borders:** Update all PCs.",
                segments[0].Markdown);
        }

        [TestMethod]
        public void ParseLeavesNonAlertsAndInlineAlertMarkersUntouched()
        {
            string markdown =
                "> Regular blockquote\r\n\r\n" +
                "> [!IMPORTANT] inline text on same line is not a GFM alert\r\n\r\n" +
                "> [!UNKNOWN]\r\n> Not a valid alert type\r\n\r\n" +
                "> First line of regular quote\r\n> [!NOTE]\r\n> Marker inside existing quote";

            var segments = ReleaseNotesMarkdownParser.Parse(markdown);

            Assert.AreEqual(1, segments.Count);
            Assert.IsFalse(segments[0].IsAlert);
            Assert.AreEqual(markdown, segments[0].Markdown);
        }

        [TestMethod]
        public void ParseIgnoresAlertMarkersInsideFencedCodeBlocks()
        {
            string markdown =
                "```markdown\r\n" +
                "> [!IMPORTANT]\r\n" +
                "> Example inside backtick fence\r\n" +
                "```\r\n\r\n" +
                "~~~\r\n" +
                "> [!WARNING]\r\n" +
                "> Example inside tilde fence\r\n" +
                "~~~";

            var segments = ReleaseNotesMarkdownParser.Parse(markdown);

            Assert.AreEqual(1, segments.Count);
            Assert.IsFalse(segments[0].IsAlert);
            Assert.AreEqual(markdown, segments[0].Markdown);
        }

        [TestMethod]
        public void ParseSupportsConsecutiveAlertsAndLazyContinuation()
        {
            string markdown =
                "> [!NOTE]\r\n" +
                "> First line\r\n" +
                "continued lazily\r\n\r\n" +
                "> [!CAUTION]\r\n" +
                "> Second alert\r\n" +
                "## Heading stops lazy continuation";

            var segments = ReleaseNotesMarkdownParser.Parse(markdown);

            Assert.AreEqual(3, segments.Count);
            Assert.AreEqual(ReleaseNotesMarkdownParser.AlertKind.Note, segments[0].Alert);
            Assert.AreEqual("First line\r\ncontinued lazily", segments[0].Markdown);
            Assert.AreEqual(ReleaseNotesMarkdownParser.AlertKind.Caution, segments[1].Alert);
            Assert.AreEqual("Second alert", segments[1].Markdown);
            Assert.IsFalse(segments[2].IsAlert);
            Assert.AreEqual("## Heading stops lazy continuation", segments[2].Markdown);
        }

        [TestMethod]
        public void ParsePreservesReferenceLinkDefinitionsAcrossSplitSegments()
        {
            string markdown =
                "See [current work][github-current-release-work1].\r\n\r\n" +
                "> [!TIP]\r\n" +
                "> Also check [current work][github-current-release-work1].\r\n\r\n" +
                "[github-current-release-work1]: https://github.com/microsoft/PowerToys/pulls";

            var segments = ReleaseNotesMarkdownParser.Parse(markdown);

            Assert.AreEqual(3, segments.Count);
            Assert.IsTrue(segments[0].Markdown.Contains("[github-current-release-work1]: https://github.com/microsoft/PowerToys/pulls", StringComparison.Ordinal));
            Assert.IsTrue(segments[1].IsAlert);
            Assert.IsTrue(segments[1].Markdown.Contains("[github-current-release-work1]: https://github.com/microsoft/PowerToys/pulls", StringComparison.Ordinal));
        }

        [TestMethod]
        public void ParseHandlesAlertWithEmptyBodyAndReturnsEmptyForWhitespace()
        {
            Assert.AreEqual(0, ReleaseNotesMarkdownParser.Parse(string.Empty).Count);
            Assert.AreEqual(0, ReleaseNotesMarkdownParser.Parse("   \r\n  ").Count);

            var segments = ReleaseNotesMarkdownParser.Parse("> [!NOTE]");
            Assert.AreEqual(1, segments.Count);
            Assert.IsTrue(segments[0].IsAlert);
            Assert.AreEqual(ReleaseNotesMarkdownParser.AlertKind.Note, segments[0].Alert);
            Assert.AreEqual(string.Empty, segments[0].Markdown);
        }

        private static IList<PowerToysReleaseInfo> CreateReleases()
        {
            return
            [
                new PowerToysReleaseInfo
                {
                    TagName = "v0.100.2607.27001-preview",
                    IsPrerelease = true,
                    PublishedDate = new DateTimeOffset(2026, 7, 27, 0, 0, 0, TimeSpan.Zero),
                },
                new PowerToysReleaseInfo
                {
                    TagName = "v0.100.2",
                    PublishedDate = new DateTimeOffset(2026, 6, 26, 0, 0, 0, TimeSpan.Zero),
                },
                new PowerToysReleaseInfo
                {
                    TagName = "v0.99.1",
                    PublishedDate = new DateTimeOffset(2026, 4, 15, 0, 0, 0, TimeSpan.Zero),
                },
            ];
        }
    }
}
