// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using System.Linq;
using ImageResizer.Cli.Commands;
using ImageResizer.Helpers;

#pragma warning disable SA1649 // File name should match first type name
#pragma warning disable SA1402 // File may only contain a single type

namespace ImageResizer.Models
{
    /// <summary>
    /// Represents the command-line options for ImageResizer CLI mode.
    /// </summary>
    public class CliOptions
    {
        public bool ShowHelp { get; set; }

        public bool ShowConfig { get; set; }

        public string DestinationDirectory { get; set; }

        public double? Width { get; set; }

        public double? Height { get; set; }

        public ResizeUnit? Unit { get; set; }

        public ResizeFit? Fit { get; set; }

        public int? SizeIndex { get; set; }

        public bool? ShrinkOnly { get; set; }

        public bool? Replace { get; set; }

        public bool? IgnoreOrientation { get; set; }

        public bool? RemoveMetadata { get; set; }

        public int? JpegQualityLevel { get; set; }

        public bool? KeepDateModified { get; set; }

        public string FileName { get; set; }

        public bool? ProgressLines { get; set; }

        public ICollection<string> Files { get; } = new List<string>();

        public string PipeName { get; set; }

        public IReadOnlyList<string> ParseErrors { get; private set; } = [];

        public static CliOptions Parse(string[] args)
            => ParseCore(args, rejectOptionLikeFiles: false);

        internal static CliOptions ParseForCli(string[] args)
            => ParseCore(args, rejectOptionLikeFiles: true);

        private static CliOptions ParseCore(string[] args, bool rejectOptionLikeFiles)
        {
            ArgumentNullException.ThrowIfNull(args);

            var options = new CliOptions();
            var cmd = new ImageResizerRootCommand();

            // Prepend the root command name so System.CommandLine's FirstArgumentIsRootCommand always
            // consumes this synthetic token rather than treating a user argument or response file whose
            // file name matches RootCommand.ExecutableName as the root command.
            string[] parseArgs = [cmd.Name, .. args];

            var defaultReplacer = new ParserConfiguration().ResponseFileTokenReplacer;
            Queue<RecordedResponseFile> recordedResponseFiles = null;
            var parseConfiguration = new ParserConfiguration
            {
                ResponseFileTokenReplacer = defaultReplacer == null
                    ? null
                    : (string tokenToReplace, out IReadOnlyList<string> replacementTokens, out string errorMessage) =>
                    {
                        var succeeded = defaultReplacer(tokenToReplace, out replacementTokens, out errorMessage);
                        recordedResponseFiles ??= new Queue<RecordedResponseFile>();
                        recordedResponseFiles.Enqueue(new RecordedResponseFile(succeeded, replacementTokens, errorMessage));
                        return succeeded;
                    },
            };

            var parseResult = cmd.Parse(parseArgs, parseConfiguration);
            var errors = new List<string>(parseResult.Errors.Count + 1);

            foreach (var error in parseResult.Errors)
            {
                errors.Add(error.Message);
            }

            var validationTokens = ExpandTokensForValidation(parseArgs, recordedResponseFiles);
            var scanResult = ScanOptions(validationTokens, cmd.Options, includeInvalidBundles: rejectOptionLikeFiles);
            var invalidBooleanOptions = new HashSet<System.CommandLine.Option>(scanResult.InvalidBooleanOptions);
            errors.AddRange(scanResult.InvalidBooleanErrors);

            var files = parseResult.GetValue(cmd.FilesArgument);
            PopulateInputs(options, files);

            if (rejectOptionLikeFiles)
            {
                AddOptionLikeFileErrors(parseResult, options.Files, scanResult.InvalidOptionRemainders, errors);
                invalidBooleanOptions.UnionWith(scanResult.InvalidBundleBooleanOptions);
                errors.AddRange(scanResult.InvalidBundleErrors);
            }

            PopulateOptionValues(options, cmd, parseResult, invalidBooleanOptions);

            var hasDimensionParseError =
                HasOptionErrors(parseResult, cmd.WidthOption) ||
                HasOptionErrors(parseResult, cmd.HeightOption);

            if (!hasDimensionParseError &&
                (options.Width.HasValue || options.Height.HasValue) &&
                (options.Width ?? 0) == 0 &&
                (options.Height ?? 0) == 0)
            {
                errors.Add(Properties.Resources.CLI_ErrorZeroDimensions);
            }

            if (errors.Count > 0)
            {
                options.ParseErrors = new ReadOnlyCollection<string>(errors);
            }

            return options;
        }

