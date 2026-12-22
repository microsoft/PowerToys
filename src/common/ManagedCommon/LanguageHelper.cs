// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ManagedCommon.Serialization;

namespace ManagedCommon
{
    public static class LanguageHelper
    {
#if POWERTOYS_LOCAL_E2E_BUILD
        public const string SettingsFilePath = "\\Microsoft\\PowerToysLocalE2E\\";
#else
        public const string SettingsFilePath = "\\Microsoft\\PowerToys\\";
#endif
        public const string SettingsFile = "language.json";

        internal sealed class OutGoingLanguageSettings
        {
            [JsonPropertyName("language")]
            public string LanguageTag { get; set; }
        }

        public static string LoadLanguage()
        {
            var localAppDataDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var file = localAppDataDir + SettingsFilePath + SettingsFile;

            return LoadLanguage(file);
        }

        internal static string LoadLanguage(string file)
        {
            if (File.Exists(file))
            {
                try
                {
                    using var inputStream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var reader = new StreamReader(inputStream);
                    string data = reader.ReadToEnd();

                    return JsonSerializer.Deserialize<OutGoingLanguageSettings>(data, SourceGenerationContext.Default.OutGoingLanguageSettings)?.LanguageTag ?? string.Empty;
                }
                catch (Exception)
                {
                }
            }

            return string.Empty;
        }
    }
}
