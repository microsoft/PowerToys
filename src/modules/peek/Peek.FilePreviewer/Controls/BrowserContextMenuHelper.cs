// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text;

using Windows.Foundation;

namespace Peek.FilePreviewer.Controls
{
    internal static class BrowserContextMenuHelper
    {
        internal static string FormatMenuItemLabel(string? label)
        {
            if (string.IsNullOrEmpty(label))
            {
                return string.Empty;
            }

            // WebView2 labels use '&' to mark keyboard mnemonics (and '&&' for a literal '&').
            // WinUI MenuFlyoutItem.Text displays literal text, so remove single '&' markers.
            var result = new StringBuilder(label.Length);
            for (int i = 0; i < label.Length; i++)
            {
                if (label[i] == '&')
                {
                    if (i + 1 < label.Length && label[i + 1] == '&')
                    {
                        result.Append('&');
                        i++;
                    }
                }
                else
                {
                    result.Append(label[i]);
                }
            }

            return result.ToString();
        }

        internal static Point GetMenuPosition(Point location, double rasterizationScale)
        {
            double scale = double.IsFinite(rasterizationScale) && rasterizationScale > 0 ? rasterizationScale : 1.0;
            return new Point(location.X / scale, location.Y / scale);
        }
    }
}
