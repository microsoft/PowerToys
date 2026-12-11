// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;

using ManagedCommon;

namespace Peek.FilePreviewer.Previewers
{
    public class MarkdownHelper
    {
        /// <summary>
        /// Prepares temp html for the previewing
        /// </summary>
        public static string PreviewTempFile(string fileText, string filePath, string tempFolder)
        {
            return PreviewTempFile(fileText, filePath, tempFolder, ThemeHelpers.GetEffectiveAppTheme);
        }

        internal static string PreviewTempFile(string fileText, string filePath, string tempFolder, Func<AppTheme> getAppTheme)
        {
            ArgumentNullException.ThrowIfNull(getAppTheme);

            string theme = getAppTheme() == AppTheme.Dark ? "dark" : "light";
            string markdownHTML = Microsoft.PowerToys.FilePreviewCommon.MarkdownHelper.MarkdownHtml(fileText, theme, filePath, ImageBlockedCallback);

            string filename = tempFolder + "\\" + Guid.NewGuid().ToString() + ".html";
            File.WriteAllText(filename, markdownHTML);
            return filename;
        }

        private static void ImageBlockedCallback()
        {
        }
    }
}
