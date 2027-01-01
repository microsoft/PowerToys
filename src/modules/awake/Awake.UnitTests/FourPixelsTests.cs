// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.Intrinsics;

using Awake.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class FourPixelsTests
{
    [TestMethod]
    public void Mix_GivesEachPixelItsShare()
    {
        uint[] expected = [0xFF204060, 0xFF102030, 0xFF081018, 0xFF000000];
        uint[] pixels = new uint[4];

        new FourPixels(0xFF204060).Mix(new FourPixels(0xFF000000), Vector128.Create(0, 0.5f, 0.75f, 1)).CopyTo(pixels);

        CollectionAssert.AreEqual(expected, pixels);
    }

    [TestMethod]
    public void CopyTo_StopsAtTheEndOfTheRow()
    {
        uint[] expected = [0, 0xFF204060, 0xFF204060, 0, 0, 0];
        uint[] pixels = new uint[6];

        new FourPixels(0xFF204060).CopyTo(pixels.AsSpan(1, 2));

        CollectionAssert.AreEqual(expected, pixels);
    }
}
