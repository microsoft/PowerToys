// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.InputEngine.UnitTests;

[TestClass]
public sealed class SharedFileIOTests
{
    [TestMethod]
    public void ReadAllBytesSharedReadsFileHeldOpenForSharedWriting()
    {
        using var dir = new TempDirectory();
        string filePath = Path.Combine(dir.Path, "shared.json");
        byte[] expected = Encoding.UTF8.GetBytes("{\"snippets\":[{\"trigger\":\"brb\",\"replacement\":\"Be right back\"}]}");

        using (var writer = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            writer.Write(expected);
            writer.Flush(flushToDisk: false);

            // Keep the write handle open while SharedFileIO reads the file.
            byte[] actual = SharedFileIO.ReadAllBytesShared(filePath);
            CollectionAssert.AreEqual(expected, actual);
        }
    }

    [TestMethod]
    public void ReadAllBytesSharedReadsEmptyFile()
    {
        using var dir = new TempDirectory();
        string filePath = Path.Combine(dir.Path, "empty.dat");
        File.WriteAllBytes(filePath, []);

        byte[] actual = SharedFileIO.ReadAllBytesShared(filePath);
        Assert.AreEqual(0, actual.Length);
    }

    [TestMethod]
    public void ReadAllBytesSharedThrowsFileNotFoundForMissingFile()
    {
        using var dir = new TempDirectory();
        string missingPath = Path.Combine(dir.Path, "does-not-exist.json");

        _ = Assert.ThrowsException<FileNotFoundException>(() => SharedFileIO.ReadAllBytesShared(missingPath));
    }

    [TestMethod]
    public void ReadAllBytesSharedRejectsNullOrWhitespacePath()
    {
        _ = Assert.ThrowsException<ArgumentNullException>(() => SharedFileIO.ReadAllBytesShared(null!));
        _ = Assert.ThrowsException<ArgumentException>(() => SharedFileIO.ReadAllBytesShared(string.Empty));
        _ = Assert.ThrowsException<ArgumentException>(() => SharedFileIO.ReadAllBytesShared("   "));
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PowerToys.InputEngine.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
