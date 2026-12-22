// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.Common.Helpers;
using Peek.Common.Models;

using ShellAttributes = Peek.Common.Helpers.ShellItemStreamHelper.ShellAttributes;
using SIGDN = Windows.Win32.UI.Shell.SIGDN;

namespace Peek.Common.UnitTests
{
    [TestClass]
    public class ShellItemStreamHelperTests
    {
        private string _testTempDir = string.Empty;

        [TestInitialize]
        public void TestInitialize()
        {
            _testTempDir = Path.Combine(
                Path.GetTempPath(),
                "PeekShellStreamTests_" + Path.GetFileNameWithoutExtension(Path.GetRandomFileName()));
            Directory.CreateDirectory(_testTempDir);
        }

        [TestCleanup]
        public void TestCleanup()
        {
            if (Directory.Exists(_testTempDir))
            {
                Directory.Delete(_testTempDir, recursive: true);
            }
        }

        [TestMethod]
        [DataRow("photo.png", "photo.png")]
        [DataRow("nested/folder/report.pdf", "report.pdf")]
        [DataRow("..\\..\\evil.txt", "evil.txt")]
        [DataRow("bad:name*?.txt", "bad_name__.txt")]
        [DataRow("CON.txt", "_CON.txt")]
        [DataRow("nul", "_nul")]
        [DataRow("   ", "item")]
        [DataRow(null, "item")]
        [DataRow("trailing...", "trailing")]
        public void SanitizeFileName_NormalizesAndProtectsAgainstTraversal(string? input, string expected)
        {
            string actual = ShellItemStreamHelper.SanitizeFileName(input);

            Assert.AreEqual(expected, actual);
        }

        [TestMethod]
        public void IsExtractableVirtualItem_FileInsideArchive_ReturnsTrue()
        {
            var entry = new FakeShellItem(
                ShellAttributes.Stream | ShellAttributes.CanCopy,
                normalDisplay: "pic.jpg");

            bool result = ShellItemStreamHelper.IsExtractableVirtualItem(entry);

            Assert.IsTrue(result);
        }

        [TestMethod]
        public void IsExtractableVirtualItem_FileOnPortableDevice_ReturnsTrue()
        {
            var deviceFolder = new FakeShellItem(
                ShellAttributes.Folder | ShellAttributes.CanCopy,
                normalDisplay: "Camera");
            var photo = new FakeShellItem(
                ShellAttributes.Stream | ShellAttributes.CanCopy,
                parent: deviceFolder,
                normalDisplay: "IMG_0001.jpg");

            bool result = ShellItemStreamHelper.IsExtractableVirtualItem(photo);

            Assert.IsTrue(result);
        }

        [TestMethod]
        public void IsExtractableVirtualItem_NormalFileSystemFile_ReturnsFalse()
        {
            var file = new FakeShellItem(
                ShellAttributes.FileSystem | ShellAttributes.Stream | ShellAttributes.CanCopy,
                fileSystemPath: "C:\\folder\\notes.txt");

            bool result = ShellItemStreamHelper.IsExtractableVirtualItem(file);

            Assert.IsFalse(result);
        }

        [TestMethod]
        public void IsExtractableVirtualItem_ArchiveFileOnDisk_ReturnsFalse()
        {
            var archive = new FakeShellItem(
                ShellAttributes.FileSystem | ShellAttributes.Folder | ShellAttributes.Browsable | ShellAttributes.Stream | ShellAttributes.CanCopy,
                fileSystemPath: "C:\\archives\\docs.zip");

            bool result = ShellItemStreamHelper.IsExtractableVirtualItem(archive);

            Assert.IsFalse(result);
        }

        [TestMethod]
        public void IsExtractableVirtualItem_VirtualFolder_ReturnsFalse()
        {
            var virtualFolder = new FakeShellItem(
                ShellAttributes.Folder | ShellAttributes.CanCopy,
                normalDisplay: "Camera");

            bool result = ShellItemStreamHelper.IsExtractableVirtualItem(virtualFolder);

            Assert.IsFalse(result);
        }

        [TestMethod]
        public void IsExtractableVirtualItem_VirtualFolderWithStream_ReturnsFalse()
        {
            var folderWithStream = new FakeShellItem(
                ShellAttributes.Folder | ShellAttributes.Stream | ShellAttributes.CanCopy,
                normalDisplay: "VirtualContainer");

            bool result = ShellItemStreamHelper.IsExtractableVirtualItem(folderWithStream);

            Assert.IsFalse(result);
        }

