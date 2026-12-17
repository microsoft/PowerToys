// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CommandPalette.Extensions;
using Windows.Win32.System.Com;

namespace Microsoft.CmdPal.Common.UnitTests.Helpers;

[TestClass]
public class ComActivationTests
{
    private static readonly Guid ShellLinkClsid = new("00021401-0000-0000-C000-000000000046");

    [TestMethod]
    public void CreateInstance_RequestedInterfaceRemainsUsableAfterActivation()
    {
        var hr = ComActivation.CreateInstance(ShellLinkClsid, CLSCTX.CLSCTX_INPROC_SERVER, typeof(IPersistFile).GUID, out var instance);
        hr.ThrowOnFailure();
        try
        {
            var file = (IPersistFile)Marshal.GetObjectForIUnknown(instance);
            try
            {
                file.GetClassID(out var classId);
                Assert.AreEqual(ShellLinkClsid, classId);
            }
            finally
            {
                Marshal.ReleaseComObject(file);
            }
        }
        finally
        {
            Marshal.Release(instance);
        }
    }

    [TestMethod]
    public void CreateInstance_UnsupportedInterfaceReturnsNoInterfaceAndNoReference()
    {
        var hr = ComActivation.CreateInstance(ShellLinkClsid, CLSCTX.CLSCTX_INPROC_SERVER, typeof(IExtension).GUID, out var instance);

        Assert.AreEqual(unchecked((int)0x80004002), hr.Value); // E_NOINTERFACE
        Assert.AreEqual(0, instance);
    }

    [TestMethod]
    public void CreateInstance_UnregisteredClassPreservesActivationFailure()
    {
        var hr = ComActivation.CreateInstance(Guid.NewGuid(), CLSCTX.CLSCTX_INPROC_SERVER, typeof(IPersistFile).GUID, out var instance);

        Assert.AreEqual(unchecked((int)0x80040154), hr.Value); // REGDB_E_CLASSNOTREG
        Assert.AreEqual(0, instance);
    }
}