        private static void PopulateOptionValues(
            CliOptions options,
            ImageResizerRootCommand command,
            ParseResult parseResult,
            ISet<System.CommandLine.Option> invalidBooleanOptions)
        {
            options.ShowHelp = !invalidBooleanOptions.Contains(command.HelpOption) && GetValidOptionValue(parseResult, command.HelpOption);
            options.ShowConfig = !invalidBooleanOptions.Contains(command.ShowConfigOption) && GetValidOptionValue(parseResult, command.ShowConfigOption);
            options.DestinationDirectory = GetValidOptionValue(parseResult, command.DestinationOption);
            options.Width = GetValidOptionValue(parseResult, command.WidthOption);
            options.Height = GetValidOptionValue(parseResult, command.HeightOption);
            options.Unit = GetValidOptionValue(parseResult, command.UnitOption);
            options.Fit = GetValidOptionValue(parseResult, command.FitOption);
            options.SizeIndex = GetValidOptionValue(parseResult, command.SizeOption);

            options.ShrinkOnly = GetExplicitBoolOptionValue(parseResult, command.ShrinkOnlyOption, invalidBooleanOptions);
            options.Replace = GetExplicitBoolOptionValue(parseResult, command.ReplaceOption, invalidBooleanOptions);
            options.IgnoreOrientation = GetExplicitBoolOptionValue(parseResult, command.IgnoreOrientationOption, invalidBooleanOptions);
            options.RemoveMetadata = GetExplicitBoolOptionValue(parseResult, command.RemoveMetadataOption, invalidBooleanOptions);
            options.KeepDateModified = GetExplicitBoolOptionValue(parseResult, command.KeepDateModifiedOption, invalidBooleanOptions);
            options.ProgressLines = GetExplicitBoolOptionValue(parseResult, command.ProgressLinesOption, invalidBooleanOptions);

            options.JpegQualityLevel = GetValidOptionValue(parseResult, command.QualityOption);
            options.FileName = GetValidOptionValue(parseResult, command.FileNameOption);
        }

