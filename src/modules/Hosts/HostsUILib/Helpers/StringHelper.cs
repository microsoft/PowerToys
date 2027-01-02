// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Linq;

namespace HostsUILib.Helpers
{
    public static class StringHelper
    {
        public static string GetHostsWithComment(string hosts, string comment)
        {
            return string.IsNullOrWhiteSpace(comment) ? hosts : string.Concat(hosts, " - ", comment);
        }

        /// <summary>
        /// Gets the name screen readers announce for an entry's row, for example "127.0.0.1, example.com, Inactive".
        /// </summary>
        public static string GetEntryAccessibleName(string address, string hosts, string comment, bool active, bool duplicate)
        {
            var resourceLoader = ResourceLoaderInstance.ResourceLoader;
            return JoinAccessibleNameParts(
                address,
                hosts,
                comment,
                active ? null : resourceLoader.GetString("EntryState_Inactive"),
                duplicate ? resourceLoader.GetString("EntryState_Duplicate") : null);
        }

        internal static string JoinAccessibleNameParts(params string[] parts)
        {
            return string.Join(", ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        }
    }
}
