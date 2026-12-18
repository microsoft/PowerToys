// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.RegularExpressions;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using MouseWithoutBorders.Core;

namespace MouseWithoutBorders.UnitTests.Core;

[TestClass]
public sealed class EncryptionTests
{
    [DataTestMethod]
    [DataRow("mwb-dpapi:v1:AQID", false)]
    [DataRow(" MWB-DPAPI:v2:AQID ", false)]
    [DataRow("mwb- dpapi:v1:AQID", false)]
    [DataRow("                ", false)]
    [DataRow("123456789012345", false)]
    [DataRow("1234 5678\t9012\r\n3456", true)]
    [DataRow("MwbEncryptionTestKey1234", true)]
    public void LegacyKeyValidationRejectsUnusableNormalizedInput(string input, bool expected)
    {
        var key = Regex.Replace(input, @"\s+", string.Empty);

        Assert.AreEqual(expected, Encryption.IsKeyValid(key, out var error));
        Assert.AreEqual(expected, error == null);
    }
}
