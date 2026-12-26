// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using AdvancedPaste.Helpers;
using AdvancedPaste.Models;
using AdvancedPaste.Services;
using AdvancedPaste.Settings;
using Microsoft.PowerToys.Settings.UI.Library;
using Windows.ApplicationModel.DataTransfer;

namespace AdvancedPaste.Cli;

internal sealed class AdvancedPasteRuntime(
    IPasteFormatExecutor executor,
    IUserSettings settings,
    Func<bool>? isAdvancedPasteEnabled = null,
    Func<PasteAIProviderDefinition, bool>? isProviderAllowed = null) : IAdvancedPasteRuntime
{
    internal static readonly IReadOnlyDictionary<string, PasteFormats> BuiltInActions =
        new Dictionary<string, PasteFormats>(StringComparer.OrdinalIgnoreCase)
        {
            ["plain-text"] = PasteFormats.PlainText,
            ["single-line"] = PasteFormats.SingleLine,
            ["markdown"] = PasteFormats.Markdown,
            ["json"] = PasteFormats.Json,
            ["fix-spelling-and-grammar"] = PasteFormats.FixSpellingAndGrammar,
            ["image-to-text"] = PasteFormats.ImageToText,
            ["paste-as-txt-file"] = PasteFormats.PasteAsTxtFile,
            ["paste-as-png-file"] = PasteFormats.PasteAsPngFile,
            ["paste-as-jpg-file"] = PasteFormats.PasteAsJpgFile,
            ["paste-as-html-file"] = PasteFormats.PasteAsHtmlFile,
            ["transcode-to-mp3"] = PasteFormats.TranscodeToMp3,
            ["transcode-to-mp4"] = PasteFormats.TranscodeToMp4,
        };

    private readonly IPasteFormatExecutor _executor = executor;
    private readonly IUserSettings _settings = settings;
    private readonly Func<bool> _isAdvancedPasteEnabled = isAdvancedPasteEnabled ?? (() => AdvancedPastePolicy.IsAdvancedPasteEnabled);
    private readonly Func<PasteAIProviderDefinition, bool> _isProviderAllowed = isProviderAllowed ?? AdvancedPastePolicy.IsProviderAllowed;

    public bool IsEnabled => _isAdvancedPasteEnabled();

    public IReadOnlyList<CliActionDescriptor> GetActions()
        => GetBuiltInActions()
            .Concat(_settings.CustomActions.Select(action => new CliActionDescriptor(
                action.Name, "custom", action.Id, RequiresPrompt: false, Description: "Run this saved AI prompt using its configured provider, unless --provider overrides it.")))
            .ToArray();

    internal static IReadOnlyList<CliActionDescriptor> GetBuiltInActions()
        => BuiltInActions.Keys
            .Select(name => new CliActionDescriptor(name, "built-in", null, RequiresPrompt: false, Description: GetBuiltInActionDescription(name)))
            .Append(new CliActionDescriptor(
                "paste-with-ai", "built-in", null, RequiresPrompt: true, Description: "Follow --prompt instructions using a configured AI provider; Advanced AI may combine tools."))
            .ToArray();

    private static string GetBuiltInActionDescription(string name) => name switch
    {
        "plain-text" => "Remove formatting and return plain text.",
        "single-line" => "Join lines with single spaces and trim leading and trailing whitespace.",
        "markdown" => "Convert HTML content to Markdown; plain text passes through.",
        "json" => "Convert CSV, XML, or INI to JSON; existing JSON passes through; other text becomes an array of lines.",
        "fix-spelling-and-grammar" => "Correct text using a configured AI provider.",
        "image-to-text" => "Extract text from an image using Windows OCR; no AI provider needed.",
        "paste-as-txt-file" => "Generate a TXT file from text; use --output or clipboard output.",
        "paste-as-png-file" => "Generate a PNG file from an image; use --output or clipboard output.",
        "paste-as-jpg-file" => "Generate a JPG file from an image using the JPEG quality from Settings; use --output or clipboard output.",
        "paste-as-html-file" => "Generate an HTML file from HTML content; use --output or clipboard output.",
        "transcode-to-mp3" => "Convert audio/video to an MP3 file; use --output or clipboard output.",
        "transcode-to-mp4" => "Convert media to an MP4 file; use --output or clipboard output.",
        _ => throw new ArgumentException("Unsupported built-in action.", nameof(name)),
    };

    public IReadOnlyList<CliProviderDescriptor> GetProviders()
    {
        var configuration = _settings.PasteAIConfiguration;
        var defaultProvider = configuration?.ActiveProvider ?? configuration?.Providers?.FirstOrDefault();
        return configuration?.Providers?
            .Select(provider => new CliProviderDescriptor(
                provider.Id,
                provider.DisplayName,
                provider.ServiceType,
                provider.ModelName,
                string.Equals(provider.Id, defaultProvider?.Id, StringComparison.OrdinalIgnoreCase),
                _isProviderAllowed(provider)))
            .ToArray() ?? [];
    }

    public async Task<DataPackage> ExecuteAsync(CliActionRequest request, DataPackageView input, CancellationToken cancellationToken, IProgress<double>? progress = null)
    {
        if (!IsEnabled)
        {
            throw new CliPolicyDisabledException();
        }

        var formats = await input.GetAvailableFormatsAsync();
        var pasteFormat = ResolvePasteFormat(request, formats);
        if (!pasteFormat.IsEnabled)
        {
            throw new CliActionUnavailableException("The selected action does not support the supplied input or its configured AI provider is unavailable.");
        }

        return await _executor.ExecutePasteFormatAsync(pasteFormat, input, PasteActionSource.CommandLine, cancellationToken, progress);
    }

    private PasteFormat ResolvePasteFormat(CliActionRequest request, ClipboardFormat formats)
    {
        if (!string.IsNullOrWhiteSpace(request.CustomAction))
        {
            EnsureAIEnabled();
            var customAction = ResolveCustomAction(request.CustomAction);
            var providerId = string.IsNullOrWhiteSpace(request.ProviderId)
                ? ResolveSavedProviderId(customAction.ProviderId)
                : ResolveProviderId(request.ProviderId);
            EnsureProviderAllowed(providerId);
            return PasteFormat.CreateCustomAIFormat(
                GetCustomAIFormat(providerId),
                customAction.Name,
                customAction.Prompt,
                isSavedQuery: true,
                formats,
                isAIServiceEnabled: true,
                providerId);
        }

        if (string.Equals(request.Action, "paste-with-ai", StringComparison.OrdinalIgnoreCase))
        {
            EnsureAIEnabled();
            var providerId = ResolveProviderId(request.ProviderId);
            EnsureProviderAllowed(providerId);
            return PasteFormat.CreateCustomAIFormat(
                GetCustomAIFormat(providerId),
                "Command line prompt",
                request.Prompt ?? string.Empty,
                isSavedQuery: false,
                formats,
                isAIServiceEnabled: true,
                providerId);
        }

        if (!BuiltInActions.TryGetValue(request.Action ?? string.Empty, out var format))
        {
            throw new CliActionResolutionException("Unsupported action.");
        }

        var builtInProviderId = format == PasteFormats.FixSpellingAndGrammar
            ? string.IsNullOrWhiteSpace(request.ProviderId)
                ? ResolveSavedProviderId(_settings.FixSpellingAndGrammarProviderId)
                : ResolveProviderId(request.ProviderId)
            : request.ProviderId;
        if (PasteFormat.MetadataDict[format].RequiresAIService)
        {
            EnsureAIEnabled();
            EnsureProviderAllowed(builtInProviderId);
        }

        return PasteFormat.CreateStandardFormat(format, formats, isAIServiceEnabled: true, resourceLoader: value => value, builtInProviderId);
    }

    private void EnsureAIEnabled()
    {
        if (!_settings.IsAIEnabled)
        {
            throw new CliActionUnavailableException("AI actions are disabled in Advanced Paste settings.");
        }
    }

    private string? ResolveProviderId(string? providerId)
    {
        if (!string.IsNullOrWhiteSpace(providerId))
        {
            return _settings.PasteAIConfiguration?.Providers?
                .FirstOrDefault(provider => string.Equals(provider.Id, providerId, StringComparison.OrdinalIgnoreCase))?.Id
                ?? throw new CliActionResolutionException("Unknown AI provider ID. Run 'providers list' to find configured IDs.");
        }

        var configuration = _settings.PasteAIConfiguration;
        if (_settings.IsAIEnabled &&
            AdvancedAIProviderResolver.TryResolveAdvancedProvider(configuration, providerIdOverride: null, out var advancedProvider))
        {
            return advancedProvider.Id;
        }

        return configuration?.ActiveProvider?.Id ?? configuration?.Providers?.FirstOrDefault()?.Id;
    }

    private string? ResolveSavedProviderId(string? providerId)
    {
        var configuredProvider = _settings.PasteAIConfiguration?.Providers?
            .FirstOrDefault(candidate => string.Equals(candidate.Id, providerId, StringComparison.OrdinalIgnoreCase));
        return configuredProvider?.Id ?? ResolveProviderId(providerId: null);
    }

    private AdvancedPasteCustomAction ResolveCustomAction(string value)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
        {
            var action = _settings.CustomActions.FirstOrDefault(candidate => candidate.Id == id);
            if (action is not null)
            {
                return action;
            }
        }

        var matches = _settings.CustomActions
            .Where(candidate => string.Equals(candidate.Name, value, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return matches.Length switch
        {
            0 => throw new CliActionResolutionException($"Custom action '{value}' was not found."),
            1 => matches[0],
            _ => throw new CliActionResolutionException($"Custom action name '{value}' is ambiguous. Use its numeric ID."),
        };
    }

    private PasteFormats GetCustomAIFormat(string? providerId)
        => _settings.IsAIEnabled && AdvancedAIProviderResolver.TryResolveAdvancedProvider(_settings.PasteAIConfiguration, providerId, out _)
            ? PasteFormats.KernelQuery
            : PasteFormats.CustomTextTransformation;

    private void EnsureProviderAllowed(string? providerId)
    {
        var configuration = _settings.PasteAIConfiguration;
        var provider = string.IsNullOrWhiteSpace(providerId)
            ? configuration?.ActiveProvider ?? configuration?.Providers?.FirstOrDefault()
            : configuration?.Providers?.FirstOrDefault(candidate => string.Equals(candidate.Id, providerId, StringComparison.OrdinalIgnoreCase));

        if (provider is null)
        {
            throw new CliActionUnavailableException("No AI provider is configured.");
        }

        if (!_isProviderAllowed(provider))
        {
            throw new CliActionUnavailableException("The selected AI provider is disabled by policy.");
        }
    }
}
