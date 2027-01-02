// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.IO;

using ManagedCommon;
using Microsoft.PowerToys.Run.Plugin.OneNote;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using PowerLauncher.Plugin;
using ScipBe.Common.Office.OneNote;
using Wox.Plugin;

namespace Wox.Test.Plugins
{
    [TestClass]
    public class OneNotePluginTest
    {
        private static IOneNoteExtPage CreateMockPage(
            string name = "Page1", string notebookName = "Notebook1", string sectionName = "Section1")
        {
            var notebookMock = new Mock<IOneNoteNotebook>();
            notebookMock.SetupGet(n => n.Name).Returns(notebookName);

            var sectionMock = new Mock<IOneNoteSection>();
            sectionMock.SetupGet(s => s.Name).Returns(sectionName);

            var pageMock = new Mock<IOneNoteExtPage>();
            pageMock.SetupGet(p => p.Name).Returns(name);
            pageMock.SetupGet(p => p.Notebook).Returns(notebookMock.Object);
            pageMock.SetupGet(p => p.Section).Returns(sectionMock.Object);
            return pageMock.Object;
        }

        private static (PluginPair PluginPair, Mock<IPublicAPI> ApiMock) CreateInitializedPlugin(
            System.Func<string, IEnumerable<IOneNoteExtPage>> findPages,
            Theme initialTheme = Theme.Light)
        {
            var apiMock = new Mock<IPublicAPI>();
            apiMock.Setup(a => a.GetCurrentTheme()).Returns(initialTheme);

            var metadata = new PluginMetadata
            {
                ID = Main.PluginID,
                Name = "OneNote",
                ActionKeyword = "o:",
                IsGlobal = true,
                IcoPathDark = "Images\\oneNote.dark.png",
                IcoPathLight = "Images\\oneNote.light.png",
                ExecuteFileName = "Microsoft.PowerToys.Run.Plugin.OneNote.dll",
                PluginDirectory = @"C:\DummyOneNotePlugin",
            };

            var plugin = new Main(() => true, findPages);
            plugin.Init(new PluginInitContext
            {
                API = apiMock.Object,
                CurrentPluginMetadata = metadata,
            });

            var pluginPair = new PluginPair(metadata)
            {
                Plugin = plugin,
                IsPluginInitialized = true,
            };

            return (pluginPair, apiMock);
        }

        [TestMethod]
        public void RepeatedActionKeywordQueriesDoNotDuplicateActionKeywordPrefix()
        {
            var findPagesCalls = 0;
            var page = CreateMockPage("Page1");
            var (pluginPair, _) = CreateInitializedPlugin(_ =>
            {
                findPagesCalls++;
                return [page];
            });

            var firstQuery = new Query("o: repeated-notes", "o:");
            var firstDelayed = PluginManager.QueryForPlugin(
                pluginPair, firstQuery, delayedExecution: true);
            Assert.AreEqual(1, firstDelayed.Count);
            Assert.AreEqual("o: Page1", firstDelayed[0].QueryTextDisplay);

            var secondQuery = new Query("o: repeated-notes", "o:");
            var secondInitial = PluginManager.QueryForPlugin(
                pluginPair, secondQuery, delayedExecution: false);
            Assert.AreEqual(1, secondInitial.Count);
            Assert.AreEqual("o: Page1", secondInitial[0].QueryTextDisplay);

            var secondDelayed = PluginManager.QueryForPlugin(
                pluginPair, secondQuery, delayedExecution: true);
            Assert.AreEqual(1, secondDelayed.Count);
            Assert.AreEqual("o: Page1", secondDelayed[0].QueryTextDisplay);

            Assert.AreEqual(1, findPagesCalls);
        }

        [TestMethod]
        public void ActionKeywordQueryDoesNotLeakIntoGlobalQuery()
        {
            var page = CreateMockPage("Page1");
            var (pluginPair, _) = CreateInitializedPlugin(_ => [page]);

            var actionKeywordResults = PluginManager.QueryForPlugin(
                pluginPair, new Query("o: global-leak-notes", "o:"), delayedExecution: true);
            Assert.AreEqual(1, actionKeywordResults.Count);
            Assert.AreEqual("o: Page1", actionKeywordResults[0].QueryTextDisplay);

            var globalResults = PluginManager.QueryForPlugin(
                pluginPair, new Query("global-leak-notes"), delayedExecution: false);
            Assert.AreEqual(1, globalResults.Count);
            Assert.AreEqual("Page1", globalResults[0].QueryTextDisplay);
        }

        [TestMethod]
        public void CachedQueriesReturnDistinctResultInstancesAcrossPhases()
        {
            var page = CreateMockPage("Page1");
            var (pluginPair, _) = CreateInitializedPlugin(_ => [page]);

            var query1 = new Query("o: cross-phase-notes", "o:") { QueryGeneration = 1 };
            var query2 = new Query("cross-phase-notes") { QueryGeneration = 2 };

            var initialPopulate = PluginManager.QueryForPlugin(
                pluginPair, query1, delayedExecution: true);
            var cachedPhase1 = PluginManager.QueryForPlugin(
                pluginPair, query2, delayedExecution: false);
            var cachedPhase2 = PluginManager.QueryForPlugin(
                pluginPair, query1, delayedExecution: true);

            Assert.AreEqual(1, initialPopulate.Count);
            Assert.AreEqual(1, cachedPhase1.Count);
            Assert.AreEqual(1, cachedPhase2.Count);

            // Returning fresh Result instances prevents PluginManager.UpdateResults on an older
            // or concurrent query from mutating OriginQuery / QueryTextDisplay on another query's result.
            Assert.AreNotSame(cachedPhase1[0], cachedPhase2[0]);
            Assert.AreSame(query2, cachedPhase1[0].OriginQuery);
            Assert.AreEqual("Page1", cachedPhase1[0].QueryTextDisplay);
            Assert.AreSame(query1, cachedPhase2[0].OriginQuery);
            Assert.AreEqual("o: Page1", cachedPhase2[0].QueryTextDisplay);
        }

        [TestMethod]
        public void ThemeChangeUpdatesIconPathForCachedQueries()
        {
            var page = CreateMockPage("Page1");
            var (pluginPair, apiMock) = CreateInitializedPlugin(_ => [page], initialTheme: Theme.Light);

            var lightResults = PluginManager.QueryForPlugin(
                pluginPair, new Query("theme-change-notes"), delayedExecution: true);
            Assert.AreEqual(1, lightResults.Count);
            Assert.AreEqual(Path.Combine(@"C:\DummyOneNotePlugin", "Images/oneNote.light.png"), lightResults[0].IcoPath);

            apiMock.Raise(a => a.ThemeChanged += null, Theme.Light, Theme.Dark);

            var darkResults = PluginManager.QueryForPlugin(
                pluginPair, new Query("theme-change-notes"), delayedExecution: false);
            Assert.AreEqual(1, darkResults.Count);
            Assert.AreEqual(Path.Combine(@"C:\DummyOneNotePlugin", "Images/oneNote.dark.png"), darkResults[0].IcoPath);
        }
    }
}
