// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.PowerToys.Settings.UI.Library;
using PowerToys.DSC.Models.ResourceObjects;

namespace PowerToys.DSC.Models.FunctionData;

/// <summary>
/// Function data for the File Locksmith module of the settings DSC resource.
/// File Locksmith keeps its settings in file-locksmith-settings.json rather
/// than in settings.json, so the state is read and written through
/// <see cref="FileLocksmithSettingsAdapter"/>, the file the module, the
/// File Locksmith window and the Settings page use.
/// </summary>
public sealed class FileLocksmithSettingsFunctionData : BaseFunctionData, ISettingsFunctionData
{
    private readonly SettingsResourceObject<FileLocksmithSettings> _input;
    private readonly SettingsResourceObject<FileLocksmithSettings> _output;

    /// <summary>
    /// Gets or sets the settings utils used to read and write the module
    /// settings file. Defaults to the user profile; tests replace it.
    /// </summary>
    public static SettingsUtils SettingsUtils { get; set; } = SettingsUtils.Default;

    /// <inheritdoc/>
    public ISettingsResourceObject Input => _input;

    /// <inheritdoc/>
    public ISettingsResourceObject Output => _output;

    public FileLocksmithSettingsFunctionData(string? input = null)
    {
        _output = new();
        _input = string.IsNullOrEmpty(input) ? new() : JsonSerializer.Deserialize<SettingsResourceObject<FileLocksmithSettings>>(input) ?? new();

        // The module file stores only the two settings, so compare only those: another name or version, or a
        // null value, would otherwise never reach the desired state.
        _input.Settings = new FileLocksmithSettings(FileLocksmithSettingsAdapter.ToLocal(_input.Settings));
    }

    /// <inheritdoc/>
    public void GetState()
    {
        _output.Settings = FileLocksmithSettingsAdapter.Load(SettingsUtils);
    }

    /// <inheritdoc/>
    public void SetState()
    {
        Debug.Assert(_output.Settings != null, "Output settings should not be null");

        // Fail the set instead of reporting a desired state the module file doesn't hold.
        FileLocksmithSettingsAdapter.Save(SettingsUtils, _output.Settings, throwOnFailure: true);
    }

    /// <inheritdoc/>
    public bool TestState()
    {
        var input = JsonSerializer.SerializeToNode(_input.Settings);
        var output = JsonSerializer.SerializeToNode(_output.Settings);
        return JsonNode.DeepEquals(input, output);
    }

    /// <inheritdoc/>
    public JsonArray GetDiffJson()
    {
        var diff = new JsonArray();
        if (!TestState())
        {
            diff.Add(SettingsResourceObject<FileLocksmithSettings>.SettingsJsonPropertyName);
        }

        return diff;
    }

    /// <inheritdoc/>
    public string Schema()
    {
        return GenerateSchema<SettingsResourceObject<FileLocksmithSettings>>();
    }
}
