// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Wox.Plugin;

namespace Wox.Test
{
    [TestClass]
    public class PluginPairTest
    {
        [TestMethod]
        [DataRow(false, true, 1)]
        [DataRow(true, false, 1)]
        [DataRow(true, true, 0)]
        public void UpdateRefreshesPluginsOverviewWhenIsGlobalChanges(bool before, bool after, int expectedRefreshes)
        {
            var metadata = new PluginMetadata { ID = "id", Name = "name", ActionKeyword = "!", IsGlobal = before };
            var pluginPair = new PluginPair(metadata) { Plugin = Mock.Of<IPlugin>(), IsPluginInitialized = true };
            var setting = new PowerLauncherPluginSettings { Id = "id", ActionKeyword = "!", IsGlobal = after };
            var refreshes = 0;

            pluginPair.Update(setting, Mock.Of<IPublicAPI>(), () =>
            {
                // The overview is rebuilt from the metadata, so it must already hold the new value.
                Assert.AreEqual(after, metadata.IsGlobal);
                refreshes++;
            });

            Assert.AreEqual(expectedRefreshes, refreshes);
        }
    }
}
