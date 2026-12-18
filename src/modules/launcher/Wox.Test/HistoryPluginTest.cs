// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

using Microsoft.PowerToys.Run.Plugin.History;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using PowerLauncher.Plugin;
using Wox.Plugin;

namespace Wox.Test
{
    [TestClass]
    public class HistoryPluginTest
    {
        [TestMethod]
        public void QuerySkipsHistoryItemsWhosePluginIsNotLoaded()
        {
            // Arrange
            var metadata = new PluginMetadata
            {
                ID = "loadedPlugin",
                Name = "Loaded plugin",
            };
            var pluginMock = new Mock<IPlugin>();
            pluginMock.Setup(p => p.Query(It.IsAny<Query>())).Returns(new List<Result> { new Result { Title = "loaded item" } });
            PluginManager.SetAllPlugins(new List<PluginPair>()
            {
                new PluginPair(metadata)
                {
                    Plugin = pluginMock.Object,
                    IsPluginInitialized = true,
                },
            });

            var query = new Query("!!", "!!")
            {
                SelectedItems = new Dictionary<string, UserSelectedRecord.UserSelectedRecordItem>
                {
                    // The most recent entry belongs to a plugin that is no longer loaded
                    ["orphaned"] = new UserSelectedRecord.UserSelectedRecordItem
                    {
                        PluginID = "uninstalledPlugin",
                        Title = "orphaned item",
                        LastSelected = new DateTime(2026, 1, 2),
                    },
                    ["loaded"] = new UserSelectedRecord.UserSelectedRecordItem
                    {
                        PluginID = "loadedPlugin",
                        Title = "loaded item",
                        Search = "loaded",
                        LastSelected = new DateTime(2026, 1, 1),
                    },
                },
            };

            using var historyPlugin = new Main();

            // Act
            var results = historyPlugin.Query(query);

            // Assert
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual("loaded item", results[0].Title);
        }
    }
}
