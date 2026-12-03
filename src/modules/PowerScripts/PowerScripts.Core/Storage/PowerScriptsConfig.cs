// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using System.Text.Json.Nodes;

namespace PowerScripts.Core.Storage;

public static class PowerScriptsConfig
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerOptions.Default) { WriteIndented = true };

    public static JsonObject Read() => Parse(SettingsStore.Current.ReadBlob(PowerScriptsPaths.ConfigFileName));

    /// <summary>Apply a synchronous edit to the latest config while holding the store's writer lock.</summary>
    public static void Update(Action<JsonObject> edit, ISettingsStore? store = null, bool replaceInvalid = false) =>
        TryUpdate(
            config =>
            {
                edit(config);
                return true;
            },
            store,
            replaceInvalid);

    /// <summary>Return false from the edit to leave the existing blob untouched.</summary>
    public static bool TryUpdate(Func<JsonObject, bool> edit, ISettingsStore? store = null, bool replaceInvalid = false)
    {
        return (store ?? SettingsStore.Current).UpdateBlob(PowerScriptsPaths.ConfigFileName, text =>
        {
            JsonObject config;
            try
            {
                config = Parse(text);
            }
            catch (Exception ex) when (replaceInvalid && ex is (JsonException or InvalidDataException))
            {
                config = new JsonObject();
            }

            return edit(config) ? config.ToJsonString(Options) : null;
        });
    }

    internal static JsonObject Parse(string? text) => text is null ? new JsonObject() : JsonNode.Parse(text) as JsonObject ??
        throw new InvalidDataException("PowerScripts config.json must contain a JSON object.");
}
