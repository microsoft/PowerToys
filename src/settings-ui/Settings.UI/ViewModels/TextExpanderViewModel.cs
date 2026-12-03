// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using PowerToys.GPOWrapper;

namespace Microsoft.PowerToys.Settings.UI.ViewModels;

public sealed class TextExpanderViewModel : Observable
{
    private const int MinClipboardThresholdChars = 1;
    private const int MaxClipboardThresholdChars = 1000;

    private readonly TextExpanderSettingsUtils _settingsUtils;
    private readonly ISettingsRepository<GeneralSettings> _repository;
    private readonly Func<string, int> _sendConfig;
    private readonly Action _launchEditor;
    private readonly Func<GpoRuleConfigured> _getPolicy;
    private readonly bool _isElevated;
    private GpoRuleConfigured _policy;
    private TextExpanderSettings _settings;
    private bool _isEnabled;
    private bool _isRefreshing;
    private bool _hasEditorLaunchError;
    private bool _hasSettingsSaveError;
    private bool _hasSettingsReadError;

    public TextExpanderViewModel(
        TextExpanderSettingsUtils settingsUtils,
        ISettingsRepository<GeneralSettings> repository,
        Func<string, int> sendConfig,
        bool isElevated,
        Action launchEditor = null,
        Func<GpoRuleConfigured> getPolicy = null,
        int runnerProcessId = 0)
    {
        _settingsUtils = settingsUtils ?? throw new ArgumentNullException(nameof(settingsUtils));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _sendConfig = sendConfig ?? throw new ArgumentNullException(nameof(sendConfig));
        _isElevated = isElevated;
        _launchEditor = launchEditor ?? (() => LaunchEditorProcess(runnerProcessId));
        _getPolicy = getPolicy ?? GPOWrapper.GetConfiguredTextExpanderEnabledValue;
        RefreshEnabledState();
    }

    public bool IsEnabledGpoConfigured => _policy is GpoRuleConfigured.Enabled or GpoRuleConfigured.Disabled;

    public bool CanLaunchEditor => !_isElevated && _policy != GpoRuleConfigured.Disabled;

    public bool IsElevated => _isElevated;

    public bool HasEditorLaunchError
    {
        get => _hasEditorLaunchError;
        private set
        {
            _hasEditorLaunchError = value;
            OnPropertyChanged();
        }
    }

    public bool HasSettingsSaveError
    {
        get => _hasSettingsSaveError;
        private set
        {
            _hasSettingsSaveError = value;
            OnPropertyChanged();
        }
    }

    public bool HasSettingsReadError
    {
        get => _hasSettingsReadError;
        private set
        {
            if (_hasSettingsReadError == value)
            {
                return;
            }

            _hasSettingsReadError = value;
            OnPropertyChanged();
        }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isRefreshing || IsEnabledGpoConfigured || _isEnabled == value)
            {
                return;
            }

