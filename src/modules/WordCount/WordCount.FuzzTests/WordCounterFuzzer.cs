// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using WordCount.Core;

namespace WordCount.FuzzTests
{
    public static class WordCounterFuzzer
    {
        public static void FuzzTest(ReadOnlySpan<byte> data)
        {
            var text = new string(MemoryMarshal.Cast<byte, char>(data[..(data.Length & ~1)]));
            var count = WordCounter.Count(text);
            if (count < 0 || count > text.Length)
            {
                throw new InvalidOperationException("The word count is outside the input bounds.");
            }
        }
    }
}
