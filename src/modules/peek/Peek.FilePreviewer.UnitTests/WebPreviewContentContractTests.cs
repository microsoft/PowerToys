// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using ManagedCommon;
using Microsoft.UI.Dispatching;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.Common.Constants;
using Peek.Common.Extensions;
using Peek.Common.Models;
using Peek.FilePreviewer.Models;
using Peek.FilePreviewer.Previewers;
using CommonMonacoHelper = Microsoft.PowerToys.FilePreviewCommon.MonacoHelper;

namespace Peek.FilePreviewer.UnitTests
{
    [TestClass]
    public class WebPreviewContentContractTests
    {
        private const string CppSource = "#include <string>\r\n// café 中文 🦉\r\nconst auto text = \"</script><h1>&'\\\\\";\r\n";
        private const string MarkdownSource = "---\nprivateMetadata: hidden-frontmatter-marker\n---\n# Peek heading\n\n## 中文标题\n\n**Strong marker**\n\n- First item\n- Second item\n\nsoft first\nsoft second\n\n`<tag>&`\n\n```cpp\n#include <string>\nint main() {}\n```";
        private static readonly string[] ExpectedListItems = ["First item", "Second item"];
        private static readonly PreviewState[] ExpectedPreparedStates = [PreviewState.Loading];

        private string fixtureDirectory;

        [TestInitialize]
        public void Initialize()
        {
            fixtureDirectory = Path.Combine(AppContext.BaseDirectory, "ContentContractFixtures", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fixtureDirectory);
        }

        [TestCleanup]
        public void Cleanup()
        {
            Directory.Delete(fixtureDirectory, recursive: true);
        }

        [TestMethod]
        [DataRow(AppTheme.Dark, true, 19, "vs-dark", "on")]
        [DataRow(AppTheme.Light, false, 12, "vs", "off")]
        public void CppPreview_PassesPeekOptionsToShippedEditorBootstrap(AppTheme theme, bool enabled, int fontSize, string expectedTheme, string expectedWrap)
        {
            string path = MonacoHelper.PreviewTempFile(
                "int main() { return 0; }",
                ".cpp",
                fixtureDirectory,
                tryFormat: true,
                wrapText: enabled,
                stickyScroll: enabled,
                fontSize,
                minimap: enabled,
                () => theme);

            using JsonDocument bootstrap = ExecuteShippedBootstrap(path);
            JsonElement root = bootstrap.RootElement;
            JsonElement options = root.GetProperty("options");

            Assert.AreEqual("cpp", options.GetProperty("language").GetString());
            Assert.AreEqual("int main() { return 0; }", options.GetProperty("value").GetString());
            Assert.IsTrue(options.GetProperty("readOnly").GetBoolean());
            Assert.IsFalse(options.GetProperty("contextmenu").GetBoolean());
            Assert.AreEqual(3, options.GetProperty("lineNumbersMinChars").GetInt32());
            Assert.IsFalse(
                options.TryGetProperty("lineNumbers", out JsonElement lineNumbers) && lineNumbers.ValueEquals("off"),
                "Peek must not disable the editor's default line numbers; their actual rendering belongs to Monaco.");
            Assert.AreEqual(expectedWrap, options.GetProperty("wordWrap").GetString());
            Assert.AreEqual(enabled, options.GetProperty("stickyScroll").GetProperty("enabled").GetBoolean());
            Assert.AreEqual(enabled, options.GetProperty("minimap").GetProperty("enabled").GetBoolean());
            Assert.AreEqual(fontSize, options.GetProperty("fontSize").GetInt32());
            Assert.AreEqual("theme", options.GetProperty("theme").GetString());
            Assert.AreEqual(expectedTheme, root.GetProperty("baseTheme").GetString());
            Assert.AreEqual("container", root.GetProperty("container").GetString());
        }

        [TestMethod]
        public void CppPreview_PreservesUtf8AndMarkupAsEditorData()
        {
            string path = MonacoHelper.PreviewTempFile(
                CppSource,
                ".cpp",
                fixtureDirectory,
                tryFormat: false,
                wrapText: false,
                stickyScroll: false,
                fontSize: 14,
                minimap: false,
                () => AppTheme.Light);

            string html = File.ReadAllText(path);
            Assert.IsFalse(html.Contains(CppSource, StringComparison.Ordinal), "Source must not be interpolated as executable HTML.");
            StringAssert.Contains(html, Convert.ToBase64String(Encoding.UTF8.GetBytes(CppSource)));

            using JsonDocument bootstrap = ExecuteShippedBootstrap(path);
            Assert.AreEqual(CppSource, bootstrap.RootElement.GetProperty("options").GetProperty("value").GetString());
        }