        [TestMethod]
        public void IsExtractableVirtualItem_NonStreamableSpecialShellItem_ReturnsFalse()
        {
            var controlPanelItem = new FakeShellItem(
                ShellAttributes.None,
                normalDisplay: "Taskbar and Navigation");

            bool result = ShellItemStreamHelper.IsExtractableVirtualItem(controlPanelItem);

            Assert.IsFalse(result);
        }

        [TestMethod]
        public void CopyFromComStream_CopiesAllBytes()
        {
            byte[] payload = Encoding.UTF8.GetBytes("Hello from inside a compressed archive!");
            string dest = Path.Combine(_testTempDir, "hello.txt");
            var stream = new InMemoryComStream(payload);

            ShellItemStreamHelper.CopyFromComStream(stream, dest, maxBytes: 1024, CancellationToken.None);

            CollectionAssert.AreEqual(payload, File.ReadAllBytes(dest));
        }

        [TestMethod]
        public void CopyFromComStream_ExceedsStatSizeLimit_ThrowsBeforeWriting()
        {
            byte[] payload = new byte[2048];
            string dest = Path.Combine(_testTempDir, "too-big.bin");
            var stream = new InMemoryComStream(payload);

            Assert.ThrowsExactly<InvalidOperationException>(() =>
                ShellItemStreamHelper.CopyFromComStream(stream, dest, maxBytes: 1024, CancellationToken.None));
            Assert.IsFalse(File.Exists(dest));
        }

        [TestMethod]
        public void CopyFromComStream_StatUnsupportedAndStreamExceedsLimit_ThrowsDuringCopy()
        {
            byte[] payload = new byte[2048];
            string dest = Path.Combine(_testTempDir, "too-big-nostat.bin");
            var stream = new InMemoryComStream(payload, throwOnStat: true, maxChunkSize: 512);

            Assert.ThrowsExactly<InvalidOperationException>(() =>
                ShellItemStreamHelper.CopyFromComStream(stream, dest, maxBytes: 1024, CancellationToken.None));
        }

        [TestMethod]
        public void CopyFromComStream_CancelledMidCopy_ThrowsOperationCanceled()
        {
            byte[] payload = new byte[4096];
            string dest = Path.Combine(_testTempDir, "cancelled.bin");
            using var cts = new CancellationTokenSource();
            var stream = new InMemoryComStream(payload, maxChunkSize: 512, onRead: () => cts.Cancel());

            Assert.ThrowsExactly<OperationCanceledException>(() =>
                ShellItemStreamHelper.CopyFromComStream(stream, dest, maxBytes: 10000, cts.Token));
        }

        [TestMethod]
        public void DeleteTempDirectory_AndTryDeleteTempItemDirectory_RemoveExpectedDirectories()
        {
            string baseDir = Path.Combine(_testTempDir, "PeekTemp");
            string itemDir = Path.Combine(baseDir, "abc123");
            Directory.CreateDirectory(itemDir);
            string extractedFile = Path.Combine(itemDir, "sample.txt");
            File.WriteAllText(extractedFile, "content");

            // Should ignore paths outside baseDir.
            string outsideFile = Path.Combine(_testTempDir, "keep.txt");
            File.WriteAllText(outsideFile, "keep");
            ShellItemStreamHelper.TryDeleteTempItemDirectory(outsideFile, baseDir);
            Assert.IsTrue(File.Exists(outsideFile));

            // Should remove only the item's unique folder.
            ShellItemStreamHelper.TryDeleteTempItemDirectory(extractedFile, baseDir);
            Assert.IsFalse(Directory.Exists(itemDir));
            Assert.IsTrue(Directory.Exists(baseDir));

            // Should remove baseDir cleanly.
            ShellItemStreamHelper.DeleteTempDirectory(baseDir);
            Assert.IsFalse(Directory.Exists(baseDir));
        }

        [TestMethod]
        public async Task RealZipShellItem_DetectsCompressedEntryAndExtractsViaBhidStream()
        {
            string zipPath = Path.Combine(_testTempDir, "sample.zip");
            string expectedContent = "Hello from real Windows Shell zipfldr!";

            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("nested/hello.txt");
                using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                writer.Write(expectedContent);
            }

