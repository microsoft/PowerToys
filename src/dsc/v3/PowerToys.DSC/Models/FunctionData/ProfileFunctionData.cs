// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using Microsoft.PowerToys.Settings.UI.Library;
using PowerToys.DSC.Models.KeyboardManager;
using PowerToys.DSC.Models.ResourceObjects;

namespace PowerToys.DSC.Models.FunctionData;

/// <summary>
/// Function data for the Keyboard Manager profile DSC resource. Reads and
/// writes the remapping profile file selected by the module's active
/// configuration and signals the Keyboard Manager engine to reload after a
/// change.
/// </summary>
public sealed class ProfileFunctionData : BaseFunctionData
{
    // Named event the Keyboard Manager engine listens on to reload its
    // configuration; see SettingsEventName in KeyboardManagerConstants.h.
    public const string SettingsEventName = "PowerToys_KeyboardManager_Event_Settings";

    // Where the engine reads the remappings that send a sequence of keys;
    // see MappingConfiguration::LoadSingleKeyRemaps.
    private const string RemapKeysName = "remapKeys";
    private const string SequenceRemapsName = "inProcessSequence";

    private static readonly SettingsUtils _settingsUtils = SettingsUtils.Default;
    private readonly Func<bool> _isProcessElevated;

    // Structural problems with the input JSON (missing or null required
    // members) detected before the model is materialized.
    private readonly IList<string> _inputErrors;

    // The stored profile is serialized without null properties to match the
    // shape written by the C++ editor; the engine's JSON reader throws on
    // null-valued properties, which would make it skip the entry.
    private static readonly JsonSerializerOptions _profileSerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Gets the desired state provided as input, if any.
    /// </summary>
    public ProfileResourceObject Input { get; }

    /// <summary>
    /// Gets the current state read from the profile file.
    /// </summary>
    public ProfileResourceObject Output { get; }

    /// <summary>
    /// Gets the warnings collected while reading the current profile.
    /// </summary>
    public IList<string> Warnings { get; } = [];

    /// <summary>
    /// Gets or sets the check used to decide whether the current process is
    /// elevated when no check is supplied to the constructor. Tests that drive
    /// the commands end to end replace it, because CI agents run elevated.
    /// </summary>
    public static Func<bool> IsProcessElevated { get; set; } = IsCurrentProcessElevated;

    public ProfileFunctionData(string? input = null, Func<bool>? isProcessElevated = null)
    {
        _isProcessElevated = isProcessElevated ?? IsProcessElevated;
        Output = new();
        Input = new();
        _inputErrors = [];

        if (string.IsNullOrEmpty(input))
        {
            return;
        }

        // Deserialization does not enforce [Required] or non-nullable
        // annotations: "{}" would leave the empty default profile (and erase
        // every remapping on Set) and null members would dereference later.
        // Check the shape of the JSON before materializing the model.
        var node = JsonNode.Parse(input);
        _inputErrors = ValidateInputStructure(node);
        if (_inputErrors.Count == 0)
        {
            Input = node.Deserialize<ProfileResourceObject>() ?? new();
        }
    }

    /// <summary>
    /// Validates the input profile.
    /// </summary>
    /// <returns>The list of validation errors; empty when the input is valid.</returns>
    public IList<string> ValidateInput()
    {
        return _inputErrors.Count > 0 ? _inputErrors : KbmProfileConverter.Validate(Input.Profile);
    }

    /// <summary>
    /// Reads the current profile file into the output state. This only
    /// reads: a profile file that does not exist is reported as an empty
    /// profile and is not created, and one that cannot be read or parsed is
    /// left exactly as it is. (Reading it with the call that falls back to
    /// defaults would replace such a file with an empty profile, also for
    /// get, test and export, and the remappings in it would be lost.)
    /// </summary>
    /// <exception cref="InvalidDataException">The profile file exists but cannot be read or parsed.</exception>
    public void GetState()
    {
        var fileName = GetProfileFileName();
        KeyboardManagerProfile? profile;
        try
        {
            profile = _settingsUtils.GetSettingsOrDefaultReadOnly<KeyboardManagerProfile>(
                KeyboardManagerSettings.ModuleName, fileName);
        }
        catch (InvalidOperationException ex)
        {
            // The message of the read or parse failure itself, when there is one
            throw new InvalidDataException($"{fileName}: {(ex.InnerException ?? ex).Message}", ex);
        }

        if (profile == null)
        {
            // The file holds the JSON value null
            throw new InvalidDataException($"{fileName}: the file does not hold a profile");
        }

        Output.Profile = KbmProfileConverter.FromProfile(profile, Warnings);
    }

