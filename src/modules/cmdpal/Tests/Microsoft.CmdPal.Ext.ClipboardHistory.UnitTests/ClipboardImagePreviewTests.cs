// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CmdPal.Ext.ClipboardHistory.Models;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Microsoft.CmdPal.Ext.ClipboardHistory.UnitTests;

[TestClass]
public class ClipboardImagePreviewTests
{
    [TestMethod]
    public async Task CreateDetails_UsesOriginalClipboardStreamForImagePreview()
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, 1, 1, 96, 96, new byte[4]);
        await encoder.FlushAsync();
        stream.Seek(0);
        var image = RandomAccessStreamReference.CreateFromStream(stream);

        var details = ClipboardListItem.CreateDetails(new ClipboardItem { ImageData = image, Item = null!, Settings = null! });

        var preview = (ImageContent)details.Content.Single();
        Assert.AreEqual(200, preview.MaxHeight);
        Assert.AreSame(image, preview.Image?.Light.Data);
        Assert.AreSame(image, preview.Image?.Dark.Data);
        Assert.AreEqual(string.Empty, details.Body);
    }
}
