// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

using Microsoft.PowerToys.Settings.UI.Library;

namespace Awake.Core.Models;

/// <summary>
/// What Awake's settings file contains.
/// </summary>
internal sealed class AwakeSettings
{
    [JsonPropertyName("properties")]
    public AwakeProperties Properties { get; set; } = new();

    [JsonPropertyName("name")]
    public string Name { get; set; } = Constants.AppName;

    [JsonPropertyName("version")]
    public string Version { get; set; } = Constants.Version;
}
