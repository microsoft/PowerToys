// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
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
    /// Gets a value indicating whether the profile file read by
    /// <see cref="GetState"/> exists and holds nothing (see
    /// <see cref="FileHoldsNothing"/>). It was read as an empty profile, but
    /// it is not a file the engine can load: Set writes it, also when the
    /// desired profile is empty.
    /// </summary>
    public bool StoredProfileHoldsNothing { get; private set; }

    /// <summary>
    /// Gets a value indicating whether <see cref="GetState"/> failed because
    /// the profile file holds something that is not a profile (it is not
    /// valid JSON, or not of the shape of a profile). That is the one
    /// failure for which correcting or deleting the file is the remedy; a
    /// file that is in use or may not be read is intact, and settings.json
    /// is not a profile.
    /// </summary>
    public bool StoredProfileCannotBeParsed { get; private set; }

    /// <summary>
    /// Gets the number of key sequences in the profile file read by
    /// <see cref="GetState"/> (see <see cref="CountSequenceRemaps"/>). This
    /// resource does not show, compare or change them; the number is for
    /// the warning that says so.
    /// </summary>
    public int StoredSequenceRemapCount { get; private set; }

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
    /// reads, the module's settings.json (for the name of the active
    /// profile) and the profile file: neither is created or changed.
    /// A profile file that does not exist, or that holds nothing (see
    /// <see cref="ReadFileTextOrNothing"/>), is reported as an empty profile.
    /// One that holds something and cannot be read or parsed is left exactly
    /// as it is and reported as an error. (Reading it with the call that
    /// falls back to defaults would replace such a file with an empty
    /// profile, also for get, test and export, and the remappings in it,
    /// which a person could still repair by hand, would be lost.)
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// The profile file, or the module's settings.json, holds something but
    /// cannot be read or parsed (it cannot be opened, access is denied, it
    /// is not valid JSON).
    /// </exception>
    public void GetState()
    {
        var fileName = GetProfileFileName();
        KeyboardManagerProfile? profile;
        try
        {
            profile = _settingsUtils.GetSettingsOrDefaultReadOnly<KeyboardManagerProfile>(
                KeyboardManagerSettings.ModuleName, fileName);
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            if (!IsParseFailureOfAFileThatHoldsNothing(ex, _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, fileName)))
            {
                // The message of the read or parse failure itself, when there is one
                StoredProfileCannotBeParsed = ex.InnerException is JsonException;
                throw new InvalidDataException($"{fileName}: {(ex.InnerException ?? ex).Message}", ex);
            }

            // Nothing in the file: nothing to lose, and Set writes it
            StoredProfileHoldsNothing = true;
            profile = new KeyboardManagerProfile();
        }

        if (profile == null)
        {
            // The file holds the JSON value null
            StoredProfileCannotBeParsed = true;
            throw new InvalidDataException($"{fileName}: the file does not hold a profile");
        }

        Output.Profile = KbmProfileConverter.FromProfile(profile, Warnings);
        StoredSequenceRemapCount = CountSequenceRemaps(_settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, fileName));
    }

    /// <summary>
    /// Writes the desired profile to the profile file and signals the
    /// Keyboard Manager engine to reload. Failing to signal is not an error;
    /// the profile is loaded on the next PowerToys start. The module's
    /// settings.json is written too, and first, when the engine could not
    /// use it (see <see cref="ModuleSettingsNeedWriting"/>). A write that
    /// fails ends the call with the exception of the write, and the engine
    /// is not signaled.
    /// </summary>
    /// <returns>True when the running engine was signaled; otherwise false.</returns>
    /// <exception cref="InvalidDataException">
    /// The stored key sequences could not be read from the profile file
    /// (see <see cref="ReadSequenceRemaps"/>), or the module's settings.json
    /// could not be read; nothing was written.
    /// </exception>
    /// <exception cref="IOException">
    /// A file could not be written. When it is settings.json, nothing was
    /// written. When it is the profile file, a settings.json that had to be
    /// written has been written with defaults before (there was nothing in
    /// it to lose). A file that could not be opened for writing is as it
    /// was; the write is not atomic, so one that fails after the file was
    /// opened leaves it cut short.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// The process is elevated (nothing was written), or access to a file
    /// was denied when writing it (as for <see cref="IOException"/>).
    /// </exception>
    public bool SetState()
    {
        if (_isProcessElevated())
        {
            throw new UnauthorizedAccessException("Keyboard Manager profiles must be applied from a non-elevated process.");
        }

        // Everything that can fail by reading comes first, so that nothing
        // has been written when it does
        var fileName = GetProfileFileName();
        var profile = KbmProfileConverter.ToProfile(Input.Profile);
        var profileNode = JsonSerializer.SerializeToNode(profile, _profileSerializerOptions)!.AsObject();
        var path = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, fileName);
        CarryOverSequenceRemaps(profileNode, ReadSequenceRemaps(path));

        WriteModuleSettingsIfNeeded();
        _settingsUtils.SaveSettingsOrThrow(profileNode.ToJsonString(), KeyboardManagerSettings.ModuleName, fileName);

        return SignalSettingsChangedEvent();
    }

    /// <summary>
    /// Makes sure the engine can use the module's settings.json, for a Set
    /// that finds the profile in the desired state already and so does not
    /// call <see cref="SetState"/>: the file is written with defaults when
    /// it is missing, holds nothing or holds the JSON value null (see
    /// <see cref="ModuleSettingsNeedWriting"/>), and the engine is signaled
    /// to reload. Without the file the engine cannot resolve the active
    /// profile and loads no remapping, whatever the profile file holds.
    /// Get, test and export do not call this: they write nothing.
    /// </summary>
    /// <returns>
    /// Null when the file was left as it is; otherwise whether the running
    /// engine was signaled.
    /// </returns>
    /// <exception cref="UnauthorizedAccessException">
    /// The file has to be written and the process is elevated, as in
    /// <see cref="SetState"/>, or access to the file was denied when
    /// writing it.
    /// </exception>
    /// <exception cref="IOException">The file could not be written.</exception>
    public bool? EnsureModuleSettings()
    {
        if (!ModuleSettingsNeedWriting(_settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName)))
        {
            return null;
        }

        if (_isProcessElevated())
        {
            throw new UnauthorizedAccessException("Keyboard Manager profiles must be applied from a non-elevated process.");
        }

        return WriteModuleSettingsIfNeeded() ? SignalSettingsChangedEvent() : (bool?)null;
    }

    /// <summary>
    /// Tells whether Set would write a file although the stored profile
    /// equals the desired one: the profile file holds nothing, or the
    /// module's settings.json has to be written (see
    /// <see cref="ModuleSettingsNeedWriting"/>). Test reports such a state
    /// as not in the desired state, so that a caller that runs Set only
    /// after a failed Test still gets files the engine can load. Call it
    /// after <see cref="GetState"/>. It only reads.
    /// </summary>
    public bool FilesNeedWriting =>
        StoredProfileHoldsNothing || ModuleSettingsNeedWriting(_settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName));

    /// <summary>
    /// Writes the module's settings.json with defaults when the engine could
    /// not use the one that is there; see <see cref="ModuleSettingsNeedWriting"/>.
    /// </summary>
    /// <returns>True when the file was written.</returns>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the file was denied when writing it.</exception>
    private static bool WriteModuleSettingsIfNeeded()
    {
        // Ensure the module settings exist so the engine can resolve the
        // active configuration; without it LoadSettings() bails out early.
        if (!ModuleSettingsNeedWriting(_settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName)))
        {
            return false;
        }

        var settings = new KeyboardManagerSettings();
        _settingsUtils.SaveSettingsOrThrow(settings.ToJsonString(), KeyboardManagerSettings.ModuleName);
        return true;
    }

    /// <summary>
    /// Tells whether Set has to write the module's settings.json: it is
    /// missing, holds nothing (see <see cref="FileHoldsNothing"/>), or holds
    /// the JSON value null. In each case the name of the active profile was
    /// read as the default one, there is nothing in the file to lose, and
    /// the engine cannot use it. A file that holds anything else is left
    /// alone here (one that cannot be parsed has failed the verb before),
    /// and so is one that cannot be read right now. Public so that the tests
    /// can call it on a file of their own.
    /// </summary>
    /// <param name="path">The full path of the module's settings.json.</param>
    /// <returns>True when the file is to be written with defaults.</returns>
    public static bool ModuleSettingsNeedWriting(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return true;
            }

            var text = ReadFileTextOrNothing(path);
            return text == null || text.Trim() == "null";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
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
    /// in the file. The text is read as the settings library reads it (see
    /// <see cref="ReadFileTextOrNothing"/>), so that Set agrees with get and
    /// test on these two points: a file that holds nothing has no list, and
    /// NUL characters after the JSON text are ignored. (Not on every file:
    /// a member name that is there twice is accepted by the typed reader of
    /// get and test and may be refused here, see above.) Public so that the
    /// tests can call it on a file of their own.
    /// </summary>
    /// <param name="path">The full path of the profile file.</param>
    /// <returns>
    /// A copy of the stored value, of whatever type; null when the file does
    /// not exist, holds nothing, or has no such list (also when the list is
    /// the JSON value null).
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
            var text = ReadFileTextOrNothing(path);
            if (text == null)
            {
                return null;
            }

            if (JsonNode.Parse(text) is not JsonObject profile)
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
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or SecurityException or ArgumentException or InvalidOperationException)
        {
            // ArgumentException and InvalidOperationException: what the JSON
            // reader throws, depending on its version, for a member name
            // that is there twice or for a node of another kind than asked for
            throw new InvalidDataException($"{fileName}: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Counts the entries of "remapKeys.inProcessSequence" in a profile file
    /// as it is now (see <see cref="ReadSequenceRemaps"/>). The entries are
    /// only counted, whatever they hold. Public so that the tests can call
    /// it on a file of their own.
    /// </summary>
    /// <param name="path">The full path of the profile file.</param>
    /// <returns>
    /// The number of entries; 0 when the file does not exist, has no such
    /// list, holds a value there that is not a list, or the list cannot be
    /// read from it.
    /// </returns>
    public static int CountSequenceRemaps(string path)
    {
        try
        {
            return ReadSequenceRemaps(path) is JsonArray sequenceRemaps ? sequenceRemaps.Count : 0;
        }
        catch (InvalidDataException)
        {
            return 0;
        }
    }

    /// <summary>
    /// Reads the text of a settings file as the settings library does
    /// (SettingsUtils trims NUL characters at both ends: a file can be left
    /// padded with them when a write was cut short), and tells a file that
    /// holds nothing from one that holds something. Public so that the
    /// tests can call it on a file of their own.
    /// </summary>
    /// <param name="path">The full path of the file, which exists.</param>
    /// <returns>
    /// The text without NUL characters at its ends; null when the file holds
    /// nothing, that is no character other than NUL characters and white
    /// space (an empty file included).
    /// </returns>
    public static string? ReadFileTextOrNothing(string path)
    {
        var text = File.ReadAllText(path);
        foreach (var character in text)
        {
            if (character != '\0' && !char.IsWhiteSpace(character))
            {
                return text.Trim('\0');
            }
        }

        return null;
    }

    /// <summary>
    /// Tells whether a file exists and holds nothing (see
    /// <see cref="ReadFileTextOrNothing"/>). A file that cannot be read
    /// right now is not taken to hold nothing. Public so that the tests can
    /// call it on a file of their own.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <returns>True when the file exists, could be read and holds nothing.</returns>
    public static bool FileHoldsNothing(string path)
    {
        try
        {
            return File.Exists(path) && ReadFileTextOrNothing(path) == null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }

    /// <summary>
    /// Tells whether an exception is one that reading a settings file ends
    /// in: the read-only call of the settings library reports a file it
    /// could not open or parse as InvalidOperationException (after its
    /// retries), and lets a denied access through as it is.
    /// </summary>
    /// <param name="ex">The exception.</param>
    /// <returns>True for a failure to read or parse the file.</returns>
    private static bool IsReadFailure(Exception ex)
    {
        return ex is InvalidOperationException or IOException or UnauthorizedAccessException or SecurityException;
    }

    /// <summary>
    /// Tells whether a read failure is the parse failure of a file that
    /// holds nothing: such a file is handled like a missing one.
    /// </summary>
    /// <param name="ex">The read failure.</param>
    /// <param name="path">The full path of the file that was read.</param>
    /// <returns>True when the file could not be parsed because nothing is in it.</returns>
    private static bool IsParseFailureOfAFileThatHoldsNothing(Exception ex, string path)
    {
        return ex.InnerException is JsonException && FileHoldsNothing(path);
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
    /// <exception cref="InvalidDataException">The module's settings.json holds something but cannot be read or parsed.</exception>
    private static string GetProfileFileName()
    {
        // Read without writing: the call that falls back to defaults creates
        // a missing settings.json and replaces one it cannot parse, and with
        // it the name of the active profile, also for get, test and export.
        // A missing file, or one that holds nothing, means the default
        // profile; Set creates the file (see SetState).
        KeyboardManagerSettings? settings;
        try
        {
            settings = _settingsUtils.GetSettingsOrDefaultReadOnly<KeyboardManagerSettings>(KeyboardManagerSettings.ModuleName);
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            if (!IsParseFailureOfAFileThatHoldsNothing(ex, _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName)))
            {
                throw new InvalidDataException($"{SettingsUtils.DefaultFileName}: {(ex.InnerException ?? ex).Message}", ex);
            }

            settings = null;
        }

        var activeConfiguration = settings?.Properties?.ActiveConfiguration?.Value;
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
