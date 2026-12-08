// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using ManagedCommon;
using PowerToys.DSC.Models;
using PowerToys.DSC.Models.FunctionData;
using PowerToys.DSC.Models.KeyboardManager;
using PowerToys.DSC.Properties;

namespace PowerToys.DSC.DSCResources;

/// <summary>
/// Represents the DSC resource for managing the Keyboard Manager remapping
/// profile (key and shortcut remappings). Applying the resource replaces the
/// key and shortcut remappings of the profile with the desired state. Key
/// sequences written by hand in "remapKeys.inProcessSequence" are not part
/// of the resource: set keeps them as they are, and get, export and test
/// neither show nor compare them (a warning gives their number).
/// </summary>
public sealed class ProfileResource : BaseResource
{
    private static readonly CompositeFormat FailedToWriteManifests = CompositeFormat.Parse(Resources.FailedToWriteManifests);
    private static readonly CompositeFormat InvalidProfileError = CompositeFormat.Parse(Resources.InvalidProfileError);
    private static readonly CompositeFormat ProfileWarning = CompositeFormat.Parse(Resources.ProfileWarning);
    private static readonly CompositeFormat ProfileUnreadableError = CompositeFormat.Parse(Resources.ProfileUnreadableError);
    private static readonly CompositeFormat ProfileUnparsableError = CompositeFormat.Parse(Resources.ProfileUnparsableError);
    private static readonly CompositeFormat ProfileSequenceRemapsWarning = CompositeFormat.Parse(Resources.ProfileSequenceRemapsWarning);
    private static readonly CompositeFormat ProfileWriteFailedError = CompositeFormat.Parse(Resources.ProfileWriteFailedError);

    public const string ResourceName = "profile";

    public ProfileResource(string? module)
        : base(ResourceName, module)
    {
    }

    /// <inheritdoc/>
    public override bool ExportState(string? input)
    {
        var data = new ProfileFunctionData();
        if (!TryReadState(data))
        {
            return false;
        }

        WriteWarnings(data);
        WriteJsonOutputLine(data.Output.ToJson());
        return true;
    }

    /// <inheritdoc/>
    public override bool GetState(string? input)
    {
        return ExportState(input);
    }

    /// <inheritdoc/>
    public override bool SetState(string? input)
    {
        var data = CreateFunctionDataWithInput(input);
        if (data == null)
        {
            return false;
        }

        // A profile that cannot be read is not replaced by the desired
        // state: what is in it (remappings this resource does not model
        // included) could not be carried over.
        if (!TryReadState(data))
        {
            return false;
        }

        WriteWarnings(data);

        // Capture the diff before updating the output
        var diff = data.GetDiffJson();

        // Only call Set if the desired state is different from the current
        // state, or if the stored profile file holds nothing: that file was
        // read as an empty profile, but the engine cannot load it, so it is
        // written also when the desired profile is empty.
        var writeProfile = !data.TestState() || data.StoredProfileHoldsNothing;
        bool? signaled;
        try
        {
            // When the profile is in the desired state it is not written,
            // but the module's settings.json is when it is missing or holds
            // nothing, so that the engine can resolve the active profile
            signaled = writeProfile ? data.SetState() : data.EnsureModuleSettings();
        }
        catch (InvalidDataException ex)
        {
            // The key sequences stored in the profile could not be read
            // (the file changed since it was read above, for one).
            // SetState reads before it writes, so nothing was written.
            WriteMessageOutputLine(DscMessageLevel.Error, string.Format(CultureInfo.InvariantCulture, ProfileUnreadableError, ex.Message));
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file could not be written (it is read-only or in use), or
            // the process is elevated. No new state is printed. A file that
            // could not be opened for writing is as it was; a settings.json
            // that was missing or held nothing may have been written before
            // the profile file failed (see ProfileFunctionData.SetState).
            WriteMessageOutputLine(DscMessageLevel.Error, string.Format(CultureInfo.InvariantCulture, ProfileWriteFailedError, ex.Message));
            return false;
        }

        if (signaled == false)
        {
            WriteMessageOutputLine(DscMessageLevel.Info, Resources.FailedToSignalSettingsEvent);
        }

        if (writeProfile)
        {
            // Report the canonical form of the applied profile as the new state
            data.Output.Profile = KbmProfileConverter.Canonicalize(data.Input.Profile);
        }

        WriteJsonOutputLine(data.Output.ToJson());
        WriteJsonOutputLine(diff);
        return true;
    }

    /// <inheritdoc/>
    public override bool TestState(string? input)
    {
        var data = CreateFunctionDataWithInput(input);
        if (data == null)
        {
            return false;
        }

        if (!TryReadState(data))
        {
            return false;
        }

        WriteWarnings(data);

        // A profile that equals the desired one is still not in the desired
        // state while Set would write a file for it (a profile file that
        // holds nothing, a settings.json the engine cannot use): the engine
        // loads no remapping from those. The list of differences stays
        // empty, so a line says why.
        var profileMatches = data.TestState();
        var filesNeedWriting = data.FilesNeedWriting;
        if (profileMatches && filesNeedWriting)
        {
            WriteMessageOutputLine(DscMessageLevel.Info, Resources.ProfileFilesNeedWritingInfo);
        }

        data.Output.InDesiredState = profileMatches && !filesNeedWriting;

        WriteJsonOutputLine(data.Output.ToJson());
        WriteJsonOutputLine(data.GetDiffJson());
        return true;
    }

