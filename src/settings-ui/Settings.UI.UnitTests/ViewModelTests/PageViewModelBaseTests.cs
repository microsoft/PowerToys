// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ViewModelTests
{
    [TestClass]
    public class PageViewModelBaseTests
    {
        [TestMethod]
        public void ApplyConflictUpdates_WhenDictionaryIsNull_DoesNotThrow()
        {
            using var viewModel = new TestPageViewModel();

            viewModel.ApplyConflictUpdates(null);
        }

        [TestMethod]
        public void ApplyConflictUpdates_SkipsNullHotkeyArrayEntryAndUpdatesSiblingModules()
        {
            var conflictHotkey = new HotkeySettings(true, false, false, true, 0x43);
            var cleanHotkey = new HotkeySettings(true, true, false, false, 0x50)
            {
                HasConflict = true,
                ConflictDescription = "Stale conflict",
            };

            var conflictStatuses = new Dictionary<string, bool>
            {
                ["validmodule_0"] = true,
            };
            var conflictTooltips = new Dictionary<string, string>
            {
                ["validmodule_0"] = "In-app conflict",
            };

            using var viewModel = new TestPageViewModel(conflictStatuses, conflictTooltips);

            var allHotkeySettings = new Dictionary<string, HotkeySettings[]>
            {
                ["NullArrayModule"] = null,
                ["ValidModule"] = new[] { conflictHotkey, cleanHotkey },
            };

            viewModel.ApplyConflictUpdates(allHotkeySettings);

            Assert.IsTrue(conflictHotkey.HasConflict);
            Assert.AreEqual("In-app conflict", conflictHotkey.ConflictDescription);
            Assert.IsFalse(cleanHotkey.HasConflict);
            Assert.IsNull(cleanHotkey.ConflictDescription);
        }

        [TestMethod]
        public void ApplyConflictUpdates_SkipsNullHotkeyElementAndUpdatesNonNullSiblings()
        {
            var conflictingSibling = new HotkeySettings(true, false, false, true, 0x43);
            var nonConflictingSibling = new HotkeySettings(false, true, true, false, 0x4B)
            {
                HasConflict = true,
                ConflictDescription = "Stale conflict",
            };

            var conflictStatuses = new Dictionary<string, bool>
            {
                ["testmodule_1"] = true,
            };
            var conflictTooltips = new Dictionary<string, string>
            {
                ["testmodule_1"] = "System conflict",
            };

            using var viewModel = new TestPageViewModel(conflictStatuses, conflictTooltips);

            var allHotkeySettings = new Dictionary<string, HotkeySettings[]>
            {
                ["TestModule"] = new HotkeySettings[] { null, conflictingSibling, nonConflictingSibling },
            };

            viewModel.ApplyConflictUpdates(allHotkeySettings);

            Assert.IsTrue(conflictingSibling.HasConflict);
            Assert.AreEqual("System conflict", conflictingSibling.ConflictDescription);
            Assert.IsFalse(nonConflictingSibling.HasConflict);
            Assert.IsNull(nonConflictingSibling.ConflictDescription);
        }

        private sealed class TestPageViewModel : PageViewModelBase
        {
            private readonly Dictionary<string, bool> _conflictStatuses;
            private readonly Dictionary<string, string> _conflictTooltips;

            public TestPageViewModel(
                Dictionary<string, bool> conflictStatuses = null,
                Dictionary<string, string> conflictTooltips = null)
            {
                _conflictStatuses = conflictStatuses ?? new Dictionary<string, bool>();
                _conflictTooltips = conflictTooltips ?? new Dictionary<string, string>();
            }

            protected override string ModuleName => "TestModule";

            protected override bool GetHotkeyConflictStatus(string key)
            {
                return _conflictStatuses.TryGetValue(key, out bool hasConflict) && hasConflict;
            }

            protected override string GetHotkeyConflictTooltip(string key)
            {
                return _conflictTooltips.TryGetValue(key, out string tooltip) ? tooltip : null;
            }
        }
    }
}