            _isEnabled = value;
            _repository.SettingsConfig.Enabled.TextExpander = value;
            _sendConfig(new OutGoingGeneralSettings(_repository.SettingsConfig).ToString());
            OnPropertyChanged();
        }
    }

    public int InjectionBackendIndex
    {
        get => (_settings.Properties.InjectionBackend ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "clipboard" or "paste" => 1,
            "type" or "typing" or "inject" or "keyboard" => 2,
            _ => 0,
        };
        set
        {
            if (_isRefreshing)
            {
                return;
            }

            if (value is < 0 or > 2)
            {
                OnPropertyChanged(nameof(InjectionBackendIndex));
                return;
            }

            if (value == InjectionBackendIndex)
            {
                return;
            }

            string backend = value switch { 1 => "clipboard", 2 => "type", _ => "auto" };
            if (string.Equals(_settings.Properties.InjectionBackend, backend, StringComparison.Ordinal))
            {
                return;
            }

            UpdateOptions(properties => properties.InjectionBackend = backend);
            OnPropertyChanged(nameof(IsClipboardThresholdEnabled));
        }
    }

    public bool IsClipboardThresholdEnabled => InjectionBackendIndex == 0;

    public double ClipboardThresholdChars
    {
        get => Math.Clamp(_settings.Properties.ClipboardThresholdChars, MinClipboardThresholdChars, MaxClipboardThresholdChars);
        set
        {
            if (_isRefreshing)
            {
                return;
            }

            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                OnPropertyChanged();
                return;
            }

            double rounded = Math.Round(value, MidpointRounding.AwayFromZero);
            int clamped = (int)Math.Clamp(rounded, MinClipboardThresholdChars, MaxClipboardThresholdChars);
            int current = Math.Clamp(_settings.Properties.ClipboardThresholdChars, MinClipboardThresholdChars, MaxClipboardThresholdChars);
            if (clamped == current)
            {
                if (value != clamped)
                {
                    OnPropertyChanged();
                }

                return;
            }

            UpdateOptions(properties => properties.ClipboardThresholdChars = clamped);
        }
    }

    public bool CaseSensitive
    {
        get => _settings.Properties.CaseSensitive;
        set
        {
            if (_isRefreshing || value == CaseSensitive)
            {
                return;
            }

            UpdateOptions(properties => properties.CaseSensitive = value);
        }
    }

    public bool RequireWordBoundary
    {
        get => _settings.Properties.RequireWordBoundary;
        set
        {
            if (_isRefreshing || value == RequireWordBoundary)
            {
                return;
            }

            UpdateOptions(properties => properties.RequireWordBoundary = value);
        }
    }

    public bool TreatRemapsAsTyping
    {
        get => _settings.Properties.TreatRemapsAsTyping;
        set
        {
            if (_isRefreshing || value == TreatRemapsAsTyping)
            {
                return;
            }

            UpdateOptions(properties => properties.TreatRemapsAsTyping = value);
        }
    }

    public void LaunchEditor()
    {
        if (!CanLaunchEditor)
        {
            return;
        }

        HasEditorLaunchError = false;
        try
        {
            _launchEditor();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            Logger.LogError("Could not launch the Text Expander editor.", ex);
            HasEditorLaunchError = true;
        }
    }

    public void RefreshEnabledState()
    {
        _isRefreshing = true;
        try
        {
            _policy = _getPolicy();
            _isEnabled = IsEnabledGpoConfigured ? _policy == GpoRuleConfigured.Enabled : _repository.SettingsConfig.Enabled.TextExpander;
            try
            {
                // Read-only: replacing an unreadable file with defaults would reset every option and the snippet folder.
                _settings = _settingsUtils.GetSettingsOrDefaultReadOnly<TextExpanderSettings>(TextExpanderSettings.ModuleName);
                HasSettingsReadError = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                Logger.LogError("Could not read Text Expander options.", ex);
                _settings = new TextExpanderSettings();
                HasSettingsReadError = true;
            }

            OnPropertyChanged(string.Empty);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    // Given the PowerToys runner, the editor closes with it, as Settings and the other PowerToys windows do.
    private static void LaunchEditorProcess(int runnerProcessId)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "PowerToys.TextExpander.Editor.exe");
        var startInfo = new ProcessStartInfo(path) { UseShellExecute = true };
        if (runnerProcessId > 0)
        {
            startInfo.Arguments = "--runner-pid:" + runnerProcessId.ToString(CultureInfo.InvariantCulture);
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("The Text Expander editor process could not be started.");
    }

    private void UpdateOptions(Action<TextExpanderProperties> update, [CallerMemberName] string propertyName = null)
    {
        HasSettingsSaveError = false;
        bool hadReadError = HasSettingsReadError;
        try
        {
            _settings = _settingsUtils.UpdateOptions(update);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            Logger.LogError("Could not save Text Expander options.", ex);
            HasSettingsSaveError = true;
            OnPropertyChanged(propertyName);
            return;
        }

        if (hadReadError)
        {
            _isRefreshing = true;
            try
            {
                HasSettingsReadError = false;
                OnPropertyChanged(string.Empty);
            }
            finally
            {
                _isRefreshing = false;
            }

            return;
        }

        OnPropertyChanged(propertyName);
    }
}
