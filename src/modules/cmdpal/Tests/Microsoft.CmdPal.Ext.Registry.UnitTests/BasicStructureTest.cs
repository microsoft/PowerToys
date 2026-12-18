// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.Ext.Registry.UnitTests;

[TestClass]
public class BasicStructureTest
{
    [TestMethod]
    public void CanCreateTestClass()
    {
        Assert.AreEqual("Microsoft.CmdPal.Ext.Registry.UnitTests", GetType().Assembly.GetName().Name);
    }
}
