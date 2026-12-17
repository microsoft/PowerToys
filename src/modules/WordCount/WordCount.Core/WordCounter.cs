// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Text.RegularExpressions;

namespace WordCount.Core
{
    public static partial class WordCounter
    {
        public static int Count(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            return WordPattern().Count(text);
        }

        [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{M}\p{N}]*(?:['\u2019\-\u2010\u2011][\p{L}\p{N}][\p{L}\p{M}\p{N}]*)*", RegexOptions.NonBacktracking)]
        private static partial Regex WordPattern();
    }
}