    /// <inheritdoc/>
    public override bool Schema()
    {
        var data = new ProfileFunctionData();
        WriteJsonOutputLine(data.Schema());
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// If an output directory is specified, write the manifests to files,
    /// otherwise output them to the console.
    /// </remarks>
    public override bool Manifest(string? outputDir)
    {
        var module = string.IsNullOrEmpty(Module) ? nameof(ModuleType.KeyboardManager) : Module;
        var manifest = GenerateManifest(module);

        if (!string.IsNullOrEmpty(outputDir))
        {
            try
            {
                File.WriteAllText(Path.Combine(outputDir, $"microsoft.powertoys.{module}.profile.dsc.resource.json"), manifest);
            }
            catch (Exception ex)
            {
                var errorMessage = string.Format(CultureInfo.InvariantCulture, FailedToWriteManifests, outputDir, ex.Message);
                WriteMessageOutputLine(DscMessageLevel.Error, errorMessage);
                return false;
            }
        }
        else
        {
            WriteJsonOutputLine(manifest);
        }

        return true;
    }

    /// <inheritdoc/>
    public override IList<string> GetSupportedModules()
    {
        return [nameof(ModuleType.KeyboardManager)];
    }

    /// <summary>
    /// Creates the function data from the provided input, writing an error
    /// and returning null when the input is missing or invalid.
    /// </summary>
    /// <param name="input">The input string.</param>
    /// <returns>The function data, or null when the input is invalid.</returns>
    private ProfileFunctionData? CreateFunctionDataWithInput(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            WriteMessageOutputLine(DscMessageLevel.Error, Resources.InputEmptyOrNullError);
            return null;
        }

        ProfileFunctionData data;
        try
        {
            data = new ProfileFunctionData(input);
        }
        catch (JsonException ex)
        {
            WriteMessageOutputLine(DscMessageLevel.Error, string.Format(CultureInfo.InvariantCulture, InvalidProfileError, ex.Message));
            return null;
        }

        var errors = data.ValidateInput();
        if (errors.Count > 0)
        {
            foreach (var error in errors)
            {
                WriteMessageOutputLine(DscMessageLevel.Error, string.Format(CultureInfo.InvariantCulture, InvalidProfileError, error));
            }

            return null;
        }

        return data;
    }

    /// <summary>
    /// Reads the current profile into the function data. A profile file (or
    /// the module's settings.json, which names the active profile) that
    /// holds something and cannot be read or parsed is reported as an error;
    /// the file is left as it is and nothing is written to the output. A
    /// file that holds nothing is read as an empty profile.
    /// </summary>
    /// <param name="data">The function data to read the state into.</param>
    /// <returns>True when the state was read; false when the error was reported.</returns>
    private bool TryReadState(ProfileFunctionData data)
    {
        try
        {
            data.GetState();
            return true;
        }
        catch (InvalidDataException ex)
        {
            // The advice to correct or delete the file is given only for a
            // profile that holds something that is not a profile. A file
            // that is in use or may not be read is intact, and the module's
            // settings.json is not a profile.
            var format = data.StoredProfileCannotBeParsed ? ProfileUnparsableError : ProfileUnreadableError;
            WriteMessageOutputLine(DscMessageLevel.Error, string.Format(CultureInfo.InvariantCulture, format, ex.Message));
            return false;
        }
    }

    /// <summary>
    /// Surfaces the warnings collected while reading the current profile
    /// (entries that could not be parsed and were skipped) through the DSC
    /// warning channel, so an export that omits remappings is never silent.
    /// The key sequences in the profile, which this resource does not show,
    /// compare or change, get one line with their number and nothing of
    /// what they hold.
    /// </summary>
    /// <param name="data">The function data whose state was read.</param>
    private void WriteWarnings(ProfileFunctionData data)
    {
        foreach (var warning in data.Warnings)
        {
            WriteMessageOutputLine(DscMessageLevel.Warning, string.Format(CultureInfo.InvariantCulture, ProfileWarning, warning));
        }

        if (data.StoredSequenceRemapCount > 0)
        {
            WriteMessageOutputLine(DscMessageLevel.Warning, string.Format(CultureInfo.InvariantCulture, ProfileSequenceRemapsWarning, data.StoredSequenceRemapCount));
        }
    }

    /// <summary>
    /// Generate a DSC resource JSON manifest for the specified module.
    /// </summary>
    /// <param name="module">The name of the module for which to generate the manifest.</param>
    /// <returns>A JSON string representing the DSC resource manifest.</returns>
    private static string GenerateManifest(string module)
    {
        // Note: The description is not localized because the generated
        // manifest file will be part of the package
        return new DscManifest($"{module}Profile", "0.1.0")
            .AddDescription($"Allows management of the {module} remapping profile (key and shortcut remappings) via the DSC v3 command line interface protocol.")
            .AddStdinMethod("export", ["export", "--module", module, "--resource", ResourceName])
            .AddStdinMethod("get", ["get", "--module", module, "--resource", ResourceName])
            .AddJsonInputMethod("set", "--input", ["set", "--module", module, "--resource", ResourceName], implementsPretest: true, stateAndDiff: true)
            .AddJsonInputMethod("test", "--input", ["test", "--module", module, "--resource", ResourceName], stateAndDiff: true)
            .AddCommandMethod("schema", ["schema", "--module", module, "--resource", ResourceName])
            .ToJson();
    }
}
