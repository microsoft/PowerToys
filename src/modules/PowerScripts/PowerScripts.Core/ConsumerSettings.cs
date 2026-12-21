// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Nodes;
using PowerScripts.Core.Storage;

namespace PowerScripts.Core;

/// <summary>Shared preference and policy resolution. Consumer identity is not authentication.</summary>
public sealed class ConsumerSettings
{
    private static readonly string[] KnownConsumers = ["advanced-paste", "keyboard-manager", "command-palette", "file-explorer"];
    private readonly ISettingsStore _store;
    private readonly Func<string, string, bool?> _readPolicy;
    private readonly Func<bool>? _moduleEnabled;
    private readonly Func<bool> _legacyAdvancedPasteEnabled;

    public ConsumerSettings(
        ISettingsStore? store = null,
        Func<string, string, bool?>? readPolicy = null,
        Func<bool>? moduleEnabled = null,
        Func<bool>? legacyAdvancedPasteEnabled = null)
    {
        _store = store ?? SettingsStore.Current;
        _readPolicy = readPolicy ?? PowerScriptsPolicies.Read;
        _moduleEnabled = moduleEnabled;
        _legacyAdvancedPasteEnabled = legacyAdvancedPasteEnabled ?? ReadLegacyAdvancedPasteEnabled;
    }

    public ConsumerSettingsSnapshot GetSnapshot()
    {
        var config = LoadConfig();
        var preferences = GetPreferences(config);
        var module = GetModuleState(config);
        return new(
            module.Enabled,
            module.PolicyControlled,
            KnownConsumers.Select(id => ResolveState(id, preferences, module.Enabled)).ToArray());
    }

    public ConsumerState Get(string consumerId)
    {
        ArgumentException.ThrowIfNullOrEmpty(consumerId);
        var config = LoadConfig();
        return ResolveState(consumerId, GetPreferences(config), GetModuleState(config).Enabled);
    }

    public void Set(string consumerId, bool enabled)
    {
        if (!KnownConsumers.Contains(consumerId, StringComparer.Ordinal))
        {
            throw new ArgumentException("Only registered consumer preferences can be changed.", nameof(consumerId));
        }

        PowerScriptsConfig.Update(
            config =>
            {
                var preferences = GetPreferences(config);
                if (!ResolveState(consumerId, preferences, GetModuleState(config).Enabled).CanChange)
                {
                    throw new InvalidOperationException("The PowerScripts integration cannot be changed while its module is disabled or Group Policy controls it.");
                }

                if (preferences is null)
                {
                    preferences = new JsonObject();
                    config["consumers"] = preferences;
                }

                // Copy the legacy choice once, without changing the Advanced Paste settings schema.
                preferences["advanced-paste"] ??= _legacyAdvancedPasteEnabled();
                preferences["keyboard-manager"] ??= true;
                preferences["command-palette"] ??= true;
                preferences[consumerId] = enabled;
            },
            _store);
    }

    private ConsumerState ResolveState(string consumerId, JsonObject? preferences, bool moduleEnabled)
    {
        var userEnabled = preferences?[consumerId] is { } saved
            ? saved.GetValue<bool>()
            : consumerId switch
            {
                "advanced-paste" => _legacyAdvancedPasteEnabled(),
                "file-explorer" => false,
                _ => true,
            };
        var policy = _readPolicy(PowerScriptsPolicies.ConsumersKey, consumerId);
        var parent = consumerId switch
        {
            "advanced-paste" => "AdvancedPaste",
            "keyboard-manager" => "KeyboardManager",
            "command-palette" => "CmdPal",
            _ => null,
        };
        var parentDisabled = parent is not null && PowerScriptsPolicies.ReadUtility(parent, _readPolicy) == false;
        var reason = !moduleEnabled ? "module-disabled" : parentDisabled ? "parent-policy-disabled" : null;
        return new ConsumerState(
            consumerId,
            userEnabled,
            reason is null && (policy ?? userEnabled),
            reason is null && !policy.HasValue,
            policy.HasValue || parentDisabled,
            reason);
    }

    private (bool Enabled, bool PolicyControlled) GetModuleState(JsonObject config)
    {
        var policy = PowerScriptsPolicies.ReadUtility("PowerScripts", _readPolicy);
        return (policy ?? _moduleEnabled?.Invoke() ?? ModuleState.IsUserEnabled(config), policy.HasValue);
    }

    private JsonObject LoadConfig() => PowerScriptsConfig.Parse(_store.ReadBlobSnapshot(PowerScriptsPaths.ConfigFileName));

    private static JsonObject? GetPreferences(JsonObject config) =>
        config["consumers"] is null ? null : config["consumers"] as JsonObject ??
            throw new InvalidDataException("PowerScripts consumer preferences must contain a JSON object.");

    private bool ReadLegacyAdvancedPasteEnabled()
    {
        var moduleDirectory = _store is FileSettingsStore files ? files.BaseDirectory : PowerScriptsPaths.ModuleDirectory;
        var path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(moduleDirectory))!, "AdvancedPaste", "settings.json");
        var text = ReadOptionalFile(path);
        if (text is null)
        {
            return false;
        }

        var settings = JsonNode.Parse(text) as JsonObject ??
            throw new InvalidDataException("Advanced Paste settings must contain a JSON object.");
        var saved = settings["properties"]?["powerscripts-enabled"];
        return saved is JsonObject property ? property["value"]?.GetValue<bool>() ?? false : saved?.GetValue<bool>() ?? false;
    }

    private static string? ReadOptionalFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }
}
