// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CommandPalette.Extensions.Toolkit.UnitTests;

[TestClass]
public class UtilitiesTests
{
    [TestMethod]
    public void BaseSettingsPath_Unpackaged_ReturnsFolderUnderLocalAppData()
    {
        var folderName = $"CmdPalToolkitTests.{Guid.NewGuid():N}";
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), folderName);

        var actual = Utilities.BaseSettingsPath(folderName);

        Assert.IsTrue(Path.IsPathRooted(actual), $"Expected a rooted path but got '{actual}'.");
        Assert.AreEqual(expected, actual, ignoreCase: true, CultureInfo.InvariantCulture);
    }
}
