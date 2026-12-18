// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Wox.Test
{
    [TestClass]
    public sealed class SettingsDeepLinkParityTest
    {
        [TestMethod]
        public void CommonUiAndManagedCommonSettingsWindowEnumsHaveExactParity()
        {
            var managedNames = Enum.GetNames<global::ManagedCommon.Settings.SettingsDeepLink.SettingsWindow>();
            var compatNames = Enum.GetNames<global::Common.UI.SettingsDeepLink.SettingsWindow>();

            Assert.AreEqual(
                managedNames.Length,
                compatNames.Length,
                "Common.UI.SettingsDeepLink.SettingsWindow and ManagedCommon.Settings.SettingsDeepLink.SettingsWindow must declare the same number of members.");

            for (int i = 0; i < managedNames.Length; i++)
            {
                Assert.AreEqual(
                    managedNames[i],
                    compatNames[i],
                    $"Enum member name mismatch at index {i}.");

                int managedValue = (int)Enum.Parse<global::ManagedCommon.Settings.SettingsDeepLink.SettingsWindow>(managedNames[i]);
                int compatValue = (int)Enum.Parse<global::Common.UI.SettingsDeepLink.SettingsWindow>(compatNames[i]);
                Assert.AreEqual(
                    managedValue,
                    compatValue,
                    $"Enum underlying integer value mismatch for '{managedNames[i]}'.");
            }
        }
    }
}
