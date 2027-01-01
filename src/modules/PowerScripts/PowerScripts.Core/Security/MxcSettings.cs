// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using PowerScripts.Client;
using PowerScripts.Core.Storage;

namespace PowerScripts.Core.Security;

/// <summary>
/// PowerScripts' MXC configuration, stored below the module <c>config.json</c> key <c>mxc</c>.
/// Isolation is required by default, including on hosts where the sandbox is unavailable.
/// </summary>
public sealed class MxcSettings
{
    public const bool DefaultEnabled = true;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private bool _enabled = DefaultEnabled;

    [JsonPropertyName("enabled")]
    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            UsesPlatformDefault = false;
        }
    }

    [JsonIgnore]
    public bool UsesPlatformDefault { get; private set; }

    [JsonIgnore]
    public MxcPlatformSupportResult? PlatformSupport { get; private set; }

    /// <summary>Gets or sets optional explicit path to <c>wxc-exec.exe</c>; empty means auto-discover.</summary>
    [JsonPropertyName("executorPath")]
    public string ExecutorPath { get; set; } = string.Empty;

    [JsonPropertyName("disabledPolicies")]
    public List<string> DisabledPolicies { get; set; } = new();

    [JsonPropertyName("riskAccepted")]
    public bool RiskAccepted { get; set; }

    [JsonPropertyName("access")]
    public SandboxAccessSettings Access { get; set; } = new();

    /// <summary>
    /// Loads settings. Without an explicit preference, the probe reports availability, not consent.
    /// </summary>
    public static MxcSettings Load(
        ISettingsStore? store = null,
        Func<MxcSettings, MxcPlatformSupportResult>? supportProbe = null)
    {
        store ??= SettingsStore.Current;
        supportProbe ??= MxcPlatformSupport.Probe;

        try
        {
            var text = store.ReadBlob(PowerScriptsPaths.ConfigFileName);
            if (string.IsNullOrWhiteSpace(text))
            {
                return CreatePlatformDefault(supportProbe);
            }

            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("mxc", out var mxc) ||
                mxc.ValueKind != JsonValueKind.Object)
            {
                return CreatePlatformDefault(supportProbe);
            }

            var settings = Normalize(mxc.Deserialize<MxcSettings>(SerializerOptions));
            var hasExplicitEnabled = mxc.TryGetProperty("enabled", out var enabled) &&
                                     enabled.ValueKind is JsonValueKind.True or JsonValueKind.False;
            return hasExplicitEnabled ? settings : ApplyPlatformDefault(settings, supportProbe);
        }
        catch (JsonException)
        {
            return CreatePlatformDefault(supportProbe);
        }
        catch (NotSupportedException)
        {
            return CreatePlatformDefault(supportProbe);
        }
        catch (IOException)
        {
            return CreatePlatformDefault(supportProbe);
        }
        catch (UnauthorizedAccessException)
        {
            return CreatePlatformDefault(supportProbe);
        }
    }

    /// <summary>Persists the <c>mxc</c> section while preserving all other module settings.</summary>
    public void Save(ISettingsStore? store = null) =>
        PowerScriptsConfig.Update(config => config["mxc"] = SerializeForPersistence(), store);

    private static MxcSettings Normalize(MxcSettings? settings)
    {
        if (settings is null)
        {
            return new MxcSettings();
        }

        settings.ExecutorPath ??= string.Empty;
        settings.DisabledPolicies = MxcPolicies.Normalize(settings.DisabledPolicies);
        settings.Access = settings.Access?.Clone() ?? new();

        return settings;
    }

    private static MxcSettings CreatePlatformDefault(
        Func<MxcSettings, MxcPlatformSupportResult> supportProbe) =>
        ApplyPlatformDefault(new MxcSettings(), supportProbe);

    private static MxcSettings ApplyPlatformDefault(
        MxcSettings settings,
        Func<MxcSettings, MxcPlatformSupportResult> supportProbe)
    {
        settings.UsesPlatformDefault = true;
        settings.PlatformSupport = supportProbe(settings);
        return settings;
    }

    private JsonObject SerializeForPersistence()
    {
        var serialized = JsonSerializer.SerializeToNode(Normalize(this), SerializerOptions)!.AsObject();
        if (UsesPlatformDefault)
        {
            serialized.Remove("enabled");
        }

        return serialized;
    }
}
