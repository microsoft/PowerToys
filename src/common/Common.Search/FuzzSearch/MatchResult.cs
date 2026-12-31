// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Common.Search.FuzzSearch;

public class MatchResult
{
    /// <summary>
    /// The raw calculated search score without any search precision filtering applied.
    /// </summary>
    private int _rawScore;

    public MatchResult(bool success, SearchPrecisionScore searchPrecision)
    {
        Success = success;
        SearchPrecision = searchPrecision;
    }

    public MatchResult(bool success, SearchPrecisionScore searchPrecision, List<int> matchData, int rawScore)
    {
        Success = success;
        SearchPrecision = searchPrecision;
        MatchData = matchData;
        RawScore = rawScore;
    }

    public bool Success { get; set; }

    /// <summary>
    /// Gets the final score of the match result with search precision filters applied.
    /// </summary>
    public int Score { get; private set; }

    public int RawScore
    {
        get => _rawScore;

        set
        {
            _rawScore = value;
            Score = FilterScore(_rawScore, SearchPrecision);
        }
    }

    /// <summary>
    /// Gets matched data to highlight.
    /// </summary>
    public List<int> MatchData { get; private set; } = new();

    public SearchPrecisionScore SearchPrecision { get; set; }

    public bool IsSearchPrecisionScoreMet()
    {
        return IsSearchPrecisionScoreMet(_rawScore, SearchPrecision);
    }

    internal static int FilterScore(int rawScore, SearchPrecisionScore precision)
    {
        return IsSearchPrecisionScoreMet(rawScore, precision) ? rawScore : 0;
    }

    private static bool IsSearchPrecisionScoreMet(int rawScore, SearchPrecisionScore precision)
    {
        return rawScore >= (int)precision;
    }
}
