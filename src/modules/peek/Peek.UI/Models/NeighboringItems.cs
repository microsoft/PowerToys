// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections;
using System.Collections.Generic;

using ManagedCommon;
using Peek.Common.Models;
using Peek.UI.Extensions;
using Peek.UI.Helpers;

namespace Peek.UI.Models
{
    public partial class NeighboringItems : IReadOnlyList<IFileSystemItem>
    {
        public IFileSystemItem this[int index] => Items[index] = Items[index] ?? ShellItemArray.GetItemAt(index).ToIFileSystemItem();

        public int Count { get; }

        private IFileSystemItem[] Items { get; }

        private IShellItemArray ShellItemArray { get; }

        private object? FolderView { get; }

        public NeighboringItems(IShellItemArray shellItemArray, object? folderView)
        {
            ShellItemArray = shellItemArray;
            FolderView = folderView;
            Count = ShellItemArray.GetCount();
            Items = new IFileSystemItem[Count];
        }

        public int GetStepsToNextRow(int index, int offset)
        {
            if (FolderView == null)
            {
                return 1;
            }

            try
            {
                // File Explorer can be behind while a key is held.
                FileExplorerHelper.SelectItem(FolderView, ShellItemArray.GetItemAt(index));
                return FileExplorerHelper.GetStepsToNextRow(FolderView, offset);
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to get the rows in File Explorer: {ex.Message}");
                return 1;
            }
        }

        public void SelectInFileExplorer(int index)
        {
            if (FolderView == null)
            {
                return;
            }

            try
            {
                FileExplorerHelper.SelectItem(FolderView, ShellItemArray.GetItemAt(index));
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to select the item in File Explorer: {ex.Message}");
            }
        }

        public IEnumerator<IFileSystemItem> GetEnumerator() => new NeighboringItemsEnumerator(this);

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
