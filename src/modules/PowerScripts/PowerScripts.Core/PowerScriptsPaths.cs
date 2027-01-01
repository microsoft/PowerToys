// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using PowerScripts.Core.Storage;

namespace PowerScripts.Core;

/// <summary>
/// Well-known filesystem locations for the PowerScripts module. The scripts root can be overridden
/// (explicit path, environment variable, or a persisted user setting) which keeps tests and ad-hoc
/// runs hermetic and lets the user point PowerScripts at their own folder from Settings.
/// </summary>
public static class PowerScriptsPaths
{
    /// <summary>Environment variable that overrides the default scripts root.</summary>
    public const string RootEnvironmentVariable = "POWERSCRIPTS_ROOT";

    /// <summary>The user-settings file name persisted next to the module data.</summary>
    public const string ConfigFileName = "config.json";

    /// <summary>
    /// Gets the module's data directory: <c>%LOCALAPPDATA%\Microsoft\PowerToys\PowerScripts</c>.
    /// </summary>
    public static string ModuleDirectory
    {
        get
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "Microsoft", "PowerToys", "PowerScripts");
        }
    }

    /// <summary>
    /// Gets the PowerToys settings file (<c>%LOCALAPPDATA%\Microsoft\PowerToys\settings.json</c>) that
    /// records which modules are enabled. Read by <see cref="ModuleState"/> to gate execution.
    /// </summary>
    public static string PowerToysSettingsFilePath
    {
        get
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "Microsoft", "PowerToys", "settings.json");
        }
    }

    /// <summary>
    /// Gets file-mode physical path of the module config blob (<c>config.json</c>). Persistence goes through
    /// <see cref="Storage.SettingsStore.Current"/>; this path is the location the default file-backed
    /// store writes to, kept for diagnostics and callers that read the file directly.
    /// </summary>
    public static string ConfigFilePath => Path.Combine(ModuleDirectory, ConfigFileName);

    /// <summary>The trust store file name (records which script contents the user has approved).</summary>
    public const string TrustFileName = "trust.json";

    /// <summary>
    /// Gets file-mode physical path of the trust blob (<c>trust.json</c>): which (script id, content hash)
    /// pairs the user has approved to run. Persistence goes through
    /// <see cref="Storage.SettingsStore.Current"/>; this path is where the default file-backed store
    /// writes, kept for diagnostics.
    /// </summary>
    public static string TrustFilePath => Path.Combine(ModuleDirectory, TrustFileName);

    /// <summary>
    /// Gets default scripts root:
    /// <c>%LOCALAPPDATA%\Microsoft\PowerToys\PowerScripts\scripts</c>.
    /// </summary>
    public static string DefaultScriptsRoot => Path.Combine(ModuleDirectory, "scripts");

    /// <summary>
    /// Resolves the scripts root, honoring (in order): an explicit path, the environment override,
    /// the persisted user setting, then the default.
    /// </summary>
    public static string ResolveScriptsRoot(string? explicitRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
        {
            return explicitRoot;
        }

        var fromEnv = Environment.GetEnvironmentVariable(RootEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv;
        }

        var fromConfig = ReadConfiguredScriptsRoot();
        return string.IsNullOrWhiteSpace(fromConfig) ? DefaultScriptsRoot : fromConfig;
    }

    /// <summary>
    /// Reads the user-chosen scripts root from <see cref="ConfigFilePath"/>, or <c>null</c> if it is
    /// not configured. An unreadable config is not a request to switch to the default folder.
    /// </summary>
    public static string? ReadConfiguredScriptsRoot()
    {
        var text = SettingsStore.Current.ReadBlobSnapshot(ConfigFileName);
        if (text is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(text);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("PowerScripts config.json must contain a JSON object.");
        }

        if (!document.RootElement.TryGetProperty("scriptsRoot", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException("PowerScripts scriptsRoot must be a string.");
        }

        var root = value.GetString();
        return string.IsNullOrWhiteSpace(root) ? null : root;
    }

    /// <summary>
    /// Persists the user-chosen scripts root to <see cref="ConfigFilePath"/>. Passing <c>null</c> or
    /// whitespace clears the override so the default is used again.
    /// </summary>
    public static void SaveConfiguredScriptsRoot(string? root)
    {
        var normalized = string.IsNullOrWhiteSpace(root) ? string.Empty : root.Trim();
        PowerScriptsConfig.Update(config => config["scriptsRoot"] = normalized);
    }

    /// <summary>
    /// Reads the prototype's enabled preference for migration when general settings do not yet
    /// contain <c>enabled.PowerScripts</c>. It never overrides a recorded general preference.
    /// </summary>
    public static bool? ReadEnabledOverride()
    {
        try
        {
            var text = SettingsStore.Current.ReadBlob(ConfigFileName);
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            using var document = JsonDocument.Parse(text);
            if (document.RootElement.TryGetProperty("enabled", out var value) &&
                value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return value.GetBoolean();
            }
        }
        catch (Exception)
        {
            // A corrupt or unreadable config simply yields no override.
        }

        return null;
    }

    /// <summary>Persists the module's enabled override to <see cref="ConfigFilePath"/>, preserving other keys.</summary>
    public static void SaveEnabled(bool enabled) =>
        PowerScriptsConfig.Update(config => config["enabled"] = enabled);
}