        [TestMethod]
        public void MarkdownPreview_UsesConfiguredPipelineAndWritesSemanticHtml()
        {
            string path = MarkdownHelper.PreviewTempFile(
                MarkdownSource,
                Path.Combine(fixtureDirectory, "sample.md"),
                fixtureDirectory,
                () => AppTheme.Light);

            AssertPreparedMarkdown(File.ReadAllText(path));
        }

        [TestMethod]
        [DataRow(".pdf")]
        [DataRow(".html")]
        [DataRow(".htm")]
        [DoNotParallelize]
        public async Task DirectDocument_PublishesOriginalEncodedFileUriAndStandardMode(string extension)
        {
            // Peek forwards these documents; parsing PDF or laying out HTML belongs to WebView.
            byte[] content = Encoding.UTF8.GetBytes(extension == ".pdf"
                ? "%PDF-1.7\n% opaque Peek URI-contract fixture\n"
                : "<!doctype html><h1>Owned direct document</h1><p>中文 &amp; text</p>");
            string sourcePath = Path.Combine(fixtureDirectory, "direct 中文 # % document" + extension);
            File.WriteAllBytes(sourcePath, content);
            string originalUserProfile = Environment.GetEnvironmentVariable("USERPROFILE");
            DispatcherQueueController controller = DispatcherQueueController.CreateOnDedicatedThread();
            WebBrowserPreviewer previewer = null;
            try
            {
                Environment.SetEnvironmentVariable("USERPROFILE", fixtureDirectory);
                string generatedDirectory = TempFolderPath.Path;
                Directory.CreateDirectory(generatedDirectory);
                await controller.DispatcherQueue.RunOnUiThread(() =>
                {
                    previewer = new WebBrowserPreviewer(new FileItem(sourcePath, Path.GetFileName(sourcePath)), new TestPreviewSettings())
                    {
                        Preview = new Uri("https://invalid.example/previous-document"),
                        IsDevFilePreview = true,
                        CustomContextMenu = true,
                    };
                }).WaitAsync(TimeSpan.FromSeconds(15));

                using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await previewer.LoadPreviewAsync(cancellation.Token);
                Assert.AreEqual(PreviewState.Loading, previewer.State, "Preparation must not claim DOMContentLoaded.");
                Assert.IsTrue(previewer.IsPreviewLoaded);
                Assert.IsNotNull(previewer.Preview);
                Assert.IsTrue(previewer.Preview.IsFile);
                Assert.AreEqual(sourcePath, previewer.Preview.LocalPath, "Direct documents must not become generated HTML or another document.");
                StringAssert.Contains(previewer.Preview.AbsoluteUri, "%23");
                StringAssert.Contains(previewer.Preview.AbsoluteUri, "%25");
                Assert.IsFalse(previewer.IsDevFilePreview, "PDF/HTML must not inherit the source-code mode.");
                Assert.IsFalse(previewer.CustomContextMenu, "PDF/HTML must retain standard browser handling.");
                CollectionAssert.AreEqual(content, File.ReadAllBytes(sourcePath), "Peek must not rewrite direct document bytes.");
                Assert.IsFalse(Directory.EnumerateFileSystemEntries(generatedDirectory).Any(), "Direct documents need no generated HTML or Monaco assets.");
            }
            finally
            {
                try
                {
                    previewer?.Dispose();
                    await controller.ShutdownQueueAsync();
                }
                finally
                {
                    Environment.SetEnvironmentVariable("USERPROFILE", originalUserProfile);
                }
            }
        }

