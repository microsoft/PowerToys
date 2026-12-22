// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

using Microsoft.PowerToys.Settings.UI.Library.Enumerations;

namespace PowerOCR.Settings;

public interface IUserSettings : IDisposable
{
    SettingItem<string> ActivationShortcut { get; }

    SettingItem<string> PreferredLanguage { get; }

    SettingItem<PowerOcrCaptureMode> DefaultCaptureMode { get; }

    PowerOcrCaptureMode ReadDefaultCaptureMode();

    void SendSettingsTelemetry();
}
