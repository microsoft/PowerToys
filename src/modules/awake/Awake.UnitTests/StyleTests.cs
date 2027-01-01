// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Awake.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class StyleTests
{
    [TestMethod]
    [DataRow(0xFF123456u, 0xFF123456u)]
    [DataRow(0x80FF8000u, 0x80804000u)]
    [DataRow(0x00FFFFFFu, 0x00000000u)]
    public void Premultiply_MakesTransparentColorsDarker(uint color, uint expected) =>
        Assert.AreEqual(expected, Style.Premultiply(color));
}
