// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.Common.Models;
using Peek.FilePreviewer.Models;
using Peek.FilePreviewer.Previewers;
using Peek.FilePreviewer.Previewers.Archives;
using Peek.FilePreviewer.Previewers.MediaPreviewer;
using SqlitePreviewer = Peek.FilePreviewer.Previewers.SqlitePreviewer.SqlitePreviewer;

namespace Peek.FilePreviewer.UnitTests
{
    [TestClass]
    public class PreviewerFactoryTests
    {
        private string fixtureDirectory = null!;
        private PreviewerFactory factory = null!;

        [TestInitialize]
        public void Initialize()
        {
            fixtureDirectory = Path.Combine(Path.GetTempPath(), "PowerToys.Peek.FactoryTests", Guid.NewGuid().ToString());
            Directory.CreateDirectory(fixtureDirectory);
            factory = new PreviewerFactory(new TestPreviewSettings());
        }

        [TestCleanup]
        public void Cleanup()
        {
            Directory.Delete(fixtureDirectory, recursive: true);
        }

        [TestMethod]
        [DataRow(".png", typeof(ImagePreviewer))]
        [DataRow(".qoi", typeof(ImagePreviewer))]
        [DataRow(".mp4", typeof(VideoPreviewer))]
        [DataRow(".mp3", typeof(AudioPreviewer))]
        [DataRow(".zip", typeof(ArchivePreviewer))]
        public void Create_SpecializedFile_TakesPriorityOverTextFallback(string extension, Type expectedType)
        {
            // These deliberately text-shaped fixtures are candidates for the last-resort browser
            // route as well. Routing must choose the specialized previewer without sniffing bytes.
            var item = WriteFixture("sample" + extension, Encoding.UTF8.GetBytes("owned fixture"));
            Assert.IsTrue(WebBrowserPreviewer.IsFallbackCandidate(item));

            var previewer = factory.Create(item);

            Assert.AreEqual(expectedType, previewer.GetType());
        }

        [TestMethod]
        [DataRow(".md")]
        [DataRow(".svg")]
        [DataRow(".html")]
        [DataRow(".htm")]
        [DataRow(".pdf")]
        [DataRow(".cs")]
        public void Create_KnownBrowserExtension_SelectsBrowser(string extension)
        {
            var item = WriteFixture("sample" + extension, Encoding.UTF8.GetBytes("owned fixture"));
            Assert.IsTrue(WebBrowserPreviewer.IsItemSupported(item));

            var previewer = factory.Create(item);

            Assert.IsInstanceOfType<WebBrowserPreviewer>(previewer);
        }

        [TestMethod]
        [DataRow(".db")]
        [DataRow(".sqlite")]
        [DataRow(".sqlite3")]
        public void Create_SqliteHeader_TakesPriorityOverTextFallback(string extension)
        {
            var item = WriteFixture("sample" + extension, Encoding.ASCII.GetBytes("SQLite format 3\0"));
            Assert.IsTrue(SqlitePreviewer.IsItemSupported(item));
            Assert.IsTrue(WebBrowserPreviewer.IsFallbackCandidate(item));

            var previewer = factory.Create(item);

            Assert.IsInstanceOfType<SqlitePreviewer>(previewer);
        }

        [TestMethod]
        [DataRow(".db")]
        [DataRow(".sqlite")]
        [DataRow(".sqlite3")]
        public void Create_InvalidSqliteHeader_DoesNotSelectSqlite(string extension)
        {
            var item = WriteFixture("sample" + extension, Encoding.ASCII.GetBytes("not a database"));

            var previewer = factory.Create(item);

            // A shell handler is allowed to claim these extensions on other machines.
            Assert.IsNotInstanceOfType<SqlitePreviewer>(previewer);
        }

        [TestMethod]
        [DataRow("text")]
        [DataRow("empty")]
        [DataRow("extensionless")]
        public void Create_UnrecognizedFile_SelectsDeferredBrowserFallback(string fixture)
        {
            string name = fixture == "extensionless" ? "sample" : "sample." + Guid.NewGuid().ToString("N");
            byte[] content = fixture == "empty" ? Array.Empty<byte>() : Encoding.UTF8.GetBytes("owned text");
            var item = WriteFixture(name, content);

            var previewer = factory.Create(item);

            Assert.IsInstanceOfType<WebBrowserPreviewer>(previewer);
            Assert.AreEqual(PreviewState.Uninitialized, previewer.State);
        }