            string entryParsingPath = Path.Combine(zipPath, "nested", "hello.txt");
            string tempOutBase = Path.Combine(_testTempDir, "PeekTemp");

            bool zipDetected = false;
            bool entryDetected = false;
            string? extractedPath = null;

            ThreadHelper.RunOnSTAThread(() =>
            {
                IShellItem? zipShellItem = null;
                IShellItem? entryShellItem = null;

                try
                {
                    zipShellItem = CreateShellItem(zipPath);
                    entryShellItem = CreateShellItem(entryParsingPath);

                    zipDetected = ShellItemStreamHelper.IsExtractableVirtualItem(zipShellItem);
                    entryDetected = ShellItemStreamHelper.IsExtractableVirtualItem(entryShellItem);
                    extractedPath = ShellItemStreamHelper.ExtractToTempFileCore(
                        entryShellItem,
                        CancellationToken.None,
                        tempBaseDirectory: tempOutBase);
                }
                finally
                {
                    if (entryShellItem != null && Marshal.IsComObject(entryShellItem))
                    {
                        Marshal.ReleaseComObject(entryShellItem);
                    }

                    if (zipShellItem != null && Marshal.IsComObject(zipShellItem))
                    {
                        Marshal.ReleaseComObject(zipShellItem);
                    }
                }
            });

            // Verify the archive file itself is NOT treated as an entry inside a zip,
            // while the nested file inside the zip IS detected and extracted.
            Assert.IsFalse(zipDetected);
            Assert.IsTrue(entryDetected);
            Assert.IsNotNull(extractedPath);
            Assert.IsTrue(File.Exists(extractedPath));
            Assert.AreEqual("hello.txt", Path.GetFileName(extractedPath));
            Assert.AreEqual(expectedContent, File.ReadAllText(extractedPath, Encoding.UTF8));

            // Also verify async background extraction from an MTA threadpool thread.
            IShellItem mtaEntryItem = CreateShellItem(entryParsingPath);
            try
            {
                string? asyncExtractedPath = await ShellItemStreamHelper.ExtractToTempFileAsync(
                    mtaEntryItem,
                    CancellationToken.None,
                    tempBaseDirectory: tempOutBase);

                Assert.IsNotNull(asyncExtractedPath);
                Assert.IsTrue(File.Exists(asyncExtractedPath));
                Assert.AreEqual(expectedContent, File.ReadAllText(asyncExtractedPath, Encoding.UTF8));
            }
            finally
            {
                if (Marshal.IsComObject(mtaEntryItem))
                {
                    Marshal.ReleaseComObject(mtaEntryItem);
                }
            }
        }

