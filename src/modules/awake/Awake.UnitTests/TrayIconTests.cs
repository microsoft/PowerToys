// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;

using Awake.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class TrayIconTests
{
    // The largest tray icon there is: 16 pixels at a scaling of 100 %, 80 pixels at 500 %.
    private const int LargestTrayIconSize = 80;

    // The icons of the modes, as TrayHelper names their files.
    private static readonly string[] IconFiles = ["awake.ico", "disabled.ico", "indefinite.ico", "timed.ico", "expirable.ico"];

    [TestMethod]
    public void IsTrayIconPictureSize_IsTrueForTheSizesEveryIconFileHolds()
    {
        HashSet<int>? common = null;

        foreach (string file in IconFiles)
        {
            HashSet<int> sizes = ReadPictureSizes(Path.Combine(AppContext.BaseDirectory, "Assets", "Awake", file));

            if (common == null)
            {
                common = sizes;
            }
            else
            {
                common.IntersectWith(sizes);
            }
        }

        Assert.IsNotNull(common);

        for (int size = 1; size <= LargestTrayIconSize; size++)
        {
            Assert.AreEqual(common.Contains(size), TrayHelper.IsTrayIconPictureSize(size), "A picture of " + size + " by " + size + " pixels.");
        }
    }

    [TestMethod]
    public void DefaultTrayTimes_AreHalfAnHourAnHourAndTwoHours()
    {
        Assert.AreEqual(3, TrayHelper.DefaultTrayTimeCount);
        Assert.AreEqual(30u * 60, TrayHelper.GetDefaultTrayTime(0));
        Assert.AreEqual(60u * 60, TrayHelper.GetDefaultTrayTime(1));
        Assert.AreEqual(120u * 60, TrayHelper.GetDefaultTrayTime(2));
    }

    // Returns the sizes of the square pictures in an icon file.
    private static HashSet<int> ReadPictureSizes(string path)
    {
        byte[] file = File.ReadAllBytes(path);

        // ICONDIR: two reserved bytes, the type (1 for an icon) and the number of pictures. Then
        // one entry of 16 bytes for each picture, which begins with its width and its
        // height; a 0 there stands for 256.
        Assert.AreEqual(1, BitConverter.ToUInt16(file, 2), path);

        int count = BitConverter.ToUInt16(file, 4);
        HashSet<int> sizes = [];

        for (int i = 0; i < count; i++)
        {
            int entry = 6 + (i * 16);
            int width = file[entry] == 0 ? 256 : file[entry];
            int height = file[entry + 1] == 0 ? 256 : file[entry + 1];

            if (width == height)
            {
                sizes.Add(width);
            }
        }

        return sizes;
    }
}
