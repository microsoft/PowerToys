// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;

using Awake.Properties;

namespace Awake.Core
{
    /// <summary>
    /// Looks up the localized text Awake shows.
    /// </summary>
    internal static class Strings
    {
        private static CultureInfo? _culture;

        /// <summary>
        /// Uses the given language instead of the display language of Windows. This is the
        /// language chosen in the PowerToys settings.
        /// </summary>
        /// <exception cref="CultureNotFoundException">The language is not known.</exception>
        internal static void SetLanguage(string languageTag)
        {
            _culture = new CultureInfo(languageTag);
        }

        /// <summary>
        /// Returns the text with the given name; the names are those of the properties of
        /// <see cref="Resources"/>.
        /// </summary>
        internal static string Get(string name)
        {
            return Resources.ResourceManager.GetString(name, _culture) ?? string.Empty;
        }
    }
}
