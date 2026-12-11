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
            var options = new CliOptions();
            var cmd = new ImageResizerRootCommand();

            var parseResult = cmd.Parse(args);
            var errors = new List<string>(parseResult.Errors.Count + 1);

            foreach (var error in parseResult.Errors)
            {
                errors.Add(error.Message);
            }

            var validationArgs = ExpandTokensForValidation(args);
            var invalidBooleanOptions = new HashSet<System.CommandLine.Option>();
            AddInvalidBooleanValueErrors(validationArgs, cmd.Options, errors, invalidBooleanOptions);

            var files = parseResult.GetValue(cmd.FilesArgument);
            PopulateInputs(options, files);

            if (errors.Count > 0)
            {
                PopulateOptionValues(options, cmd, parseResult, invalidBooleanOptions);
                options.ParseErrors = new ReadOnlyCollection<string>(errors);
                return options;
            }

            if (rejectOptionLikeFiles)
            {
                AddOptionLikeFileErrors(validationArgs, parseResult, cmd.Options, options.Files, errors, invalidBooleanOptions);
            }

            PopulateOptionValues(options, cmd, parseResult, invalidBooleanOptions);

            if ((options.Width.HasValue || options.Height.HasValue) &&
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

        private static T GetValidOptionValue<T>(ParseResult parseResult, System.CommandLine.Option<T> option)
        {
            var optionResult = parseResult.GetResult(option);
            if (optionResult != null && optionResult.Errors.Any())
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
            IReadOnlyList<string> args,
            ParseResult parseResult,
            IEnumerable<System.CommandLine.Option> options,
            ICollection<string> files,
            ICollection<string> errors,
            ISet<System.CommandLine.Option> invalidBooleanOptions)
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

                optionLikeErrors.Add(string.Format(CultureInfo.InvariantCulture, Properties.Resources.CLI_ErrorUnknownOption, file));
            }

            optionLikeErrors.Reverse();
            foreach (var error in optionLikeErrors)
            {
                errors.Add(error);
            }

            AddInvalidBundleErrors(args, options, errors, invalidBooleanOptions);
        }

        private static bool LooksLikeOption(string value)
            => value?.Length > 1 && value[0] == '-';

        private static void AddInvalidBooleanValueErrors(
            IReadOnlyList<string> args,
            IEnumerable<System.CommandLine.Option> options,
            ICollection<string> errors,
            ISet<System.CommandLine.Option> invalidBooleanOptions)
        {
            ScanOptions(
                args,
                options,
                errors,
                invalidBooleanOptions,
                reportInvalidBooleanValues: true,
                reportInvalidBundles: false);
        }

        private static void AddInvalidBundleErrors(
            IReadOnlyList<string> args,
            IEnumerable<System.CommandLine.Option> options,
            ICollection<string> errors,
            ISet<System.CommandLine.Option> invalidBooleanOptions)
        {
            ScanOptions(
                args,
                options,
                errors,
                invalidBooleanOptions,
                reportInvalidBooleanValues: false,
                reportInvalidBundles: true);
        }

        private static void ScanOptions(
            IReadOnlyList<string> args,
            IEnumerable<System.CommandLine.Option> options,
            ICollection<string> errors,
            ISet<System.CommandLine.Option> invalidBooleanOptions,
            bool reportInvalidBooleanValues,
            bool reportInvalidBundles)
        {
            var aliasMap = options
                .SelectMany(option => option.Aliases.Prepend(option.Name).Select(alias => (Alias: alias, Option: option)))
                .ToDictionary(item => item.Alias, item => item.Option, StringComparer.Ordinal);
            var shortOptions = aliasMap
                .Where(item => item.Key.Length == 2 && item.Key[0] == '-' && item.Key[1] != '-')
                .ToDictionary(item => item.Key[1], item => item.Value);

            for (var argumentIndex = 0; argumentIndex < args.Count; argumentIndex++)
            {
                var arg = args[argumentIndex];
                if (arg == "--")
                {
                    break;
                }

                if (aliasMap.TryGetValue(arg, out var exactOption))
                {
                    if (exactOption.ValueType != typeof(bool) && CanConsumeNextArgument(args, argumentIndex, aliasMap))
                    {
                        argumentIndex++;
                    }

                    continue;
                }

                if (TrySplitSeparatedOption(arg, aliasMap, out var separatedOption, out var separatedValue))
                {
                    if (separatedOption.ValueType == typeof(bool))
                    {
                        // System.CommandLine 2.0 leaves an invalid attached boolean value (such as --replace=maybe
                        // or --replace=) unmatched so FilesArgument consumes it while the flag evaluates to true.
                        if (reportInvalidBooleanValues && !bool.TryParse(separatedValue, out _))
                        {
                            invalidBooleanOptions?.Add(separatedOption);
                            errors.Add(string.Format(CultureInfo.InvariantCulture, Properties.Resources.CLI_ErrorInvalidEnumValue, separatedValue, separatedOption.Name));
                        }
                    }
                    else if (separatedValue.Length == 0 && CanConsumeNextArgument(args, argumentIndex, aliasMap))
                    {
                        argumentIndex++;
                    }

                    continue;
                }

                if (arg.StartsWith("--", StringComparison.Ordinal) || arg.StartsWith('/'))
                {
                    continue;
                }

                if (arg.Length <= 2 || arg[0] != '-' || arg[1] == '-')
                {
                    continue;
                }

                List<System.CommandLine.Option> bundleBooleanOptions = null;
                for (var index = 1; index < arg.Length; index++)
                {
                    if (!shortOptions.TryGetValue(arg[index], out var option))
                    {
                        if (bundleBooleanOptions != null && reportInvalidBundles)
                        {
                            invalidBooleanOptions?.UnionWith(bundleBooleanOptions);
                            errors.Add(string.Format(CultureInfo.InvariantCulture, Properties.Resources.CLI_ErrorUnknownOption, arg));
                        }

                        break;
                    }

                    if (option.ValueType != typeof(bool))
                    {
                        var attachedValue = arg.Substring(index + 1);
                        if (attachedValue.Length == 0 && CanConsumeNextArgument(args, argumentIndex, aliasMap))
                        {
                            argumentIndex++;
                        }

                        // The remainder, when present, is the attached value for this option.
                        break;
                    }

                    bundleBooleanOptions ??= new List<System.CommandLine.Option>();
                    bundleBooleanOptions.Add(option);
                    if (index + 1 < arg.Length && (arg[index + 1] == '=' || arg[index + 1] == ':'))
                    {
                        var attachedBoolValue = arg.Substring(index + 2);
                        if (reportInvalidBooleanValues && !bool.TryParse(attachedBoolValue, out _))
                        {
                            invalidBooleanOptions?.Add(option);
                            errors.Add(string.Format(CultureInfo.InvariantCulture, Properties.Resources.CLI_ErrorInvalidEnumValue, attachedBoolValue, option.Name));
                        }

                        break;
                    }

                    if (bool.TryParse(arg.AsSpan(index + 1), out _))
                    {
                        // System.CommandLine accepts an explicit boolean value attached to a
                        // short option (for example, -rtrue). The value consumes the remainder.
                        break;
                    }
                }
            }
        }

        private static bool CanConsumeNextArgument(
            IReadOnlyList<string> args,
            int argumentIndex,
            Dictionary<string, System.CommandLine.Option> aliasMap)
        {
            if (argumentIndex + 1 >= args.Count)
            {
                return false;
            }

            // System.CommandLine 2.0 does not consume "--", a known option alias, or a known option with an
            // attached "=" or ":" separator as the argument to a preceding option.
            var nextArg = args[argumentIndex + 1];
            return nextArg != "--" &&
                   !aliasMap.ContainsKey(nextArg) &&
                   !TrySplitSeparatedOption(nextArg, aliasMap, out _, out _);
        }

        private static bool TrySplitSeparatedOption(
            string arg,
            Dictionary<string, System.CommandLine.Option> aliasMap,
            out System.CommandLine.Option option,
            out string attachedValue)
        {
            foreach (var (alias, candidate) in aliasMap)
            {
                if (arg.Length > alias.Length &&
                    arg.StartsWith(alias, StringComparison.Ordinal) &&
                    (arg[alias.Length] == '=' || arg[alias.Length] == ':'))
                {
                    option = candidate;
                    attachedValue = arg.Substring(alias.Length + 1);
                    return true;
                }
            }

            option = null;
            attachedValue = null;
            return false;
        }

        private static IReadOnlyList<string> ExpandTokensForValidation(string[] args)
        {
            var tokenizerCommand = new System.CommandLine.RootCommand();

            // Without built-in options, only response files expand; tokens such as "-h100" stay intact.
            tokenizerCommand.Options.Clear();
            tokenizerCommand.Directives.Clear();
            var tokenizerArgument = new System.CommandLine.Argument<string[]>("tokens")
            {
                Arity = System.CommandLine.ArgumentArity.ZeroOrMore,
            };
            tokenizerCommand.Arguments.Add(tokenizerArgument);

            return tokenizerCommand
                .Parse(args)
                .Tokens
                .Select(token => token.Type == TokenType.DoubleDash ? "--" : token.Value)
                .ToList();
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
    }
}