    /// <summary>
    /// Writes the desired profile to the profile file and signals the
    /// Keyboard Manager engine to reload. Failing to signal is not an error;
    /// the profile is loaded on the next PowerToys start.
    /// </summary>
    /// <returns>True when the running engine was signaled; otherwise false.</returns>
    /// <exception cref="InvalidDataException">
    /// The stored key sequences could not be read from the profile file
    /// (see <see cref="ReadSequenceRemaps"/>); nothing was written.
    /// </exception>
    public bool SetState()
    {
        if (_isProcessElevated())
        {
            throw new UnauthorizedAccessException("Keyboard Manager profiles must be applied from a non-elevated process.");
        }

        // Ensure the module settings exist so the engine can resolve the
        // active configuration; without it LoadSettings() bails out early.
        if (!_settingsUtils.SettingsExists(KeyboardManagerSettings.ModuleName))
        {
            var settings = new KeyboardManagerSettings();
            _settingsUtils.SaveSettings(settings.ToJsonString(), KeyboardManagerSettings.ModuleName);
        }

        var fileName = GetProfileFileName();
        var profile = KbmProfileConverter.ToProfile(Input.Profile);
        var profileNode = JsonSerializer.SerializeToNode(profile, _profileSerializerOptions)!.AsObject();
        var path = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, fileName);
        CarryOverSequenceRemaps(profileNode, ReadSequenceRemaps(path));
        _settingsUtils.SaveSettings(profileNode.ToJsonString(), KeyboardManagerSettings.ModuleName, fileName);