        private static bool? GetExplicitBoolOptionValue(
            ParseResult parseResult,
            System.CommandLine.Option<bool> option,
            ISet<System.CommandLine.Option> invalidBooleanOptions)
        {
            if (invalidBooleanOptions.Contains(option))
            {
                return null;
            }

            var optionResult = parseResult.GetResult(option);

            // System.CommandLine 2.0 produces an implicit result with value false for omitted Option<bool>.
            if (optionResult is not { Implicit: false } || optionResult.Errors.Any())
            {
                return null;
            }

            try
            {
                return parseResult.GetValue(option);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static bool HasOptionErrors(ParseResult parseResult, System.CommandLine.Option option)
        {
            var optionResult = parseResult.GetResult(option);
            return optionResult != null && optionResult.Errors.Any();
        }

        private static T GetValidOptionValue<T>(ParseResult parseResult, System.CommandLine.Option<T> option)
        {
            if (HasOptionErrors(parseResult, option))
            {
                return default;
            }

            try
            {
                return parseResult.GetValue(option);
            }
            catch (InvalidOperationException)
            {
                return default;
            }
        }

        private static void AddOptionLikeFileErrors(
            ParseResult parseResult,
            ICollection<string> files,
            Dictionary<string, int> invalidOptionRemainders,
            ICollection<string> errors)
        {
            var escapedCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var afterEndOfOptions = false;
            foreach (var token in parseResult.Tokens)
            {
                if (!afterEndOfOptions && token.Type == TokenType.DoubleDash)
                {
                    afterEndOfOptions = true;
                    continue;
                }

                if (afterEndOfOptions && LooksLikeOption(token.Value))
                {
                    escapedCounts.TryGetValue(token.Value, out var count);
                    escapedCounts[token.Value] = count + 1;
                }
            }

            var remainingOptionRemainders = invalidOptionRemainders.Count > 0
                ? new Dictionary<string, int>(invalidOptionRemainders, StringComparer.Ordinal)
                : null;

            var optionLikeErrors = new List<string>();
            foreach (var file in files.Reverse())
            {
                if (!LooksLikeOption(file))
                {
                    continue;
                }

                if (escapedCounts.TryGetValue(file, out var count) && count > 0)
                {
                    escapedCounts[file] = count - 1;
                    continue;
                }

                if (remainingOptionRemainders != null &&
                    remainingOptionRemainders.TryGetValue(file, out var remainderCount) &&
                    remainderCount > 0)
                {
                    remainingOptionRemainders[file] = remainderCount - 1;
                    continue;
                }

                optionLikeErrors.Add(string.Format(CultureInfo.InvariantCulture, Properties.Resources.CLI_ErrorUnknownOption, file));
            }

            optionLikeErrors.Reverse();
            foreach (var error in optionLikeErrors)
            {
                errors.Add(error);
            }
        }

        private static bool LooksLikeOption(string value)
            => value?.Length > 1 && value[0] == '-';

        private static void RecordOptionLikeRemainder(Dictionary<string, int> remainders, string remainder)
        {
            if (LooksLikeOption(remainder))
            {
                remainders.TryGetValue(remainder, out var count);
                remainders[remainder] = count + 1;
            }
        }

        private static OptionScanResult ScanOptions(
            IReadOnlyList<Token> tokens,
            IEnumerable<System.CommandLine.Option> options,
            bool includeInvalidBundles)
        {
            var result = new OptionScanResult();
            var aliasMap = options
                .SelectMany(option => option.Aliases.Prepend(option.Name).Select(alias => (Alias: alias, Option: option)))
                .ToDictionary(item => item.Alias, item => item.Option, StringComparer.Ordinal);
            var shortOptions = aliasMap
                .Where(item => item.Key.Length == 2 && item.Key[0] == '-' && item.Key[1] != '-')
                .ToDictionary(item => item.Key[1], item => item.Value);

            var previousTokenWasGreedyOption = false;

            foreach (var token in tokens)
            {
                if (token.Type == TokenType.DoubleDash)
                {
                    break;
                }

                if (token.Type == TokenType.Directive)
                {
                    continue;
                }

                var arg = token.Value;

                // Mirror System.CommandLine 2.0's StringExtensions.Tokenize branch order:
                // 1) Exact known option alias: consumed as OptionArgument when preceded by a greedy option.
                if (aliasMap.TryGetValue(arg, out var exactOption))
                {
                    previousTokenWasGreedyOption = !previousTokenWasGreedyOption && IsGreedyOption(exactOption);
                    continue;
                }

                // 2) Separated known option (alias=value / alias:value / alias= / alias:):
                // System.CommandLine 2.0 never consumes this as the preceding greedy option's argument.
                if (TrySplitSeparatedOption(arg, aliasMap, out var separatedOption, out var separatedValue))
                {
                    if (separatedOption.ValueType == typeof(bool))
                    {
                        // System.CommandLine 2.0 leaves an invalid attached boolean value (such as --replace=maybe
                        // or --replace=) unmatched so FilesArgument consumes it while the flag evaluates to true.
                        if (!bool.TryParse(separatedValue, out _))
                        {
                            result.InvalidBooleanOptions.Add(separatedOption);
                            result.InvalidBooleanErrors.Add(string.Format(CultureInfo.InvariantCulture, Properties.Resources.CLI_ErrorInvalidEnumValue, separatedValue, separatedOption.Name));
                            RecordOptionLikeRemainder(result.InvalidOptionRemainders, separatedValue);
                        }

                        previousTokenWasGreedyOption = false;
                    }
                    else
                    {
                        // When the attached value is empty (e.g., --filename= or -n=), System.CommandLine 2.0
                        // omits the argument token so a greedy option still consumes the next token.
                        previousTokenWasGreedyOption = separatedValue.Length == 0 && IsGreedyOption(separatedOption);
                    }

                    continue;
                }

                // 3) POSIX short-option unbundling: disabled when preceded by a greedy option.
                if (previousTokenWasGreedyOption || !CanBeUnbundled(arg))
                {
                    previousTokenWasGreedyOption = false;
                    continue;
                }

                List<System.CommandLine.Option> bundleBooleanOptions = null;
                System.CommandLine.Option lastBooleanOption = null;
                var bundleEndsWithGreedyOption = false;

                for (var index = 1; index < arg.Length; index++)
                {
                    if (arg[index] == '=' || arg[index] == ':')
                    {
                        var attachedValue = arg.Substring(index + 1);
                        if (lastBooleanOption != null)
                        {
                            if (!bool.TryParse(attachedValue, out _))
                            {
                                result.InvalidBooleanOptions.Add(lastBooleanOption);
                                result.InvalidBooleanErrors.Add(string.Format(CultureInfo.InvariantCulture, Properties.Resources.CLI_ErrorInvalidEnumValue, attachedValue, lastBooleanOption.Name));
                                RecordOptionLikeRemainder(result.InvalidOptionRemainders, attachedValue);
                            }
                        }
                        else if (includeInvalidBundles)
                        {
                            // System.CommandLine's TryUnbundle strips a leading "-=" or "-:" prefix at index 1
                            // and emits the remainder as an argument token; reject the unescaped token in CLI mode.
                            result.InvalidBundleErrors.Add(string.Format(CultureInfo.InvariantCulture, Properties.Resources.CLI_ErrorUnknownOption, arg));
                            RecordOptionLikeRemainder(result.InvalidOptionRemainders, attachedValue);
                        }

                        break;
                    }

                    if (!shortOptions.TryGetValue(arg[index], out var option))
                    {
                        if (lastBooleanOption != null &&
                            includeInvalidBundles &&
                            !bool.TryParse(arg.AsSpan(index), out _))
                        {
                            result.InvalidBundleBooleanOptions.UnionWith(bundleBooleanOptions);
                            result.InvalidBundleErrors.Add(string.Format(CultureInfo.InvariantCulture, Properties.Resources.CLI_ErrorUnknownOption, arg));
                            RecordOptionLikeRemainder(result.InvalidOptionRemainders, arg.Substring(index));
                        }

                        break;
                    }

                    if (IsGreedyOption(option))
                    {
                        // System.CommandLine's TryUnbundle attaches any remaining characters (even empty after '=' or ':')
                        // as the argument token; only a greedy option at the end of the bundle expects the next token.
                        bundleEndsWithGreedyOption = index == arg.Length - 1;
                        break;
                    }

                    if (option.ValueType == typeof(bool))
                    {
                        bundleBooleanOptions ??= new List<System.CommandLine.Option>();
                        bundleBooleanOptions.Add(option);
                        lastBooleanOption = option;
                    }
                    else
                    {
                        lastBooleanOption = null;
                    }
                }

                previousTokenWasGreedyOption = bundleEndsWithGreedyOption;
            }

            return result;
        }

        private static bool IsGreedyOption(System.CommandLine.Option option)
            => option.Arity.MinimumNumberOfValues > 0 && option.ValueType != typeof(bool);

        private static bool CanBeUnbundled(string arg)
            => arg.Length > 2 && arg[0] == '-' && arg[1] != '-' && arg[2] != ':' && arg[2] != '=';

        private static bool TrySplitSeparatedOption(
            string arg,
            Dictionary<string, System.CommandLine.Option> aliasMap,
            out System.CommandLine.Option option,
            out string attachedValue)
        {
            var separatorIndex = arg.AsSpan().IndexOfAny(':', '=');
            if (separatorIndex > 0 && aliasMap.TryGetValue(arg.Substring(0, separatorIndex), out option))
            {
                attachedValue = arg.Substring(separatorIndex + 1);
                return true;
            }

            option = null;
            attachedValue = null;
            return false;
        }

        private static IReadOnlyList<Token> ExpandTokensForValidation(
            string[] args,
            Queue<RecordedResponseFile> recordedResponseFiles)
        {
            var tokenizerCommand = new System.CommandLine.RootCommand();

            // Without built-in options and with POSIX bundling disabled, only response files,
            // directives, and "--" are interpreted; tokens such as "-h100" and "-=--" stay intact.
            tokenizerCommand.Options.Clear();
            tokenizerCommand.Directives.Clear();
            var tokenizerArgument = new System.CommandLine.Argument<string[]>("tokens")
            {
                Arity = System.CommandLine.ArgumentArity.ZeroOrMore,
            };
            tokenizerCommand.Arguments.Add(tokenizerArgument);

            var configuration = new ParserConfiguration
            {
                EnablePosixBundling = false,
                ResponseFileTokenReplacer = recordedResponseFiles == null
                    ? null
                    : (string _, out IReadOnlyList<string> replacementTokens, out string errorMessage) =>
                    {
                        if (recordedResponseFiles.Count > 0)
                        {
                            var recorded = recordedResponseFiles.Dequeue();
                            replacementTokens = recorded.ReplacementTokens;
                            errorMessage = recorded.ErrorMessage;
                            return recorded.Succeeded;
                        }

                        replacementTokens = null;
                        errorMessage = null;
                        return false;
                    },
            };

            return tokenizerCommand.Parse(args, configuration).Tokens;
        }

        private static void PopulateInputs(CliOptions options, string[] files)
        {
            if (files == null)
            {
                return;
            }

            const string pipeNamePrefix = "\\\\.\\pipe\\";
            foreach (var file in files)
            {
                if (file.StartsWith(pipeNamePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    options.PipeName = file.Substring(pipeNamePrefix.Length);
                }
                else
                {
                    options.Files.Add(file);
                }
            }
        }

        public static void PrintConfig(ImageResizer.Properties.Settings settings)
        {
            var getString = ResourceLoaderInstance.GetString;
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.WriteLine(getString("CLI_ConfigTitle"));
            Console.WriteLine();
            Console.WriteLine(getString("CLI_ConfigGeneralSettings"));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigShrinkOnly"), settings.ShrinkOnly));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigReplaceOriginal"), settings.Replace));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigIgnoreOrientation"), settings.IgnoreOrientation));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigRemoveMetadata"), settings.RemoveMetadata));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigKeepDateModified"), settings.KeepDateModified));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigJpegQuality"), settings.JpegQualityLevel));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigPngInterlace"), settings.PngInterlaceOption));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigTiffCompress"), settings.TiffCompressOption));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigFilenameFormat"), settings.FileName));
            Console.WriteLine();
            Console.WriteLine(getString("CLI_ConfigCustomSize"));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigWidth"), settings.CustomSize.Width, settings.CustomSize.Unit));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigHeight"), settings.CustomSize.Height, settings.CustomSize.Unit));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigFitMode"), settings.CustomSize.Fit));
            Console.WriteLine();
            Console.WriteLine(getString("CLI_ConfigPresetSizes"));
            for (int i = 0; i < settings.Sizes.Count; i++)
            {
                var size = settings.Sizes[i];
                var selected = i == settings.SelectedSizeIndex ? "*" : " ";
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigPresetSizeFormat"), i, selected, size.Name, size.Width, size.Height, size.Unit, size.Fit));
            }

            if (settings.SelectedSizeIndex >= settings.Sizes.Count)
            {
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, getString("CLI_ConfigCustomSelected"), settings.CustomSize.Width, settings.CustomSize.Height, settings.CustomSize.Unit, settings.CustomSize.Fit));
            }
        }

        public static void PrintUsage()
        {
            var getString = ResourceLoaderInstance.GetString;
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.WriteLine(getString("CLI_UsageTitle"));
            Console.WriteLine();

            var cmd = new ImageResizerRootCommand();

            Console.WriteLine(getString("CLI_UsageLine"));
            Console.WriteLine();

            Console.WriteLine(getString("CLI_UsageOptions"));
            foreach (var option in cmd.Options)
            {
                var aliases = string.Join(", ", option.Aliases.Prepend(option.Name));
                var description = option.Description ?? string.Empty;
                Console.WriteLine($"  {aliases,-30} {description}");
            }

            Console.WriteLine();
            Console.WriteLine(getString("CLI_UsageExamples"));
            Console.WriteLine(getString("CLI_UsageExampleHelp"));
            Console.WriteLine(getString("CLI_UsageExampleDimensions"));
            Console.WriteLine(getString("CLI_UsageExamplePercent"));
            Console.WriteLine(getString("CLI_UsageExamplePreset"));
        }

        private readonly struct RecordedResponseFile
        {
            public RecordedResponseFile(bool succeeded, IReadOnlyList<string> replacementTokens, string errorMessage)
            {
                Succeeded = succeeded;
                ReplacementTokens = replacementTokens;
                ErrorMessage = errorMessage;
            }

            public bool Succeeded { get; }

            public IReadOnlyList<string> ReplacementTokens { get; }

            public string ErrorMessage { get; }
        }

        private sealed class OptionScanResult
        {
            public HashSet<System.CommandLine.Option> InvalidBooleanOptions { get; } = new HashSet<System.CommandLine.Option>();

            public List<string> InvalidBooleanErrors { get; } = new List<string>();

            public HashSet<System.CommandLine.Option> InvalidBundleBooleanOptions { get; } = new HashSet<System.CommandLine.Option>();

            public List<string> InvalidBundleErrors { get; } = new List<string>();

            public Dictionary<string, int> InvalidOptionRemainders { get; } = new Dictionary<string, int>(StringComparer.Ordinal);
        }
    }
}