        [TestMethod]
        [DataRow(".cpp", true)]
        [DataRow(".md", false)]
        [DoNotParallelize]
        public async Task BrowserLoad_PublishesGeneratedContentAndModeWithoutClaimingDomLoaded(string extension, bool expectedDevMode)
        {
            string source = expectedDevMode ? CppSource : MarkdownSource;
            string sourcePath = Path.Combine(fixtureDirectory, "sample" + extension);
            File.WriteAllText(sourcePath, source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string originalUserProfile = Environment.GetEnvironmentVariable("USERPROFILE");
            DispatcherQueueController controller = DispatcherQueueController.CreateOnDedicatedThread();
            WebBrowserPreviewer previewer = null;
            try
            {
                // The product's temp directory and Dispose cleanup are profile-wide. Redirect only
                // this nonparallel test process to owned files, never the interactive user's profile.
                Environment.SetEnvironmentVariable("USERPROFILE", fixtureDirectory);
                string generatedDirectory = TempFolderPath.Path;
                Assert.AreEqual(Path.Combine(fixtureDirectory, "AppData", "LocalLow", "Microsoft", "PowerToys", "Peek-Temp"), generatedDirectory);
                Directory.CreateDirectory(generatedDirectory);
                await controller.DispatcherQueue.RunOnUiThread(() =>
                {
                    previewer = new WebBrowserPreviewer(new FileItem(sourcePath, Path.GetFileName(sourcePath)), new TestPreviewSettings());
                }).WaitAsync(TimeSpan.FromSeconds(15));

                Assert.AreEqual(PreviewState.Uninitialized, previewer.State);
                Assert.IsNull(previewer.Preview);
                Assert.IsFalse(previewer.IsPreviewLoaded);
                var states = new List<PreviewState>();
                previewer.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(WebBrowserPreviewer.State))
                    {
                        states.Add(previewer.State);
                    }
                };

                using var loadCancellation = new CancellationTokenSource();
                Task loadTask = previewer.LoadPreviewAsync(loadCancellation.Token);
                try
                {
                    await loadTask.WaitAsync(TimeSpan.FromSeconds(15));
                }
                catch (TimeoutException)
                {
                    // Cancellation can stop the read, but not an HTML write already in progress.
                    // Drain the load before disposing the previewer or restoring USERPROFILE.
                    try
                    {
                        await loadCancellation.CancelAsync();
                    }
                    finally
                    {
                        await loadTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    }

                    throw;
                }

                CollectionAssert.AreEqual(ExpectedPreparedStates, states);
                Assert.AreEqual(PreviewState.Loading, previewer.State, "Only the real DOMContentLoaded callback marks this browser preview Loaded.");
                Assert.IsTrue(previewer.IsPreviewLoaded, "This property reports a prepared URI, not rendered browser content.");
                Assert.IsNotNull(previewer.Preview);
                Assert.IsTrue(previewer.Preview.IsFile);
                Assert.AreEqual(generatedDirectory, Path.GetDirectoryName(previewer.Preview.LocalPath));
                Assert.AreEqual(".html", Path.GetExtension(previewer.Preview.LocalPath));
                Assert.AreNotEqual(sourcePath, previewer.Preview.LocalPath);
                Assert.AreEqual(expectedDevMode, previewer.IsDevFilePreview);
                Assert.AreEqual(expectedDevMode, previewer.CustomContextMenu);
                Console.WriteLine("Owned product temp folder: " + generatedDirectory);
                if (expectedDevMode)
                {
                    using JsonDocument bootstrap = ExecuteShippedBootstrap(previewer.Preview.LocalPath);
                    JsonElement options = bootstrap.RootElement.GetProperty("options");
                    Assert.AreEqual("cpp", options.GetProperty("language").GetString());
                    Assert.AreEqual(source, options.GetProperty("value").GetString());
                    Assert.AreEqual("on", options.GetProperty("wordWrap").GetString());
                    Assert.AreEqual(17, options.GetProperty("fontSize").GetInt32());
                    Assert.IsTrue(options.GetProperty("stickyScroll").GetProperty("enabled").GetBoolean());
                    Assert.IsTrue(options.GetProperty("minimap").GetProperty("enabled").GetBoolean());
                }
                else
                {
                    AssertPreparedMarkdown(File.ReadAllText(previewer.Preview.LocalPath));
                }
            }
            finally
            {
                try
                {
                    previewer?.Dispose();
                    await controller.ShutdownQueueAsync();
                }
                finally
                {
                    Environment.SetEnvironmentVariable("USERPROFILE", originalUserProfile);
                }
            }

            Assert.AreEqual(originalUserProfile, Environment.GetEnvironmentVariable("USERPROFILE"));
            Assert.AreEqual(Path.Combine(originalUserProfile, "AppData", "LocalLow", "Microsoft", "PowerToys", "Peek-Temp"), TempFolderPath.Path);
            Console.WriteLine("Process USERPROFILE and dynamic product temp getter restored.");
        }

        private static void AssertPreparedMarkdown(string html)
        {
            int containerStart = html.IndexOf("<div class=\"container\">", StringComparison.Ordinal);
            int containerEnd = html.LastIndexOf("</div>", StringComparison.Ordinal);
            Assert.IsTrue(containerStart >= 0 && containerEnd > containerStart, "Peek must write the rendered document inside the shipped styled container.");
            XElement container = XElement.Parse(html.Substring(containerStart, containerEnd + "</div>".Length - containerStart));

            Assert.AreEqual("Peek heading", container.Elements("h1").Single().Value);
            Assert.AreEqual("中文标题", container.Elements("h2").Single().Value);
            Assert.AreEqual("Strong marker", container.Descendants("strong").Single().Value);
            CollectionAssert.AreEqual(
                ExpectedListItems,
                container.Elements("ul").Single().Elements("li").Select(item => item.Value).ToArray());
            XElement softParagraph = container.Elements("p").Single(paragraph => paragraph.Value.Contains("soft first", StringComparison.Ordinal));
            Assert.AreEqual(1, softParagraph.Elements("br").Count(), "The shipped pipeline opts into soft-line-break conversion.");
            Assert.AreEqual("<tag>&", container.Elements("p").SelectMany(paragraph => paragraph.Elements("code")).Single().Value);
            XElement fencedCode = container.Elements("pre").Single().Elements("code").Single();
            Assert.AreEqual("language-cpp", fencedCode.Attribute("class").Value);
            Assert.AreEqual("#include <string>\nint main() {}\n", fencedCode.Value);
            Assert.IsFalse(container.Descendants("tag").Any(), "Inline source markup must remain text in the prepared document.");
            Assert.IsFalse(container.Value.Contains("hidden-frontmatter-marker", StringComparison.Ordinal), "The shipped pipeline removes YAML front matter.");
            Assert.IsFalse(container.Value.Contains("**", StringComparison.Ordinal));
            StringAssert.Contains(html, "body h1,body h2");
            StringAssert.Contains(html, "strong{font-weight:600}");
        }

