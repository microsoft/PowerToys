// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Linq;
using System.Windows.Input;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Wox.Plugin;

namespace Community.PowerToys.Run.Plugin.UnitConverter.UnitTest
{
    [TestClass]
    public class ContextMenuTests
    {
        [TestMethod]
        public void CopyContextMenuDoesNotBindEnter()
        {
            using var plugin = new Main();
            var result = plugin.Query(new Query("10 m in cm"))[0];
            var copy = plugin.LoadContextMenus(result).Single();

            Assert.IsFalse(copy.AcceleratorKey == Key.Enter && copy.AcceleratorModifiers == ModifierKeys.None);
        }
    }
}
