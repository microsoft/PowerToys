// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

using Mages.Core;

namespace Microsoft.PowerToys.Run.Plugin.Calculator
{
    public partial class CalculateEngine
    {
        private readonly Engine _magesEngine = new Engine(new Configuration
        {
            Scope = new Dictionary<string, object>
            {
                { "e", Math.E }, // e is not contained in the default mages engine
            },
        });

        public const int RoundingDigits = 10;

        public enum TrigMode
        {
            Radians,
            Degrees,
            Gradians,
        }

        /// <summary>
        /// Interpret
        /// </summary>
        /// <param name="cultureInfo">Use CultureInfo.CurrentCulture if something is user facing</param>
        public CalculateResult Interpret(string input, CultureInfo cultureInfo, out string error)
        {
            error = default;

            if (!CalculateHelper.InputValid(input))
            {
                return default;
            }

            // check for division by zero
            // We check if the string contains a slash followed by space (optional) and zero. Whereas the zero must not be followed by a dot, comma, 'b', 'o' or 'x' as these indicate a number with decimal digits or a binary/octal/hexadecimal value respectively. The zero must also not be followed by other digits.
            if (DivisionByZeroRegex().IsMatch(input))
            {
                error = Properties.Resources.wox_plugin_calculator_division_by_zero;
                return default;
            }

            // mages has quirky log representation
            // mage has log == ln vs log10
            // Use regex replacements so optional whitespace between the function name and
            // '(' is handled correctly - "log (100)" must map to log10 just like "log(100)"
            // does. The negative lookahead prevents "log10" / "log2" from being touched.
            input = LogRegex().Replace(input, "log10(");
            input = LnRegex().Replace(input, "log(");

            input = CalculateHelper.FixHumanMultiplicationExpressions(input);

            // Get the user selected trigonometry unit
            TrigMode trigMode = Main.GetTrigMode();

            // Modify trig functions depending on angle unit setting
            input = CalculateHelper.UpdateTrigFunctions(input, trigMode);

            // Expand conversions between trig units
            input = CalculateHelper.ExpandTrigConversions(input, trigMode);

            // Mages reads "--" and "++" as decrement and increment, which would change the value of e.
            // Separate the signs so that they are read as plain plus and minus.
            input = RepeatedSignRegex().Replace(input, "$1 ");

            var result = _magesEngine.Interpret(input);

            // This could happen for some incorrect queries, like pi(2)
            if (result == null)
            {
                error = Properties.Resources.wox_plugin_calculator_expression_not_complete;
                return default;
            }

            result = TransformResult(result);
            if (result is string)
            {
                error = result as string;
                return default;
            }

            if (string.IsNullOrEmpty(result?.ToString()))
            {
                return default;
            }

            var decimalResult = result is double doubleResult
                ? ConvertToDecimal(doubleResult)
                : Convert.ToDecimal(result, cultureInfo);
            var roundedResult = Round(decimalResult);

            return new CalculateResult()
            {
                Result = decimalResult,
                RoundedResult = roundedResult,
            };
        }

        public static decimal Round(decimal value)
        {
            return Math.Round(value, RoundingDigits, MidpointRounding.AwayFromZero);
        }

        // Since .NET 11 a double converts to its exact decimal value (0.1 becomes 0.1000000000000000055511151231).
        // Rounding to 15 significant digits, which a double reliably holds, restores the previous results.
        // See https://learn.microsoft.com/dotnet/core/compatibility/core-libraries/11/decimal-biginteger-floating-point-conversions
        private static decimal ConvertToDecimal(double value)
        {
            // 2^96 is the first double that doesn't fit in a decimal.
            const double decimalLimit = 79228162514264337593543950336D;

            // NaN, infinities and out of range values can't be converted, so keep failing like the decimal conversion does.
            if (double.IsNaN(value) || Math.Abs(value) >= decimalLimit)
            {
                throw new OverflowException();
            }

            Span<char> text = stackalloc char[32];
            value.TryFormat(text, out int length, "G15", CultureInfo.InvariantCulture);
            var result = decimal.Parse(text[..length], NumberStyles.Float, CultureInfo.InvariantCulture);

            // A value too small for a decimal parses to a zero that keeps a scale of 28, which would display as 0.0000000000.
            return result == decimal.Zero ? decimal.Zero : result;
        }

        private static dynamic TransformResult(object result)
        {
            if (result.ToString() == "NaN")
            {
                return Properties.Resources.wox_plugin_calculator_not_a_number;
            }

            if (result is Function)
            {
                return Properties.Resources.wox_plugin_calculator_expression_not_complete;
            }

            if (result is double[,])
            {
                // '[10,10]' is interpreted as array by mages engine
                return Properties.Resources.wox_plugin_calculator_double_array_returned;
            }

            if (result is Complex)
            {
                return Properties.Resources.wox_plugin_calculator_complex_number_returned;
            }

            return result;
        }

        [GeneratedRegex("\\/\\s*0(?!(?:[,\\.0-9]|[box]0*[1-9a-f]))", RegexOptions.IgnoreCase)]
        private static partial Regex DivisionByZeroRegex();

        // Case-insensitive match for "log" not followed by a digit, then optional whitespace,
        // then '('. The negative lookahead protects "log2" and "log10". A new log variant
        // like "logb" must be handled explicitly.
        [GeneratedRegex("log(?![0-9])\\s*\\(", RegexOptions.IgnoreCase)]
        private static partial Regex LogRegex();

        [GeneratedRegex("ln\\s*\\(", RegexOptions.IgnoreCase)]
        private static partial Regex LnRegex();

        // Match a plus or minus that is directly followed by the same sign.
        [GeneratedRegex("([+-])(?=\\1)")]
        private static partial Regex RepeatedSignRegex();
    }
}
