// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

using Peek.Common.Models;
using Peek.UI.Extensions;
using Peek.UI.Helpers;
using Windows.Win32.Foundation;

namespace Peek.UI.Models
{
    public class SelectedItemByWindowHandle : SelectedItem
    {
        public HWND WindowHandle { get; }

        public SelectedItemByWindowHandle(HWND windowHandle)
        {
            WindowHandle = windowHandle;
        }

        public override bool Matches(string? path) => Matches(path, matchesCurrentShellItem: null);

        public override bool Matches(string? path, Func<IShellItem, bool>? matchesCurrentShellItem)
        {
            var selectedItems = FileExplorerHelper.GetSelectedItems(WindowHandle);
            var selectedItemsCount = selectedItems?.GetCount() ?? 0;
            if (selectedItems == null || selectedItemsCount == 0 || selectedItemsCount > 1)
            {
                return false;
            }

            IShellItem firstSelectedItem = selectedItems.GetItemAt(0);
            if (matchesCurrentShellItem != null)
            {
                return !matchesCurrentShellItem(firstSelectedItem);
            }

            string fileExplorerSelectedItemPath = firstSelectedItem.GetPath();
            if (string.IsNullOrEmpty(fileExplorerSelectedItemPath))
            {
                return true;
            }

            return path != null && !string.Equals(fileExplorerSelectedItemPath, path, StringComparison.OrdinalIgnoreCase);
        }
    }
}
