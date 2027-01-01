// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace PowerScripts.UI.ViewModels;

/// <summary>Creation metadata supplied by the Host's existing template catalogue.</summary>
public sealed class PowerScriptOperationTemplate
{
    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; }

    [JsonPropertyName("group")]
    public string Group { get; set; }

    [JsonPropertyName("moduleId")]
    public string ModuleId { get; set; }

    [JsonPropertyName("iconName")]
    public string IconName { get; set; }

    [JsonPropertyName("input")]
    public string Input { get; set; }

    [JsonPropertyName("output")]
    public string Output { get; set; }

    [JsonPropertyName("supportsFileBatch")]
    public bool SupportsFileBatch { get; set; }

    [JsonPropertyName("inputArgument")]
    public PowerScriptOperationTemplateParameter InputArgument { get; set; }

    [JsonPropertyName("parameters")]
    public List<PowerScriptOperationTemplateParameter> Parameters { get; set; } = new();

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Group) ? Name : Group + " — " + Name;

    [JsonIgnore]
    public string ActionLabel
    {
        get
        {
            var prefix = Group + ": ";
            if (string.IsNullOrEmpty(Group) || Name is null || Name.Length <= prefix.Length || !Name.StartsWith(prefix, StringComparison.Ordinal))
            {
                return Name;
            }

            return char.ToUpperInvariant(Name[prefix.Length]) + Name[(prefix.Length + 1)..];
        }
    }
}
