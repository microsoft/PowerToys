// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;

namespace Common.Search.FuzzSearch;

public class StringMatcher
{
    private const SearchPrecisionScore Precision = SearchPrecisionScore.Regular;

    /// <summary>
    /// Matches the query and returns the score and highlight positions of the best match.
    /// </summary>
    public static MatchResult FuzzyMatch(string query, string stringToCompare, MatchOption opt = null)
    {
        var result = new MatchResult(false, Precision);
        if (!string.IsNullOrEmpty(stringToCompare) && !string.IsNullOrWhiteSpace(query))
        {
            FindBestScore(new PreparedQuery(query, opt), stringToCompare, result);
        }

        return result;
    }

    /// <summary>
    /// Prepares one query for scoring multiple candidates without collecting highlights.
    /// The returned scorer can be used concurrently and returns the same filtered score as FuzzyMatch.
    /// </summary>
    public static Func<string, int> CreateScorer(string query, MatchOption opt = null)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return static _ => 0;
        }

        var prepared = new PreparedQuery(query, opt);
        return candidate => FindBestScore(prepared, candidate);
    }

    private static int FindBestScore(in PreparedQuery query, string candidate, MatchResult result = null)
    {
        if (string.IsNullOrEmpty(candidate))
        {
            return 0;
        }

        var text = query.IgnoreCase ? candidate.ToUpperInvariant() : candidate;
        var comparer = query.IgnoreCase ? CultureInfo.CurrentCulture.CompareInfo : null;
        var bestStart = -1;
        var bestScore = 0;

        int start = 0;
        while (start < text.Length)
        {
            if (MatchFrom(text, query.Words, start, comparer) is not { } match)
            {
                // A shorter suffix cannot contain a subsequence missing from this one.
                // A complete match below the score threshold, however, can still be improved.
                break;
            }

            // Only spaces visited by this scan, before the (possibly adjusted) first match, count.
            int space = text.AsSpan(start, match.First - start).LastIndexOf(' ');
            int firstIndex = space < 0 ? match.First : match.First - (start + space + 1);
            int rawScore = CalculateSearchScore(query, candidate, firstIndex, match.End - match.First, match.Contiguous);
            int score = MatchResult.FilterScore(rawScore, Precision);

            // Keep the first match on ties, including ties at a filtered score of zero.
            if (bestStart == -1 || score > bestScore)
            {
                bestStart = start;
                bestScore = score;
                if (result != null)
                {
                    result.RawScore = rawScore;
                }
            }

            // Starting anywhere up to the first consumed character gives the same hits.
            // Skipping a preceding space can only lower the word-boundary score.
            start = match.NextStart;
        }

        if (result != null && bestStart != -1)
        {
            // Only callers asking for highlights need a list. Replay just the winning scan.
            result.Success = true;
            MatchFrom(text, query.Words, bestStart, comparer, result.MatchData);
        }

        return bestScore;
    }

    private static (int First, int End, bool Contiguous, int NextStart)? MatchFrom(string text, string[] words, int start, CompareInfo comparer, List<int> indices = null)
    {
        int first = -1;
        int nextStart = -1;
        int wordIndex = 0;
        int charIndex = 0;
        bool consecutive = false;
        bool allWordsContiguous = true;

        for (int i = start; i < text.Length; i++)
        {
            var word = words[wordIndex];
            if (text[i] != word[charIndex] &&
                (comparer == null || comparer.Compare(text.AsSpan(i, 1), word.AsSpan(charIndex, 1), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) != 0))
            {
                consecutive = false;
                continue;
            }

            if (first < 0)
            {
                first = i;
                nextStart = i + 1; // Keep the original hit even if a later contiguous prefix moves first.
            }

            if (charIndex == 0)
            {
                consecutive = true;
            }
            else if (!consecutive && text.AsSpan(i - charIndex, charIndex).SequenceEqual(word.AsSpan(0, charIndex)))
            {
                // A contiguous prefix ending here supersedes earlier scattered hits in this word.
                consecutive = true;
                if (wordIndex == 0)
                {
                    first = i - charIndex;
                }

                if (indices != null)
                {
                    for (int j = 0; j < charIndex; j++)
                    {
                        indices[indices.Count - charIndex + j] = i - charIndex + j;
                    }
                }
            }

            indices?.Add(i);
            charIndex++;
            if (charIndex == word.Length)
            {
                allWordsContiguous &= consecutive;
                wordIndex++;
                if (wordIndex == words.Length)
                {
                    return (first, i + 1, allWordsContiguous, nextStart);
                }

                charIndex = 0;
            }
        }

        return null;
    }

    private static int CalculateSearchScore(in PreparedQuery query, string candidate, int firstIndex, int matchLen, bool allWordsContiguous)
    {
        // Favor matches near a word boundary and matches whose characters are close together.
        const int matchLenWeightFactor = 2;
        var score = (100 * (query.Text.Length + 1) * matchLenWeightFactor) / (1 + firstIndex + (matchLenWeightFactor * (matchLen + 1)));

        if (candidate.Length - query.Text.Length < 5)
        {
            score += 20;
        }
        else if (candidate.Length - query.Text.Length < 10)
        {
            score += 10;
        }

        if (allWordsContiguous)
        {
            score += query.ContiguousBonus;
        }

#pragma warning disable CA1309 // Exact-match bonus uses the user's culture.
        if (string.Equals(query.Text, candidate, StringComparison.CurrentCultureIgnoreCase))
        {
            score += 10;
        }
#pragma warning restore CA1309

        return score;
    }

    private readonly struct PreparedQuery
    {
        public string Text { get; }

        public string[] Words { get; }

        public bool IgnoreCase { get; }

        public int ContiguousBonus { get; }

        public PreparedQuery(string query, MatchOption options)
        {
            Text = query.Trim();
            IgnoreCase = options?.IgnoreCase ?? true;
            Words = (IgnoreCase ? Text.ToUpperInvariant() : Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

            int count = 0;
            foreach (char c in Text)
            {
                if (!char.IsWhiteSpace(c))
                {
                    count++;
                }
            }

            const int threshold = 4;
            ContiguousBonus = count <= threshold ? count * 10 : (threshold * 10) + ((count - threshold) * 5);
        }
    }
}
