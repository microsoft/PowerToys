// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;

namespace Microsoft.CmdPal.UI.Dock;

internal static class Dock2GoBandDisplayName
{
    internal static string Resolve(string? title, string? commandId, string unavailableName)
    {
        if (!string.IsNullOrWhiteSpace(title) && !string.Equals(title, commandId, StringComparison.Ordinal))
        {
            return title;
        }

        if (string.IsNullOrWhiteSpace(commandId) || commandId.IndexOfAny(['/', '\\', ':', '!']) >= 0)
        {
            return unavailableName;
        }

        var suffix = commandId[(commandId.LastIndexOf('.') + 1)..];
        var name = suffix.Replace('_', ' ').Replace('-', ' ').Trim();
        if (name.Length is 0 or > 40 || !char.IsLetter(name[0]) || Guid.TryParse(suffix, out _) ||
            !name.All(character => char.IsLetterOrDigit(character) || character == ' '))
        {
            return unavailableName;
        }

        return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(name);
    }
}