        private static JsonDocument ExecuteShippedBootstrap(string htmlPath)
        {
            string html = File.ReadAllText(htmlPath);
            Assert.IsFalse(html.Contains("[[PT_", StringComparison.Ordinal), "Every Peek template placeholder must be resolved.");
            StringAssert.Contains(html, "<div id=\"container\"></div>");
            string assetBase = "http://" + CommonMonacoHelper.VirtualHostName + "/";
            StringAssert.Contains(html, "href=\"" + assetBase + "monaco.css\"");
            foreach (string asset in new[] { "index.html", "monaco_languages.json", "monaco.js", "monaco.css" })
            {
                string path = Path.Combine(CommonMonacoHelper.MonacoDirectory, asset);
                Assert.IsTrue(File.Exists(path) && new FileInfo(path).Length > 0, "Missing shipped asset: " + path);
            }

            // Execute the actual generated classic/module scripts. Only the DOM/editor boundary is
            // substituted: this observes Peek's arguments, not Monaco tokenization or browser layout.
            const string harness = """
                const vm = require('node:vm');
                const fs = require('node:fs');
                const input = JSON.parse(fs.readFileSync(0, 'utf8'));
                const result = {};
                const editor = { addAction() {}, layout() {}, updateOptions() {}, focus() {} };
                const context = vm.createContext({
                    atob: value => Buffer.from(value, 'base64').toString('binary'),
                    document: { getElementById: id => ({ id }) },
                    window: {}
                });
                const scripts = [...input.html.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script\s*>/gi)];
                if (scripts.length !== 2) throw new Error('Expected shipped classic and module bootstrap scripts');
                if (/\btype\s*=/.test(scripts[0][1]) || !/\btype\s*=\s*["']module["']/i.test(scripts[1][1])) {
                    throw new Error('Expected a classic script followed by an ES module');
                }
                vm.runInContext(scripts[0][2], context);
                const dependency = new vm.SyntheticModule(['monaco', 'definePowerToysTheme'], function() {
                    this.setExport('monaco', {
                        editor: { create(container, options) {
                            result.container = container.id;
                            result.options = options;
                            return editor;
                        }}
                    });
                    this.setExport('definePowerToysTheme', theme => { result.baseTheme = theme; });
                }, { context });
                const bootstrapModule = new vm.SourceTextModule(scripts[1][2], { context });
                (async () => {
                    await bootstrapModule.link(specifier => {
                        if (specifier !== input.assetBase + 'monaco.js') throw new Error('Unexpected asset import: ' + specifier);
                        return dependency;
                    });
                    await bootstrapModule.evaluate();
                    if (!result.options) throw new Error('Editor was not created');
                    process.stdout.write(JSON.stringify(result));
                })().catch(error => { console.error(error); process.exitCode = 1; });
                """;
            var startInfo = new ProcessStartInfo("node")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                StandardOutputEncoding = Encoding.UTF8,
            };
            startInfo.ArgumentList.Add("--experimental-vm-modules");
            startInfo.ArgumentList.Add("--input-type=commonjs");
            startInfo.ArgumentList.Add("-e");
            startInfo.ArgumentList.Add(harness);

            using Process process = Process.Start(startInfo);
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(JsonSerializer.Serialize(new { html, assetBase }));
            process.StandardInput.Close();
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail("Shipped editor bootstrap did not finish in 30 seconds.");
            }

            Assert.AreEqual(0, process.ExitCode, error.GetAwaiter().GetResult());
            return JsonDocument.Parse(output.GetAwaiter().GetResult());
        }

        private sealed class TestPreviewSettings : IPreviewSettings
        {
            public bool SourceCodeWrapText => true;

            public bool SourceCodeTryFormat => false;

            public int SourceCodeFontSize => 17;

            public bool SourceCodeStickyScroll => true;

            public bool SourceCodeMinimap => true;

            public long SourceCodeMaxFileSizeBytes => 4096;
        }
    }
}