        return SignalSettingsChangedEvent();
    }

    /// <summary>
    /// Reads "remapKeys.inProcessSequence" (one key that sends a sequence of
    /// keys) from a profile file as it is now. This resource does not model
    /// that list, so Set copies it over unchanged instead of dropping it.
    /// A profile file that exists and from which the list cannot be read
    /// fails the operation, whatever the reason (the file cannot be opened
    /// right now, it is not valid JSON, it is not an object, "remapKeys" is
    /// not an object, a member name is there twice and the JSON reader
    /// refuses it): writing the new profile would drop a list that may be
    /// in the file. Public so that the tests can call it on a file of their
    /// own.
    /// </summary>
    /// <param name="path">The full path of the profile file.</param>
    /// <returns>
    /// A copy of the stored value, of whatever type; null when the file does
    /// not exist or has no such list (also when the list is the JSON value
    /// null).
    /// </returns>
    /// <exception cref="InvalidDataException">The file exists, but the list could not be read from it.</exception>
    public static JsonNode? ReadSequenceRemaps(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var fileName = Path.GetFileName(path);
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject profile)
            {
                throw new InvalidDataException($"{fileName}: the file does not hold a JSON object");
            }

            if (!profile.TryGetPropertyValue(RemapKeysName, out var remapKeysNode) || remapKeysNode == null)
            {
                return null;
            }

            if (remapKeysNode is not JsonObject remapKeys)
            {
                throw new InvalidDataException($"{fileName}: '{RemapKeysName}' is not a JSON object");
            }

            return remapKeys.TryGetPropertyValue(SequenceRemapsName, out var sequenceRemaps) ? sequenceRemaps?.DeepClone() : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            // ArgumentException and InvalidOperationException: what the JSON
            // reader throws, depending on its version, for a member name
            // that is there twice or for a node of another kind than asked for
            throw new InvalidDataException($"{fileName}: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Puts the stored sequence list into the profile about to be written.
    /// </summary>
    /// <param name="profile">The serialized profile to write.</param>
    /// <param name="sequenceRemaps">The stored list; nothing is added when it is null.</param>
    internal static void CarryOverSequenceRemaps(JsonObject profile, JsonNode? sequenceRemaps)
    {
        if (sequenceRemaps == null)
        {
            return;
        }

        if (profile[RemapKeysName] is not JsonObject remapKeys)
        {
            remapKeys = new JsonObject();
            profile[RemapKeysName] = remapKeys;
        }

        remapKeys[SequenceRemapsName] = sequenceRemaps;
    }

    /// <summary>
    /// Tests whether the desired state matches the current state, comparing
    /// the canonical form of both profiles.
    /// </summary>
    /// <returns>True if the states match; otherwise false.</returns>
    public bool TestState()
    {
        var input = JsonSerializer.SerializeToNode(KbmProfileConverter.Canonicalize(Input.Profile));
        var output = JsonSerializer.SerializeToNode(Output.Profile);
        return JsonNode.DeepEquals(input, output);
    }

    /// <summary>
    /// Gets the difference between the desired and the current state.
    /// </summary>
    /// <returns>A JSON array with the differing property names.</returns>
    public JsonArray GetDiffJson()
    {
        var diff = new JsonArray();
        if (!TestState())
        {
            diff.Add(ProfileResourceObject.ProfileJsonPropertyName);
        }

        return diff;
    }

    /// <summary>
    /// Gets the schema for the profile resource object.
    /// </summary>
    /// <returns>The JSON schema string.</returns>
    public string Schema()
    {
        return GenerateSchema<ProfileResourceObject>();
    }

    /// <summary>
    /// Checks whether the current process runs with administrator privileges.
    /// </summary>
    /// <returns>True if the process is elevated; otherwise false.</returns>
    private static bool IsCurrentProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>
    /// Gets the profile file name selected by the module's active
    /// configuration, e.g. "default.json".
    /// </summary>
    /// <returns>The profile file name.</returns>
    private static string GetProfileFileName()
    {
        var settings = _settingsUtils.GetSettingsOrDefault<KeyboardManagerSettings>(KeyboardManagerSettings.ModuleName);
        var activeConfiguration = settings.Properties?.ActiveConfiguration?.Value;
        return $"{(string.IsNullOrEmpty(activeConfiguration) ? "default" : activeConfiguration)}.json";
    }

    /// <summary>
    /// Checks that the input JSON has the required shape: a "profile" object
    /// whose optional "keys" and "shortcuts" members are arrays of objects.
    /// Type mismatches inside the entries are left to the deserializer.
    /// </summary>
    /// <param name="node">The parsed input JSON.</param>
    /// <returns>The list of structural errors; empty when the shape is valid.</returns>
    private static IList<string> ValidateInputStructure(JsonNode? node)
    {
        var errors = new List<string>();
        if (node is not JsonObject root)
        {
            errors.Add("input must be a JSON object");
            return errors;
        }

        if (!root.TryGetPropertyValue(ProfileResourceObject.ProfileJsonPropertyName, out var profileNode) || profileNode == null)
        {
            errors.Add($"'{ProfileResourceObject.ProfileJsonPropertyName}' is required");
            return errors;
        }

        if (profileNode is not JsonObject profile)
        {
            errors.Add($"'{ProfileResourceObject.ProfileJsonPropertyName}' must be an object");
            return errors;
        }

        foreach (var listName in new[] { "keys", "shortcuts" })
        {
            if (!profile.TryGetPropertyValue(listName, out var listNode))
            {
                continue;
            }

            var context = $"{ProfileResourceObject.ProfileJsonPropertyName}.{listName}";
            if (listNode is not JsonArray list)
            {
                errors.Add($"'{context}' must be an array");
                continue;
            }

            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] is not JsonObject)
                {
                    errors.Add($"'{context}[{i.ToString(CultureInfo.InvariantCulture)}]' must be an object");
                }
            }
        }

        return errors;
    }

    /// <summary>
    /// Signals the named event the Keyboard Manager engine listens on so a
    /// running instance reloads the profile immediately. Mirrors the signal
    /// in MappingConfiguration::SaveSettingsToFile. The event is only opened,
    /// never created: when no engine is running there is nothing to signal,
    /// and creating it here would make the signal look successful.
    /// </summary>
    /// <returns>True if a running engine was signaled; otherwise false.</returns>
    private static bool SignalSettingsChangedEvent()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(SettingsEventName, out var settingsEvent))
            {
                return false;
            }

            using (settingsEvent)
            {
                return settingsEvent.Set();
            }
        }
        catch (Exception)
        {
            return false;
        }
    }
}