        [TestMethod]
        public void Create_OrdinaryFolder_UsesUnsupportedPreviewerRatherThanTextFallback()
        {
            var item = new FolderItem(fixtureDirectory, "owned folder", fixtureDirectory);
            var unsupported = new UnsupportedPreviewerStub();
            IFileSystemItem receivedItem = null;
            factory = new PreviewerFactory(new TestPreviewSettings(), file =>
            {
                receivedItem = file;
                return unsupported;
            });

            var previewer = factory.Create(item);

            Assert.AreSame(unsupported, previewer);
            Assert.AreSame(item, receivedItem);
        }

        [TestMethod]
        public void CreateDefaultPreviewer_EvenForKnownExtension_UsesUnsupportedPreviewer()
        {
            var item = WriteFixture("sample.md", Encoding.UTF8.GetBytes("# owned fixture"));
            var unsupported = new UnsupportedPreviewerStub();
            IFileSystemItem receivedItem = null;
            factory = new PreviewerFactory(new TestPreviewSettings(), file =>
            {
                receivedItem = file;
                return unsupported;
            });

            var previewer = factory.CreateDefaultPreviewer(item);

            Assert.AreSame(unsupported, previewer);
            Assert.AreSame(item, receivedItem);
        }

        [TestMethod]
        [DataRow("binary")]
        [DataRow("oversized")]
        [DataRow("missing")]
        public async Task Create_UnrecognizedFile_ContentFailureSignalsError(string fixture)
        {
            // A unique extension avoids relying on the machine's installed shell handlers.
            byte[] content = fixture == "oversized" ? Encoding.UTF8.GetBytes(new string('a', 1025)) : new byte[] { 1, 0, 2, 3 };
            var item = WriteFixture("sample." + Guid.NewGuid().ToString("N"), content);
            if (fixture == "missing")
            {
                File.Delete(item.Path);
            }

            var previewer = factory.Create(item);
            Assert.IsInstanceOfType<WebBrowserPreviewer>(previewer);
            var states = new List<PreviewState>();
            previewer.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(IPreviewer.State))
                {
                    states.Add(previewer.State);
                }
            };

            await previewer.LoadPreviewAsync(CancellationToken.None);

            CollectionAssert.AreEqual(new[] { PreviewState.Loading, PreviewState.Error }, states);
            Assert.AreEqual(PreviewState.Error, previewer.State);
            Assert.IsFalse(((WebBrowserPreviewer)previewer).IsPreviewLoaded);
        }

        [TestMethod]
        public async Task Create_UnrecognizedFile_PreCancelledLoadDoesNotSignalFailure()
        {
            var item = WriteFixture("sample." + Guid.NewGuid().ToString("N"), new byte[] { 1, 0, 2, 3 });
            var previewer = factory.Create(item);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => previewer.LoadPreviewAsync(cancellation.Token));

            Assert.AreEqual(PreviewState.Uninitialized, previewer.State);
        }

        private FileItem WriteFixture(string name, byte[] bytes)
        {
            string path = Path.Combine(fixtureDirectory, name);
            File.WriteAllBytes(path, bytes);
            return new FileItem(path, name);
        }

        private sealed class TestPreviewSettings : IPreviewSettings
        {
            public bool SourceCodeWrapText => false;

            public bool SourceCodeTryFormat => false;

            public int SourceCodeFontSize => 14;

            public bool SourceCodeStickyScroll => false;

            public bool SourceCodeMinimap => false;

            public long SourceCodeMaxFileSizeBytes => 1024;
        }

        // Only the XAML-dependent informational preview constructor is replaced. The factory's
        // capability probes, ordering, default route and item forwarding all execute unchanged.
        private sealed class UnsupportedPreviewerStub : IPreviewer
        {
            public event PropertyChangedEventHandler PropertyChanged
            {
                add { }

                remove { }
            }

            public PreviewState State { get; set; }

            public Task<PreviewSize> GetPreviewSizeAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

            public Task LoadPreviewAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

            public Task CopyAsync() => throw new NotSupportedException();
        }
    }
}
