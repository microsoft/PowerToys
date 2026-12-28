// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

namespace Awake.PerformanceTests
{
    internal static class MannWhitney
    {
        /// <summary>
        /// Up to this many samples in both sets together the p-value is exact. With more of them
        /// the ways to hand out the ranks become more than a double counts without rounding.
        /// </summary>
        private const int ExactLimit = 56;

        /// <summary>
        /// Two-sided Mann-Whitney U test: the probability of seeing a difference at least this large
        /// between two sets of samples if they came from the same distribution. It assumes nothing
        /// about the shape of the distribution, which suits timings.
        /// </summary>
        /// <remarks>
        /// With few samples the probability is counted out: of all the ways the ranks could have
        /// fallen to the two sets, the share that separates them at least as far. That is exact, ties
        /// included, and it is what makes six samples a side enough to tell two builds apart. With
        /// more samples the normal approximation with tie and continuity corrections is used.
        /// </remarks>
        /// <returns>The p-value, or 1 when there are too few samples to tell.</returns>
        internal static double PValue(IReadOnlyList<double> first, IReadOnlyList<double> second)
        {
            int n1 = first.Count;
            int n2 = second.Count;
            if (n1 < 3 || n2 < 3)
            {
                return 1.0;
            }

            int total = n1 + n2;
            double[] values = new double[total];
            bool[] fromFirst = new bool[total];
            for (int i = 0; i < n1; i++)
            {
                values[i] = first[i];
                fromFirst[i] = true;
            }

            for (int i = 0; i < n2; i++)
            {
                values[n1 + i] = second[i];
            }

            Array.Sort(values, fromFirst);

            // Ranks are kept doubled, which makes the rank of tied values, the average of the
            // places they take, a whole number.
            int[] doubledRanks = new int[total];
            int doubledRankSumFirst = 0;
            double tieTerm = 0;
            int index = 0;
            while (index < total)
            {
                int end = index;
                while (end + 1 < total && values[end + 1] == values[index])
                {
                    end++;
                }

                int doubledRank = (index + 1) + (end + 1);
                int ties = end - index + 1;
                tieTerm += ((double)ties * ties * ties) - ties;
                for (int i = index; i <= end; i++)
                {
                    doubledRanks[i] = doubledRank;
                    if (fromFirst[i])
                    {
                        doubledRankSumFirst += doubledRank;
                    }
                }

                index = end + 1;
            }

            if (total <= ExactLimit)
            {
                return ExactPValue(doubledRanks, n1, doubledRankSumFirst);
            }

            double u1 = (doubledRankSumFirst / 2.0) - (n1 * (n1 + 1) / 2.0);
            double meanU = n1 * (double)n2 / 2.0;
            double variance = (n1 * (double)n2 / 12.0) * ((total + 1) - (tieTerm / (total * (double)(total - 1))));
            if (variance <= 0)
            {
                return 1.0;
            }

            double z = (Math.Abs(u1 - meanU) - 0.5) / Math.Sqrt(variance);
            if (z <= 0)
            {
                return 1.0;
            }

            return 2.0 * (1.0 - NormalCdf(z));
        }

        /// <summary>
        /// Tells whether sets of these sizes can be told apart at all: whether the p-value of two
        /// sets that do not overlap anywhere, the smallest there is, lies below the level.
        /// </summary>
        internal static bool CanTell(int firstCount, int secondCount, double level)
        {
            if (firstCount < 3 || secondCount < 3)
            {
                return false;
            }

            // Two of all the ways to hand out the ranks put one set entirely before the other.
            double ways = 1;
            for (int i = 1; i <= firstCount; i++)
            {
                ways = ways * (secondCount + i) / i;
                if (ways * level > 2)
                {
                    return true;
                }
            }

            return 2 / ways < level;
        }

        /// <summary>
        /// Counts the ways to give <paramref name="count"/> of the ranks to the first set, by the
        /// sum of those ranks, and returns the share of them whose sum lies at least as far from
        /// the middle as the sum observed.
        /// </summary>
        private static double ExactPValue(int[] doubledRanks, int count, int observedSum)
        {
            int total = doubledRanks.Length;
            int largestSum = total * (total + 1);

            // ways[k, s]: in how many ways k of the ranks seen so far add up to s.
            double[,] ways = new double[count + 1, largestSum + 1];
            ways[0, 0] = 1;
            int reach = 0;
            for (int seen = 0; seen < total; seen++)
            {
                int rank = doubledRanks[seen];
                reach += rank;
                for (int k = Math.Min(count, seen + 1); k >= 1; k--)
                {
                    for (int sum = reach; sum >= rank; sum--)
                    {
                        ways[k, sum] += ways[k - 1, sum - rank];
                    }
                }
            }

            // If chance alone handed out the ranks, the doubled sum would be this on average.
            int middle = count * (total + 1);
            int distance = Math.Abs(observedSum - middle);
            double atLeastAsFar = 0;
            double all = 0;
            for (int sum = 0; sum <= largestSum; sum++)
            {
                double number = ways[count, sum];
                all += number;
                if (Math.Abs(sum - middle) >= distance)
                {
                    atLeastAsFar += number;
                }
            }

            return atLeastAsFar / all;
        }

        private static double NormalCdf(double z)
        {
            return 0.5 * (1.0 + Erf(z / Math.Sqrt(2.0)));
        }

        /// <summary>The error function, by formula 7.1.26 of the Handbook of Mathematical Functions; absolute error below 1.5e-7.</summary>
        private static double Erf(double x)
        {
            double sign = x < 0 ? -1.0 : 1.0;
            x = Math.Abs(x);
            double t = 1.0 / (1.0 + (0.3275911 * x));
            double polynomial = ((((((((1.061405429 * t) - 1.453152027) * t) + 1.421413741) * t) - 0.284496736) * t) + 0.254829592) * t;
            return sign * (1.0 - (polynomial * Math.Exp(-x * x)));
        }
    }
}
