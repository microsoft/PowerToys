// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using System.Xml.Linq;

namespace Common.Utilities
{
    /// <summary>
    /// Helper utilities for Svg Preview Handler.
    /// </summary>
    public static class SvgPreviewHandlerHelper
    {
        private static readonly XNamespace XLinkNamespace = "http://www.w3.org/1999/xlink";

        /// <summary>
        /// Check if the Svg has content that is not shown in the preview: scripts, which never run, and images that
        /// reference other files or URLs, which are never loaded. Images embedded as data URLs are shown.
        /// Reference for list of Svg Elements: https://developer.mozilla.org/docs/Web/SVG/Element.
        /// </summary>
        /// <param name="svgData">Input Svg.</param>
        /// <returns>Returns true in case any blocked content is present otherwise false.</returns>
        public static bool CheckBlockedElements(string svgData)
        {
            bool foundBlockedElement = false;
            if (string.IsNullOrWhiteSpace(svgData))
            {
                return foundBlockedElement;
            }

            // Check if any of the blocked element is present. If failed to parse or iterate over Svg return default false.
            // No need to throw because the renderer never loads external content or runs scripts itself.
            try
            {
                var doc = XDocument.Parse(svgData);
                var elements = doc.Descendants().ToList();
                foreach (XElement element in elements)
                {
                    if (IsBlocked(element))
                    {
                        foundBlockedElement = true;

                        // No need to iterate further since we are displaying info bar with condition of at least one occurrence of blocked element is present.
                        break;
                    }
                }
            }
            catch (Exception)
            {
            }

            return foundBlockedElement;
        }

        private static bool IsBlocked(XElement element)
        {
            // Using Invariant since we are doing an exact match for SVG tags and we want it to behave the same in every culture
            switch (element.Name.LocalName.ToLowerInvariant())
            {
                case "script":
                    return true;
                case "image":
                case "feimage":
                    // Data URLs and references to elements in the same document (#id) are drawn; anything else is another file or a URL.
                    string href = ((string?)element.Attribute("href") ?? (string?)element.Attribute(XLinkNamespace + "href") ?? string.Empty).Trim();
                    return href.Length > 0
                        && !href.StartsWith('#')
                        && !href.StartsWith("data:", StringComparison.OrdinalIgnoreCase);
                default:
                    return false;
            }
        }
    }
}
