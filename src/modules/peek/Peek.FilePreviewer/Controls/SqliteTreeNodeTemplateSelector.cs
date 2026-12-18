// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Peek.FilePreviewer.Controls
{
    public sealed partial class SqliteTreeNodeTemplateSelector : DataTemplateSelector
    {
        public DataTemplate? TableNodeTemplate { get; set; }

        public DataTemplate? ColumnNodeTemplate { get; set; }

        protected override DataTemplate? SelectTemplateCore(object item)
        {
            if (item is TreeViewNode { Content: SqliteControl.SqliteTreeNode node })
            {
                return node.Column != null ? ColumnNodeTemplate : TableNodeTemplate;
            }

            return base.SelectTemplateCore(item);
        }
    }
}
