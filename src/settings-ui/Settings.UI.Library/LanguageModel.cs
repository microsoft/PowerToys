// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using ManagedCommon;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class LanguageModel
    {
        public const string SettingsFilePath = LanguageHelper.SettingsFilePath;
        public const string SettingsFile = LanguageHelper.SettingsFile;

        public string Tag { get; set; }

        public string ResourceID { get; set; }

        public string Language { get; set; }

        public static string LoadSetting() => LanguageHelper.LoadLanguage();
    }
}