        [TestMethod]
        public async Task RealTarGzArchive_DetectsAndExtractsViaFileOperationFallback()
        {
            string tarGzPath = Path.Combine(_testTempDir, "sample.tar.gz");
            const string expectedContent = "Hello from inside a real tar.gz archive!";

            using (FileStream fs = File.Create(tarGzPath))
            using (GZipStream gz = new(fs, CompressionMode.Compress))
            using (TarWriter writer = new(gz, TarEntryFormat.Pax))
            {
                byte[] contentBytes = Encoding.UTF8.GetBytes(expectedContent);
                PaxTarEntry entry = new(TarEntryType.RegularFile, "nested/hello.txt")
                {
                    DataStream = new MemoryStream(contentBytes),
                };
                writer.WriteEntry(entry);
            }

            string entryParsingPath = Path.Combine(tarGzPath, "nested", "hello.txt");
            string tempOutBase = Path.Combine(_testTempDir, "PeekTemp");

            IShellItem? entryItem = null;
            try
            {
                entryItem = CreateShellItem(entryParsingPath);
            }
            catch (COMException)
            {
                // Older Windows versions without native libarchive shell folder support
                // cannot parse paths inside .tar.gz archives.
                return;
            }
            catch (FileNotFoundException)
            {
                return;
            }

            try
            {
                Assert.IsTrue(ShellItemStreamHelper.IsExtractableVirtualItem(entryItem));

                string? extractedPath = await ShellItemStreamHelper.ExtractToTempFileAsync(
                    entryItem,
                    CancellationToken.None,
                    tempBaseDirectory: tempOutBase);

                Assert.IsNotNull(extractedPath);
                Assert.IsTrue(File.Exists(extractedPath));
                Assert.AreEqual("hello.txt", Path.GetFileName(extractedPath));
                Assert.AreEqual(expectedContent, File.ReadAllText(extractedPath, Encoding.UTF8));

                // Verify maxBytes is enforced on the IFileOperation fallback path as well.
                string? oversizedResult = await ShellItemStreamHelper.ExtractToTempFileAsync(
                    entryItem,
                    CancellationToken.None,
                    maxBytes: 4,
                    tempBaseDirectory: tempOutBase);
                Assert.IsNull(oversizedResult);
            }
            finally
            {
                if (Marshal.IsComObject(entryItem))
                {
                    Marshal.ReleaseComObject(entryItem);
                }
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(
            string pszPath,
            IntPtr pbc,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            out IShellItem ppv);

        private static IShellItem CreateShellItem(string path)
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItem).GUID, out IShellItem item);
            return item;
        }

        private sealed class FakeShellItem : IShellItem
        {
            private readonly ShellAttributes _attributes;
            private readonly IShellItem? _parent;
            private readonly string _normalDisplay;
            private readonly string _fileSystemPath;

            public FakeShellItem(
                ShellAttributes attributes,
                IShellItem? parent = null,
                string normalDisplay = "",
                string fileSystemPath = "")
            {
                _attributes = attributes;
                _parent = parent;
                _normalDisplay = normalDisplay;
                _fileSystemPath = fileSystemPath;
            }

            public void BindToHandler(IntPtr pbc, Guid bhid, Guid riid, out IntPtr ppv) =>
                throw new NotSupportedException();

            public void GetParent(out IShellItem ppsi)
            {
                if (_parent == null)
                {
                    throw new InvalidOperationException("No parent");
                }

                ppsi = _parent;
            }

            public string GetDisplayName(SIGDN sigdnName) => sigdnName switch
            {
                SIGDN.SIGDN_FILESYSPATH => _fileSystemPath,
                SIGDN.SIGDN_NORMALDISPLAY => _normalDisplay,
                _ => _normalDisplay,
            };

            public void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs) =>
                psfgaoAttribs = (uint)_attributes & sfgaoMask;

            public void Compare(IShellItem psi, uint hint, out int piOrder) =>
                piOrder = ReferenceEquals(this, psi) ? 0 : 1;
        }

        private sealed class InMemoryComStream : IStream
        {
            private readonly byte[] _data;
            private readonly bool _throwOnStat;
            private readonly int _maxChunkSize;
            private readonly Action? _onRead;
            private int _position;

            public InMemoryComStream(
                byte[] data,
                bool throwOnStat = false,
                int maxChunkSize = int.MaxValue,
                Action? onRead = null)
            {
                _data = data;
                _throwOnStat = throwOnStat;
                _maxChunkSize = maxChunkSize;
                _onRead = onRead;
            }

            public void Read(byte[] pv, int cb, IntPtr pcbRead)
            {
                _onRead?.Invoke();

                int remaining = _data.Length - _position;
                int toCopy = Math.Min(Math.Min(cb, _maxChunkSize), remaining);
                if (toCopy > 0)
                {
                    Array.Copy(_data, _position, pv, 0, toCopy);
                    _position += toCopy;
                }

                if (pcbRead != IntPtr.Zero)
                {
                    Marshal.WriteInt32(pcbRead, toCopy);
                }
            }

            public void Stat(out STATSTG pstatstg, int grfStatFlag)
            {
                if (_throwOnStat)
                {
                    throw new NotSupportedException();
                }

                pstatstg = new STATSTG { cbSize = _data.Length };
            }

            public void Write(byte[] pv, int cb, IntPtr pcbWritten) => throw new NotSupportedException();

            public void Seek(long dlibMove, int dwOrigin, IntPtr plibNewPosition) => throw new NotSupportedException();

            public void SetSize(long libNewSize) => throw new NotSupportedException();

            public void CopyTo(IStream pstm, long cb, IntPtr pcbRead, IntPtr pcbWritten) => throw new NotSupportedException();

            public void Commit(int grfCommitFlags) => throw new NotSupportedException();

            public void Revert() => throw new NotSupportedException();

            public void LockRegion(long libOffset, long cb, int dwLockType) => throw new NotSupportedException();

            public void UnlockRegion(long libOffset, long cb, int dwLockType) => throw new NotSupportedException();

            public void Clone(out IStream ppstm) => throw new NotSupportedException();
        }
    }
}
