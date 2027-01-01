// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using AdvancedPaste.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AdvancedPaste.UnitTests.HelpersTests;

[TestClass]
public sealed class TranscodeHelpersTests
{
    [TestMethod]
    [DataRow(@"C:\media\video.mov", ".mp4", "video.mp4")]
    [DataRow(@"C:\media\some.video.mov", ".mp4", "some.video.mp4")]
    [DataRow(@"C:\media\Meeting 2026.12.07.wav", ".mp3", "Meeting 2026.12.07.mp3")]
    [DataRow(@"C:\media\video.mp4", ".mp4", "video_1.mp4")]
    [DataRow(@"C:\media\some.video.MP4", ".mp4", "some.video_1.mp4")]
    public void GetOutputFileName_ReplacesOnlyTheFileExtension(string inputFilePath, string extension, string expected)
    {
        Assert.AreEqual(expected, TranscodeHelpers.GetOutputFileName(inputFilePath, extension));
    }
}
