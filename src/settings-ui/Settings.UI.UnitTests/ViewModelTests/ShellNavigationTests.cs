// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Views;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ViewModelTests;

[TestClass]
public class ShellNavigationTests
{
    // Same shape as the real menu: a top-level page, and groups with children up to two levels deep.
    private static readonly Dictionary<string, string[]> Menu = new()
    {
        ["Dashboard"] = [],
        ["InputOutput"] = ["KeyboardManager", "MouseUtils"],
        ["MouseUtils"] = ["AutoHideCursor", "MouseJump"],
        ["Advanced"] = ["Hosts"],
    };

    private static readonly string[] TopLevel = ["Dashboard", "InputOutput", "Advanced"];

    private static string[] GetChildren(string item) => Menu.GetValueOrDefault(item, []);

    [TestMethod]
    public void Walk_ReturnsItemsAtEveryDepthInMenuOrder()
    {
        var items = NavigationTree.Walk(TopLevel, GetChildren).Select(entry => entry.Item);

        Assert.AreEqual("Dashboard,InputOutput,KeyboardManager,MouseUtils,AutoHideCursor,MouseJump,Advanced,Hosts", string.Join(",", items));
    }

    [TestMethod]
    [DataRow("Dashboard", "")]
    [DataRow("MouseUtils", "InputOutput")]
    [DataRow("MouseJump", "InputOutput,MouseUtils")]
    [DataRow("Hosts", "Advanced")]
    public void Walk_ReturnsAncestorsFromTheTopLevelDown(string item, string expectedAncestors)
    {
        var ancestors = NavigationTree.Walk(TopLevel, GetChildren).Single(entry => entry.Item == item).Ancestors;

        Assert.AreEqual(expectedAncestors, string.Join(",", ancestors));
    }

    [TestMethod]
    [DataRow("", "")]
    [DataRow("Dashboard", "Dashboard")]
    [DataRow("KeyboardManager", "InputOutput,KeyboardManager")]
    [DataRow("AutoHideCursor", "AutoHideCursor,InputOutput,MouseUtils")]
    [DataRow("AutoHideCursor,MouseJump,Hosts", "Advanced,AutoHideCursor,Hosts,InputOutput,MouseJump,MouseUtils")]
    public void FindWithAncestors_ReturnsMatchesAndTheItemsTheyAreNestedUnder(string matches, string expected)
    {
        var found = NavigationTree.FindWithAncestors(TopLevel, GetChildren, matches.Split(',').Contains);

        Assert.AreEqual(expected, string.Join(",", found.OrderBy(item => item, StringComparer.Ordinal)));
    }

    [TestMethod]
    public void IsNewModule_IsTrueOnlyForCursorHide()
    {
        var newModules = Enum.GetValues<ModuleType>().Where(ModuleHelper.IsNewModule).ToArray();

        CollectionAssert.AreEqual(new[] { ModuleType.AutoHideCursor }, newModules);
    }

    [TestMethod]
    [DataRow(ModuleType.AutoHideCursor, typeof(AutoHideCursorPage))]
    [DataRow(ModuleType.CursorWrap, typeof(CursorWrapPage))]
    [DataRow(ModuleType.FindMyMouse, typeof(FindMyMousePage))]
    [DataRow(ModuleType.MouseButtonLock, typeof(MouseButtonLockPage))]
    [DataRow(ModuleType.MouseHighlighter, typeof(MouseHighlighterPage))]
    [DataRow(ModuleType.MouseJump, typeof(MouseJumpPage))]
    [DataRow(ModuleType.MousePointerCrosshairs, typeof(MousePointerCrosshairsPage))]
    public void GetModulePageType_ReturnsTheUtilitysOwnPage(ModuleType moduleType, Type expected)
    {
        Assert.AreEqual(expected, ModuleGpoHelper.GetModulePageType(moduleType));
    }
}
