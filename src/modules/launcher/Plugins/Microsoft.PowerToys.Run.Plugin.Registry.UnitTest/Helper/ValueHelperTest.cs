// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

using Microsoft.PowerToys.Run.Plugin.Registry.Helper;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace Microsoft.PowerToys.Run.Plugin.Registry.UnitTest.Helper
{
    [TestClass]
    public sealed class ValueHelperTest
    {
        [TestMethod]
        [DataRow(new[] { "first", "second" }, "first second")]
        [DataRow(new[] { "first" }, "first")]
        [DataRow(new string[] { }, "")]
        public void GetValueTestMultiString(string[] value, string expectedValue)
        {
            var keyPath = $@"Software\PowerToysRegistryPluginTest-{Guid.NewGuid()}";
            using var key = Win32.Registry.CurrentUser.CreateSubKey(keyPath, true, RegistryOptions.Volatile);

            try
            {
                key.SetValue("Test", value, RegistryValueKind.MultiString);

                Assert.AreEqual(expectedValue, ValueHelper.GetValue(key, "Test"));
            }
            finally
            {
                Win32.Registry.CurrentUser.DeleteSubKey(keyPath);
            }
        }
    }
}
