// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text;

namespace PowerScripts.Core;

internal static class PowerShellLiteral
{
    internal static string Quote(string value)
    {
        var literal = new StringBuilder(value.Length + 2).Append('\'');
        foreach (var character in value)
        {
            // PowerShell's lexer also recognizes typographic apostrophes as delimiters.
            if (character is '\'' or '\u2018' or '\u2019' or '\u201a' or '\u201b')
            {
                literal.Append(character);
            }

            literal.Append(character);
        }

        return literal.Append('\'').ToString();
    }
}
