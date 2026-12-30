// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.FilePreviewer.Previewers.Archives.Models;

namespace Peek.FilePreviewer.UnitTests
{
    [TestClass]
    public class ArchiveItemTests
    {
        [TestMethod]
        public void IsFile_ShouldDistinguishZeroByteFilesFromEmptyDirectories()
        {
            var file = new ArchiveItem("LICENSE", ArchiveItemType.File, null);
            var directory = new ArchiveItem("assets.v1", ArchiveItemType.Directory, null);

            Assert.IsTrue(file.IsFile);
            Assert.IsFalse(directory.IsFile);
        }

        [TestMethod]
        public void TypeChanged_ShouldNotifyIsFileBinding()
        {
            var item = new ArchiveItem("entry", ArchiveItemType.File, null);
            bool notified = false;
            item.PropertyChanged += (_, e) => notified |= e.PropertyName == nameof(ArchiveItem.IsFile);

            item.Type = ArchiveItemType.Directory;

            Assert.IsTrue(notified);
            Assert.IsFalse(item.IsFile);
        }
    }
}
