// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using global::PowerToys.GPOWrapper;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.Utilities;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    public partial class MouseUtilsViewModel : PageViewModelBase
    {
        protected override string ModuleName => "MouseUtils";

        private SettingsUtils SettingsUtils { get; set; }

        private GeneralSettings GeneralSettingsConfig { get; set; }

        private AutoHideCursorSettings AutoHideCursorSettingsConfig { get; set; }

        private FindMyMouseSettings FindMyMouseSettingsConfig { get; set; }

        private MouseHighlighterSettings MouseHighlighterSettingsConfig { get; set; }

        private MousePointerCrosshairsSettings MousePointerCrosshairsSettingsConfig { get; set; }

        private CursorWrapSettings CursorWrapSettingsConfig { get; set; }

        private MouseButtonLockSettings MouseButtonLockSettingsConfig { get; set; }

        public MouseUtilsViewModel(SettingsUtils settingsUtils, ISettingsRepository<GeneralSettings> settingsRepository, ISettingsRepository<AutoHideCursorSettings> autoHideCursorSettingsRepository, ISettingsRepository<FindMyMouseSettings> findMyMouseSettingsRepository, ISettingsRepository<MouseHighlighterSettings> mouseHighlighterSettingsRepository, ISettingsRepository<MouseJumpSettings> mouseJumpSettingsRepository, ISettingsRepository<MousePointerCrosshairsSettings> mousePointerCrosshairsSettingsRepository, ISettingsRepository<CursorWrapSettings> cursorWrapSettingsRepository, ISettingsRepository<MouseButtonLockSettings> mouseButtonLockSettingsRepository, Func<string, int> ipcMSGCallBackFunc)
        {
            SettingsUtils = settingsUtils;

            // To obtain the general settings configurations of PowerToys Settings.
            ArgumentNullException.ThrowIfNull(settingsRepository);

            GeneralSettingsConfig = settingsRepository.SettingsConfig;

            InitializeEnabledValues();

            ArgumentNullException.ThrowIfNull(autoHideCursorSettingsRepository);

            AutoHideCursorSettingsConfig = autoHideCursorSettingsRepository.SettingsConfig;
            AutoHideCursorSettingsConfig.UpgradeSettingsConfiguration();
            _autoHideCursorHideOnTyping = AutoHideCursorSettingsConfig.Properties.HideOnTyping.Value;
            _autoHideCursorHideOnIdle = AutoHideCursorSettingsConfig.Properties.HideOnIdle.Value;
            _autoHideCursorIdleDelaySeconds = Math.Clamp(
                AutoHideCursorSettingsConfig.Properties.IdleDelayMs.Value,
                AutoHideCursorProperties.MinimumIdleDelayMs,
                AutoHideCursorProperties.MaximumIdleDelayMs) / 1000;

            // To obtain the find my mouse settings, if the file exists.
            // If not, to create a file with the default settings and to return the default configurations.
            ArgumentNullException.ThrowIfNull(findMyMouseSettingsRepository);

            FindMyMouseSettingsConfig = findMyMouseSettingsRepository.SettingsConfig;
            _findMyMouseActivationMethod = FindMyMouseSettingsConfig.Properties.ActivationMethod.Value < 4 ? FindMyMouseSettingsConfig.Properties.ActivationMethod.Value : 0;
            _findMyMouseIncludeWinKey = FindMyMouseSettingsConfig.Properties.IncludeWinKey.Value;
            _findMyMouseDoNotActivateOnGameMode = FindMyMouseSettingsConfig.Properties.DoNotActivateOnGameMode.Value;

            string backgroundColor = FindMyMouseSettingsConfig.Properties.BackgroundColor.Value;
            _findMyMouseBackgroundColor = !string.IsNullOrEmpty(backgroundColor) ? backgroundColor : "#80000000";

            string spotlightColor = FindMyMouseSettingsConfig.Properties.SpotlightColor.Value;
            _findMyMouseSpotlightColor = !string.IsNullOrEmpty(spotlightColor) ? spotlightColor : "#80FFFFFF";

            _findMyMouseSpotlightRadius = FindMyMouseSettingsConfig.Properties.SpotlightRadius.Value;
            _findMyMouseAnimationDurationMs = FindMyMouseSettingsConfig.Properties.AnimationDurationMs.Value;
            _findMyMouseSpotlightInitialZoom = FindMyMouseSettingsConfig.Properties.SpotlightInitialZoom.Value;
            _findMyMouseExcludedApps = FindMyMouseSettingsConfig.Properties.ExcludedApps.Value;
            _findMyMouseShakingMinimumDistance = FindMyMouseSettingsConfig.Properties.ShakingMinimumDistance.Value;
            _findMyMouseShakingIntervalMs = FindMyMouseSettingsConfig.Properties.ShakingIntervalMs.Value;
            _findMyMouseShakingFactor = FindMyMouseSettingsConfig.Properties.ShakingFactor.Value;

            ArgumentNullException.ThrowIfNull(mouseHighlighterSettingsRepository);

            MouseHighlighterSettingsConfig = mouseHighlighterSettingsRepository.SettingsConfig;
            string leftClickColor = MouseHighlighterSettingsConfig.Properties.LeftButtonClickColor.Value;
            _highlighterLeftButtonClickColor = !string.IsNullOrEmpty(leftClickColor) ? leftClickColor : MouseHighlighterProperties.DefaultLeftButtonClickColor;

            string rightClickColor = MouseHighlighterSettingsConfig.Properties.RightButtonClickColor.Value;
            _highlighterRightButtonClickColor = !string.IsNullOrEmpty(rightClickColor) ? rightClickColor : MouseHighlighterProperties.DefaultRightButtonClickColor;

            string alwaysColor = MouseHighlighterSettingsConfig.Properties.AlwaysColor.Value;
            _highlighterAlwaysColor = !string.IsNullOrEmpty(alwaysColor) ? alwaysColor : "#00FF0000";
            _isSpotlightModeEnabled = MouseHighlighterSettingsConfig.Properties.SpotlightMode.Value;
            _isRippleModeEnabled = MouseHighlighterSettingsConfig.Properties.RippleMode.Value;
            _rippleSize = MouseHighlighterSettingsConfig.Properties.RippleSize.Value;
            _rippleIntensity = MouseHighlighterSettingsConfig.Properties.RippleIntensity.Value;
            _rippleDurationMs = MouseHighlighterSettingsConfig.Properties.RippleDurationMs.Value;
            _rippleShowDragTrail = MouseHighlighterSettingsConfig.Properties.RippleShowDragTrail.Value;
            _rippleShowReleasePulse = MouseHighlighterSettingsConfig.Properties.RippleShowReleasePulse.Value;

            _highlighterRadius = MouseHighlighterSettingsConfig.Properties.HighlightRadius.Value;
            _highlightFadeDelayMs = MouseHighlighterSettingsConfig.Properties.HighlightFadeDelayMs.Value;
            _highlightFadeDurationMs = MouseHighlighterSettingsConfig.Properties.HighlightFadeDurationMs.Value;
            _highlighterAutoActivate = MouseHighlighterSettingsConfig.Properties.AutoActivate.Value;

            _showMouse = MouseHighlighterSettingsConfig.Properties.ShowMouse.Value;
            _showKeystrokes = MouseHighlighterSettingsConfig.Properties.ShowKeystrokes.Value;
            _keystrokeDisplayMode = MouseHighlighterSettingsConfig.Properties.KeystrokeDisplayMode.Value;
            _keystrokePosition = MouseHighlighterSettingsConfig.Properties.KeystrokePosition.Value;
            _keystrokeTimeoutMs = MouseHighlighterSettingsConfig.Properties.KeystrokeTimeoutMs.Value;
            _keystrokeTextSize = MouseHighlighterSettingsConfig.Properties.KeystrokeTextSize.Value;
            string keystrokeTextColor = MouseHighlighterSettingsConfig.Properties.KeystrokeTextColor.Value;
            _keystrokeTextColor = !string.IsNullOrEmpty(keystrokeTextColor) ? keystrokeTextColor : MouseHighlighterProperties.DefaultKeystrokeTextColor;
            string keystrokeBackgroundColor = MouseHighlighterSettingsConfig.Properties.KeystrokeBackgroundColor.Value;
            _keystrokeBackgroundColor = !string.IsNullOrEmpty(keystrokeBackgroundColor) ? keystrokeBackgroundColor : MouseHighlighterProperties.DefaultKeystrokeBackgroundColor;
            string keystrokeStrokeColor = MouseHighlighterSettingsConfig.Properties.KeystrokeStrokeColor.Value;
            _keystrokeStrokeColor = !string.IsNullOrEmpty(keystrokeStrokeColor) ? keystrokeStrokeColor : MouseHighlighterProperties.DefaultKeystrokeStrokeColor;
            _keystrokeStrokeThickness = MouseHighlighterSettingsConfig.Properties.KeystrokeStrokeThickness.Value;

            this.InitializeMouseJumpSettings(mouseJumpSettingsRepository);

            ArgumentNullException.ThrowIfNull(mousePointerCrosshairsSettingsRepository);

            MousePointerCrosshairsSettingsConfig = mousePointerCrosshairsSettingsRepository.SettingsConfig;

            string crosshairsColor = MousePointerCrosshairsSettingsConfig.Properties.CrosshairsColor.Value;
            _mousePointerCrosshairsColor = !string.IsNullOrEmpty(crosshairsColor) ? crosshairsColor : "#FF0000";

            string crosshairsBorderColor = MousePointerCrosshairsSettingsConfig.Properties.CrosshairsBorderColor.Value;
            _mousePointerCrosshairsBorderColor = !string.IsNullOrEmpty(crosshairsBorderColor) ? crosshairsBorderColor : "#FFFFFF";

            _mousePointerCrosshairsOpacity = MousePointerCrosshairsSettingsConfig.Properties.CrosshairsOpacity.Value;
            _mousePointerCrosshairsRadius = MousePointerCrosshairsSettingsConfig.Properties.CrosshairsRadius.Value;
            _mousePointerCrosshairsThickness = MousePointerCrosshairsSettingsConfig.Properties.CrosshairsThickness.Value;
            _mousePointerCrosshairsBorderSize = MousePointerCrosshairsSettingsConfig.Properties.CrosshairsBorderSize.Value;
            _mousePointerCrosshairsAutoHide = MousePointerCrosshairsSettingsConfig.Properties.CrosshairsAutoHide.Value;
            _mousePointerCrosshairsIsFixedLengthEnabled = MousePointerCrosshairsSettingsConfig.Properties.CrosshairsIsFixedLengthEnabled.Value;
            _mousePointerCrosshairsFixedLength = MousePointerCrosshairsSettingsConfig.Properties.CrosshairsFixedLength.Value;
            _mousePointerCrosshairsOrientation = MousePointerCrosshairsSettingsConfig.Properties.CrosshairsOrientation.Value;
            _mousePointerCrosshairsAutoActivate = MousePointerCrosshairsSettingsConfig.Properties.AutoActivate.Value;

            ArgumentNullException.ThrowIfNull(cursorWrapSettingsRepository);

            CursorWrapSettingsConfig = cursorWrapSettingsRepository.SettingsConfig;
            _cursorWrapAutoActivate = CursorWrapSettingsConfig.Properties.AutoActivate.Value;

            // Null-safe access in case property wasn't upgraded yet - default to TRUE
            _cursorWrapDisableWrapDuringDrag = CursorWrapSettingsConfig.Properties.DisableWrapDuringDrag?.Value ?? true;

            // Null-safe access in case property wasn't upgraded yet - default to 0 (Both)
            _cursorWrapWrapMode = CursorWrapSettingsConfig.Properties.WrapMode?.Value ?? 0;

            // Null-safe access in case property wasn't upgraded yet - default to 0 (Always)
            _cursorWrapActivationMode = CursorWrapSettingsConfig.Properties.ActivationMode?.Value ?? 0;

            // Null-safe access in case property wasn't upgraded yet - default to false
            _cursorWrapDisableOnSingleMonitor = CursorWrapSettingsConfig.Properties.DisableCursorWrapOnSingleMonitor?.Value ?? false;

            // Null-safe access in case property wasn't upgraded yet - default to false
            _cursorWrapDisableInGameMode = CursorWrapSettingsConfig.Properties.DisableCursorWrapInGameMode?.Value ?? false;

            ArgumentNullException.ThrowIfNull(mouseButtonLockSettingsRepository);

            MouseButtonLockSettingsConfig = mouseButtonLockSettingsRepository.SettingsConfig;

            // Null-safe in case a hand-edited settings.json carries explicit nulls: repair the
            // properties container and its members to their defaults so both the reads below and
            // the property setters are safe (mirrors the null-handling the CursorWrap block above
            // uses, and covers a "properties": null payload that would otherwise throw here).
            MouseButtonLockSettingsConfig.Properties ??= new MouseButtonLockProperties();
            MouseButtonLockSettingsConfig.Properties.LmbLockEnabled ??= new BoolProperty(false);
            MouseButtonLockSettingsConfig.Properties.RmbLockEnabled ??= new BoolProperty(true);
            MouseButtonLockSettingsConfig.Properties.MmbLockEnabled ??= new BoolProperty(false);
            MouseButtonLockSettingsConfig.Properties.HoldDurationMs ??= new IntProperty(1200);
            MouseButtonLockSettingsConfig.Properties.MoveCancelPixels ??= new IntProperty(5);

            _mouseButtonLockLmbEnabled = MouseButtonLockSettingsConfig.Properties.LmbLockEnabled.Value;
            _mouseButtonLockRmbEnabled = MouseButtonLockSettingsConfig.Properties.RmbLockEnabled.Value;
            _mouseButtonLockMmbEnabled = MouseButtonLockSettingsConfig.Properties.MmbLockEnabled.Value;
            _mouseButtonLockHoldDurationMs = MouseButtonLockSettingsConfig.Properties.HoldDurationMs.Value;
            _mouseButtonLockMoveCancelPixels = MouseButtonLockSettingsConfig.Properties.MoveCancelPixels.Value;

            int isEnabled = 0;

            Utilities.NativeMethods.SystemParametersInfo(Utilities.NativeMethods.SPI_GETCLIENTAREAANIMATION, 0, ref isEnabled, 0);
            _isAnimationEnabledBySystem = isEnabled != 0;

            // set the callback functions value to handle outgoing IPC message.
            SendConfigMSG = ipcMSGCallBackFunc;
        }

        private void InitializeEnabledValues()
        {
            _autoHideCursorEnabledGpoRuleConfiguration = GPOWrapper.GetConfiguredAutoHideCursorEnabledValue();
            _autoHideCursorEnabledStateIsGPOConfigured =
                _autoHideCursorEnabledGpoRuleConfiguration == GpoRuleConfigured.Disabled ||
                _autoHideCursorEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            if (_autoHideCursorEnabledGpoRuleConfiguration == GpoRuleConfigured.Disabled || _autoHideCursorEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled)
            {
                _isAutoHideCursorEnabled = _autoHideCursorEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            }
            else
            {
                _isAutoHideCursorEnabled = GeneralSettingsConfig.Enabled.AutoHideCursor;
            }

            _findMyMouseEnabledGpoRuleConfiguration = GPOWrapper.GetConfiguredFindMyMouseEnabledValue();
            if (_findMyMouseEnabledGpoRuleConfiguration == GpoRuleConfigured.Disabled || _findMyMouseEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled)
            {
                // Get the enabled state from GPO.
                _findMyMouseEnabledStateIsGPOConfigured = true;
                _isFindMyMouseEnabled = _findMyMouseEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            }
            else
            {
                _isFindMyMouseEnabled = GeneralSettingsConfig.Enabled.FindMyMouse;
            }

            _highlighterEnabledGpoRuleConfiguration = GPOWrapper.GetConfiguredMouseHighlighterEnabledValue();
            if (_highlighterEnabledGpoRuleConfiguration == GpoRuleConfigured.Disabled || _highlighterEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled)
            {
                // Get the enabled state from GPO.
                _highlighterEnabledStateIsGPOConfigured = true;
                _isMouseHighlighterEnabled = _highlighterEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            }
            else
            {
                _isMouseHighlighterEnabled = GeneralSettingsConfig.Enabled.MouseHighlighter;
            }

            this.InitializeMouseJumpEnabledValues();

            _mousePointerCrosshairsEnabledGpoRuleConfiguration = GPOWrapper.GetConfiguredMousePointerCrosshairsEnabledValue();
            if (_mousePointerCrosshairsEnabledGpoRuleConfiguration == GpoRuleConfigured.Disabled || _mousePointerCrosshairsEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled)
            {
                // Get the enabled state from GPO.
                _mousePointerCrosshairsEnabledStateGPOConfigured = true;
                _isMousePointerCrosshairsEnabled = _mousePointerCrosshairsEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            }
            else
            {
                _isMousePointerCrosshairsEnabled = GeneralSettingsConfig.Enabled.MousePointerCrosshairs;
            }

            _cursorWrapEnabledGpoRuleConfiguration = GPOWrapper.GetConfiguredCursorWrapEnabledValue();
            if (_cursorWrapEnabledGpoRuleConfiguration == GpoRuleConfigured.Disabled || _cursorWrapEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled)
            {
                // Get the enabled state from GPO.
                _cursorWrapEnabledStateIsGPOConfigured = true;
                _isCursorWrapEnabled = _cursorWrapEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            }
            else
            {
                _isCursorWrapEnabled = GeneralSettingsConfig.Enabled.CursorWrap;
            }

            _mouseButtonLockEnabledGpoRuleConfiguration = GPOWrapper.GetConfiguredMouseButtonLockEnabledValue();
            if (_mouseButtonLockEnabledGpoRuleConfiguration == GpoRuleConfigured.Disabled || _mouseButtonLockEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled)
            {
                // Get the enabled state from GPO.
                _mouseButtonLockEnabledStateIsGPOConfigured = true;
                _isMouseButtonLockEnabled = _mouseButtonLockEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            }
            else
            {
                // Clear the cached flag so a policy retracted between refreshes (Enabled/Disabled
                // back to Not Configured) re-enables the toggle instead of leaving it marked as
                // policy-managed.
                _mouseButtonLockEnabledStateIsGPOConfigured = false;
                _isMouseButtonLockEnabled = GeneralSettingsConfig.Enabled.MouseButtonLock;
            }
        }

        public override Dictionary<string, HotkeySettings[]> GetAllHotkeySettings()
        {
            var hotkeysDict = new Dictionary<string, HotkeySettings[]>
            {
                [FindMyMouseSettings.ModuleName] = [FindMyMouseActivationShortcut],
                [MouseHighlighterSettings.ModuleName] = [
                    MouseHighlighterActivationShortcut,
                    KeystrokeSwitchMonitorHotkey,
                    KeystrokeSwitchDisplayModeHotkey],
                [MousePointerCrosshairsSettings.ModuleName] = [
                    MousePointerCrosshairsActivationShortcut,
                    GlidingCursorActivationShortcut],
                [MouseJumpSettings.ModuleName] = [MouseJumpActivationShortcut],
                [CursorWrapSettings.ModuleName] = [CursorWrapActivationShortcut],
            };

            return hotkeysDict;
        }

        public bool IsFindMyMouseEnabled
        {
            get => _isFindMyMouseEnabled;
            set
            {
                if (_findMyMouseEnabledStateIsGPOConfigured)
                {
                    // If it's GPO configured, shouldn't be able to change this state.
                    return;
                }

                if (_isFindMyMouseEnabled != value)
                {
                    _isFindMyMouseEnabled = value;

                    GeneralSettingsConfig.Enabled.FindMyMouse = value;
                    OnPropertyChanged(nameof(IsFindMyMouseEnabled));

                    OutGoingGeneralSettings outgoing = new OutGoingGeneralSettings(GeneralSettingsConfig);
                    SendConfigMSG(outgoing.ToString());

                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public bool IsFindMyMouseEnabledGpoConfigured
        {
            get => _findMyMouseEnabledStateIsGPOConfigured;
        }

        public int FindMyMouseActivationMethod
        {
            get
            {
                return _findMyMouseActivationMethod;
            }

            set
            {
                if (value != _findMyMouseActivationMethod)
                {
                    _findMyMouseActivationMethod = value;
                    FindMyMouseSettingsConfig.Properties.ActivationMethod.Value = value;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public bool FindMyMouseIncludeWinKey
        {
            get
            {
                return _findMyMouseIncludeWinKey;
            }

            set
            {
                if (_findMyMouseIncludeWinKey != value)
                {
                    _findMyMouseIncludeWinKey = value;
                    FindMyMouseSettingsConfig.Properties.IncludeWinKey.Value = value;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public HotkeySettings FindMyMouseActivationShortcut
        {
            get
            {
                return FindMyMouseSettingsConfig.Properties.ActivationShortcut;
            }

            set
            {
                if (FindMyMouseSettingsConfig.Properties.ActivationShortcut != value)
                {
                    FindMyMouseSettingsConfig.Properties.ActivationShortcut = value ?? FindMyMouseSettingsConfig.Properties.DefaultActivationShortcut;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public bool FindMyMouseDoNotActivateOnGameMode
        {
            get
            {
                return _findMyMouseDoNotActivateOnGameMode;
            }

            set
            {
                if (_findMyMouseDoNotActivateOnGameMode != value)
                {
                    _findMyMouseDoNotActivateOnGameMode = value;
                    FindMyMouseSettingsConfig.Properties.DoNotActivateOnGameMode.Value = value;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public string FindMyMouseBackgroundColor
        {
            get
            {
                return _findMyMouseBackgroundColor;
            }

            set
            {
                value = (value != null) ? SettingsUtilities.ToARGBHex(value) : "#FF000000";
                if (!value.Equals(_findMyMouseBackgroundColor, StringComparison.OrdinalIgnoreCase))
                {
                    _findMyMouseBackgroundColor = value;
                    FindMyMouseSettingsConfig.Properties.BackgroundColor.Value = value;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public string FindMyMouseSpotlightColor
        {
            get
            {
                return _findMyMouseSpotlightColor;
            }

            set
            {
                value = (value != null) ? SettingsUtilities.ToARGBHex(value) : "#FFFFFFFF";
                if (!value.Equals(_findMyMouseSpotlightColor, StringComparison.OrdinalIgnoreCase))
                {
                    _findMyMouseSpotlightColor = value;
                    FindMyMouseSettingsConfig.Properties.SpotlightColor.Value = value;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public int FindMyMouseSpotlightRadius
        {
            get
            {
                return _findMyMouseSpotlightRadius;
            }

            set
            {
                if (value != _findMyMouseSpotlightRadius)
                {
                    _findMyMouseSpotlightRadius = value;
                    FindMyMouseSettingsConfig.Properties.SpotlightRadius.Value = value;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public bool IsAnimationEnabledBySystem
        {
            get
            {
                return _isAnimationEnabledBySystem;
            }

            set
            {
                _isAnimationEnabledBySystem = value;
            }
        }

        public int FindMyMouseAnimationDurationMs
        {
            get
            {
                return _findMyMouseAnimationDurationMs;
            }

            set
            {
                if (value != _findMyMouseAnimationDurationMs)
                {
                    _findMyMouseAnimationDurationMs = value;
                    FindMyMouseSettingsConfig.Properties.AnimationDurationMs.Value = value;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public int FindMyMouseSpotlightInitialZoom
        {
            get
            {
                return _findMyMouseSpotlightInitialZoom;
            }

            set
            {
                if (value != _findMyMouseSpotlightInitialZoom)
                {
                    _findMyMouseSpotlightInitialZoom = value;
                    FindMyMouseSettingsConfig.Properties.SpotlightInitialZoom.Value = value;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public string FindMyMouseExcludedApps
        {
            get
            {
                return _findMyMouseExcludedApps;
            }

            set
            {
                if (value != _findMyMouseExcludedApps)
                {
                    _findMyMouseExcludedApps = value;
                    FindMyMouseSettingsConfig.Properties.ExcludedApps.Value = value;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public int FindMyMouseShakingMinimumDistance
        {
            get
            {
                return _findMyMouseShakingMinimumDistance;
            }

            set
            {
                if (value != _findMyMouseShakingMinimumDistance)
                {
                    _findMyMouseShakingMinimumDistance = value;
                    FindMyMouseSettingsConfig.Properties.ShakingMinimumDistance.Value = value;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public int FindMyMouseShakingIntervalMs
        {
            get
            {
                return _findMyMouseShakingIntervalMs;
            }

            set
            {
                if (value != _findMyMouseShakingIntervalMs)
                {
                    _findMyMouseShakingIntervalMs = value;
                    FindMyMouseSettingsConfig.Properties.ShakingIntervalMs.Value = value;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public int FindMyMouseShakingFactor
        {
            get
            {
                return _findMyMouseShakingFactor;
            }

            set
            {
                if (value != _findMyMouseShakingFactor)
                {
                    _findMyMouseShakingFactor = value;
                    FindMyMouseSettingsConfig.Properties.ShakingFactor.Value = value;
                    NotifyFindMyMousePropertyChanged();
                }
            }
        }

        public void NotifyFindMyMousePropertyChanged([CallerMemberName] string propertyName = null)
        {
            OnPropertyChanged(propertyName);

            SndFindMyMouseSettings outsettings = new SndFindMyMouseSettings(FindMyMouseSettingsConfig);
            SndModuleSettings<SndFindMyMouseSettings> ipcMessage = new SndModuleSettings<SndFindMyMouseSettings>(outsettings);
            SendConfigMSG(ipcMessage.ToJsonString());
            SettingsUtils.SaveSettings(FindMyMouseSettingsConfig.ToJsonString(), FindMyMouseSettings.ModuleName);
        }

        public bool IsMouseHighlighterEnabled
        {
            get => _isMouseHighlighterEnabled;
            set
            {
                if (_highlighterEnabledStateIsGPOConfigured)
                {
                    // If it's GPO configured, shouldn't be able to change this state.
                    return;
                }

                if (_isMouseHighlighterEnabled != value)
                {
                    _isMouseHighlighterEnabled = value;

                    GeneralSettingsConfig.Enabled.MouseHighlighter = value;
                    OnPropertyChanged(nameof(_isMouseHighlighterEnabled));

                    OutGoingGeneralSettings outgoing = new OutGoingGeneralSettings(GeneralSettingsConfig);
                    SendConfigMSG(outgoing.ToString());

                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public bool IsHighlighterEnabledGpoConfigured
        {
            get => _highlighterEnabledStateIsGPOConfigured;
        }

        public HotkeySettings MouseHighlighterActivationShortcut
        {
            get
            {
                return MouseHighlighterSettingsConfig.Properties.ActivationShortcut;
            }

            set
            {
                if (MouseHighlighterSettingsConfig.Properties.ActivationShortcut != value)
                {
                    MouseHighlighterSettingsConfig.Properties.ActivationShortcut = value ?? MouseHighlighterSettingsConfig.Properties.DefaultActivationShortcut;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public string MouseHighlighterLeftButtonClickColor
        {
            get
            {
                return _highlighterLeftButtonClickColor;
            }

            set
            {
                value = SettingsUtilities.ToARGBHex(value);
                if (!value.Equals(_highlighterLeftButtonClickColor, StringComparison.OrdinalIgnoreCase))
                {
                    _highlighterLeftButtonClickColor = value;
                    MouseHighlighterSettingsConfig.Properties.LeftButtonClickColor.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public string MouseHighlighterRightButtonClickColor
        {
            get
            {
                return _highlighterRightButtonClickColor;
            }

            set
            {
                value = SettingsUtilities.ToARGBHex(value);
                if (!value.Equals(_highlighterRightButtonClickColor, StringComparison.OrdinalIgnoreCase))
                {
                    _highlighterRightButtonClickColor = value;
                    MouseHighlighterSettingsConfig.Properties.RightButtonClickColor.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public string MouseHighlighterAlwaysColor
        {
            get
            {
                return _highlighterAlwaysColor;
            }

            set
            {
                value = SettingsUtilities.ToARGBHex(value);
                if (!value.Equals(_highlighterAlwaysColor, StringComparison.OrdinalIgnoreCase))
                {
                    _highlighterAlwaysColor = value;
                    MouseHighlighterSettingsConfig.Properties.AlwaysColor.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public bool IsSpotlightModeEnabled
        {
            get => _isSpotlightModeEnabled;
            set
            {
                if (_isSpotlightModeEnabled != value)
                {
                    _isSpotlightModeEnabled = value;
                    MouseHighlighterSettingsConfig.Properties.SpotlightMode.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public bool IsRippleModeEnabled
        {
            get => _isRippleModeEnabled;
            set
            {
                if (_isRippleModeEnabled != value)
                {
                    _isRippleModeEnabled = value;
                    MouseHighlighterSettingsConfig.Properties.RippleMode.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        // ComboBox index for the highlight mode selector.
        // 0 = Spotlight, 1 = Circle, 2 = Ripple
        public int HighlightModeIndex
        {
            get
            {
                if (_isSpotlightModeEnabled)
                {
                    return 0;
                }

                return _isRippleModeEnabled ? 2 : 1;
            }

            set
            {
                bool spotlight = value == 0;
                bool ripple = value == 2;
                bool changed = false;

                if (_isSpotlightModeEnabled != spotlight)
                {
                    _isSpotlightModeEnabled = spotlight;
                    MouseHighlighterSettingsConfig.Properties.SpotlightMode.Value = spotlight;
                    OnPropertyChanged(nameof(IsSpotlightModeEnabled));
                    changed = true;
                }

                if (_isRippleModeEnabled != ripple)
                {
                    _isRippleModeEnabled = ripple;
                    MouseHighlighterSettingsConfig.Properties.RippleMode.Value = ripple;
                    OnPropertyChanged(nameof(IsRippleModeEnabled));
                    changed = true;
                }

                if (changed)
                {
                    OnPropertyChanged(nameof(HighlightModeIndex));
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public int MouseHighlighterRadius
        {
            get
            {
                return _highlighterRadius;
            }

            set
            {
                if (value != _highlighterRadius)
                {
                    _highlighterRadius = value;
                    MouseHighlighterSettingsConfig.Properties.HighlightRadius.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public int MouseHighlighterFadeDelayMs
        {
            get
            {
                return _highlightFadeDelayMs;
            }

            set
            {
                if (value != _highlightFadeDelayMs)
                {
                    _highlightFadeDelayMs = value;
                    MouseHighlighterSettingsConfig.Properties.HighlightFadeDelayMs.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public int MouseHighlighterFadeDurationMs
        {
            get
            {
                return _highlightFadeDurationMs;
            }

            set
            {
                if (value != _highlightFadeDurationMs)
                {
                    _highlightFadeDurationMs = value;
                    MouseHighlighterSettingsConfig.Properties.HighlightFadeDurationMs.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public bool MouseHighlighterAutoActivate
        {
            get
            {
                return _highlighterAutoActivate;
            }

            set
            {
                if (value != _highlighterAutoActivate)
                {
                    _highlighterAutoActivate = value;
                    MouseHighlighterSettingsConfig.Properties.AutoActivate.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public int RippleSize
        {
            get => _rippleSize;
            set
            {
                if (value != _rippleSize)
                {
                    _rippleSize = value;
                    MouseHighlighterSettingsConfig.Properties.RippleSize.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public double RippleIntensity
        {
            get => _rippleIntensity;
            set
            {
                if (value != _rippleIntensity)
                {
                    _rippleIntensity = value;
                    MouseHighlighterSettingsConfig.Properties.RippleIntensity.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public int RippleDurationMs
        {
            get => _rippleDurationMs;
            set
            {
                if (value != _rippleDurationMs)
                {
                    _rippleDurationMs = value;
                    MouseHighlighterSettingsConfig.Properties.RippleDurationMs.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public bool RippleShowDragTrail
        {
            get => _rippleShowDragTrail;
            set
            {
                if (value != _rippleShowDragTrail)
                {
                    _rippleShowDragTrail = value;
                    MouseHighlighterSettingsConfig.Properties.RippleShowDragTrail.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public bool RippleShowReleasePulse
        {
            get => _rippleShowReleasePulse;
            set
            {
                if (value != _rippleShowReleasePulse)
                {
                    _rippleShowReleasePulse = value;
                    MouseHighlighterSettingsConfig.Properties.RippleShowReleasePulse.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public bool ShowMouse
        {
            get => _showMouse;
            set
            {
                if (value != _showMouse)
                {
                    _showMouse = value;
                    MouseHighlighterSettingsConfig.Properties.ShowMouse.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public bool ShowKeystrokes
        {
            get => _showKeystrokes;
            set
            {
                if (value != _showKeystrokes)
                {
                    _showKeystrokes = value;
                    MouseHighlighterSettingsConfig.Properties.ShowKeystrokes.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public HotkeySettings KeystrokeSwitchMonitorHotkey
        {
            get => MouseHighlighterSettingsConfig.Properties.KeystrokeSwitchMonitorHotkey;
            set
            {
                if (MouseHighlighterSettingsConfig.Properties.KeystrokeSwitchMonitorHotkey != value)
                {
                    MouseHighlighterSettingsConfig.Properties.KeystrokeSwitchMonitorHotkey = value ?? new HotkeySettings();
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public HotkeySettings KeystrokeSwitchDisplayModeHotkey
        {
            get => MouseHighlighterSettingsConfig.Properties.KeystrokeSwitchDisplayModeHotkey;
            set
            {
                if (MouseHighlighterSettingsConfig.Properties.KeystrokeSwitchDisplayModeHotkey != value)
                {
                    MouseHighlighterSettingsConfig.Properties.KeystrokeSwitchDisplayModeHotkey = value ?? new HotkeySettings();
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public int KeystrokeDisplayMode
        {
            get => _keystrokeDisplayMode;
            set
            {
                if (value != _keystrokeDisplayMode)
                {
                    _keystrokeDisplayMode = value;
                    MouseHighlighterSettingsConfig.Properties.KeystrokeDisplayMode.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public int KeystrokePosition
        {
            get => _keystrokePosition;
            set
            {
                if (value != _keystrokePosition)
                {
                    _keystrokePosition = value;
                    MouseHighlighterSettingsConfig.Properties.KeystrokePosition.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public int KeystrokeTimeoutMs
        {
            get => _keystrokeTimeoutMs;
            set
            {
                if (value != _keystrokeTimeoutMs)
                {
                    _keystrokeTimeoutMs = value;
                    MouseHighlighterSettingsConfig.Properties.KeystrokeTimeoutMs.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public int KeystrokeTextSize
        {
            get => _keystrokeTextSize;
            set
            {
                if (value != _keystrokeTextSize)
                {
                    _keystrokeTextSize = value;
                    MouseHighlighterSettingsConfig.Properties.KeystrokeTextSize.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public string KeystrokeTextColor
        {
            get => _keystrokeTextColor;
            set
            {
                value = SettingsUtilities.ToARGBHex(value);
                if (!value.Equals(_keystrokeTextColor, StringComparison.OrdinalIgnoreCase))
                {
                    _keystrokeTextColor = value;
                    MouseHighlighterSettingsConfig.Properties.KeystrokeTextColor.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public string KeystrokeBackgroundColor
        {
            get => _keystrokeBackgroundColor;
            set
            {
                value = SettingsUtilities.ToARGBHex(value);
                if (!value.Equals(_keystrokeBackgroundColor, StringComparison.OrdinalIgnoreCase))
                {
                    _keystrokeBackgroundColor = value;
                    MouseHighlighterSettingsConfig.Properties.KeystrokeBackgroundColor.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public string KeystrokeStrokeColor
        {
            get => _keystrokeStrokeColor;
            set
            {
                value = SettingsUtilities.ToARGBHex(value);
                if (!value.Equals(_keystrokeStrokeColor, StringComparison.OrdinalIgnoreCase))
                {
                    _keystrokeStrokeColor = value;
                    MouseHighlighterSettingsConfig.Properties.KeystrokeStrokeColor.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public int KeystrokeStrokeThickness
        {
            get => _keystrokeStrokeThickness;
            set
            {
                if (value != _keystrokeStrokeThickness)
                {
                    _keystrokeStrokeThickness = value;
                    MouseHighlighterSettingsConfig.Properties.KeystrokeStrokeThickness.Value = value;
                    NotifyMouseHighlighterPropertyChanged();
                }
            }
        }

        public void NotifyMouseHighlighterPropertyChanged([CallerMemberName] string propertyName = null)
        {
            OnPropertyChanged(propertyName);

            SndMouseHighlighterSettings outsettings = new SndMouseHighlighterSettings(MouseHighlighterSettingsConfig);
            SndModuleSettings<SndMouseHighlighterSettings> ipcMessage = new SndModuleSettings<SndMouseHighlighterSettings>(outsettings);
            SendConfigMSG(ipcMessage.ToJsonString());
            SettingsUtils.SaveSettings(MouseHighlighterSettingsConfig.ToJsonString(), MouseHighlighterSettings.ModuleName);
        }

        public bool IsMousePointerCrosshairsEnabled
        {
            get => _isMousePointerCrosshairsEnabled;
            set
            {
                if (_mousePointerCrosshairsEnabledStateGPOConfigured)
                {
                    // If it's GPO configured, shouldn't be able to change this state.
                    return;
                }

                if (_isMousePointerCrosshairsEnabled != value)
                {
                    _isMousePointerCrosshairsEnabled = value;

                    GeneralSettingsConfig.Enabled.MousePointerCrosshairs = value;
                    OnPropertyChanged(nameof(_isMousePointerCrosshairsEnabled));

                    OutGoingGeneralSettings outgoing = new OutGoingGeneralSettings(GeneralSettingsConfig);
                    SendConfigMSG(outgoing.ToString());

                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public bool IsMousePointerCrosshairsEnabledGpoConfigured
        {
            get => _mousePointerCrosshairsEnabledStateGPOConfigured;
        }

        public HotkeySettings MousePointerCrosshairsActivationShortcut
        {
            get
            {
                return MousePointerCrosshairsSettingsConfig.Properties.ActivationShortcut;
            }

            set
            {
                if (MousePointerCrosshairsSettingsConfig.Properties.ActivationShortcut != value)
                {
                    MousePointerCrosshairsSettingsConfig.Properties.ActivationShortcut = value ?? MousePointerCrosshairsSettingsConfig.Properties.DefaultActivationShortcut;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public string MousePointerCrosshairsColor
        {
            get
            {
                return _mousePointerCrosshairsColor;
            }

            set
            {
                value = SettingsUtilities.ToRGBHex(value);
                if (!value.Equals(_mousePointerCrosshairsColor, StringComparison.OrdinalIgnoreCase))
                {
                    _mousePointerCrosshairsColor = value;
                    MousePointerCrosshairsSettingsConfig.Properties.CrosshairsColor.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public int MousePointerCrosshairsOpacity
        {
            get
            {
                return _mousePointerCrosshairsOpacity;
            }

            set
            {
                if (value != _mousePointerCrosshairsOpacity)
                {
                    _mousePointerCrosshairsOpacity = value;
                    MousePointerCrosshairsSettingsConfig.Properties.CrosshairsOpacity.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public int MousePointerCrosshairsRadius
        {
            get
            {
                return _mousePointerCrosshairsRadius;
            }

            set
            {
                if (value != _mousePointerCrosshairsRadius)
                {
                    _mousePointerCrosshairsRadius = value;
                    MousePointerCrosshairsSettingsConfig.Properties.CrosshairsRadius.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public int MousePointerCrosshairsThickness
        {
            get
            {
                return _mousePointerCrosshairsThickness;
            }

            set
            {
                if (value != _mousePointerCrosshairsThickness)
                {
                    _mousePointerCrosshairsThickness = value;
                    MousePointerCrosshairsSettingsConfig.Properties.CrosshairsThickness.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public string MousePointerCrosshairsBorderColor
        {
            get
            {
                return _mousePointerCrosshairsBorderColor;
            }

            set
            {
                value = SettingsUtilities.ToRGBHex(value);
                if (!value.Equals(_mousePointerCrosshairsBorderColor, StringComparison.OrdinalIgnoreCase))
                {
                    _mousePointerCrosshairsBorderColor = value;
                    MousePointerCrosshairsSettingsConfig.Properties.CrosshairsBorderColor.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public int MousePointerCrosshairsBorderSize
        {
            get
            {
                return _mousePointerCrosshairsBorderSize;
            }

            set
            {
                if (value != _mousePointerCrosshairsBorderSize)
                {
                    _mousePointerCrosshairsBorderSize = value;
                    MousePointerCrosshairsSettingsConfig.Properties.CrosshairsBorderSize.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public bool MousePointerCrosshairsAutoHide
        {
            get
            {
                return _mousePointerCrosshairsAutoHide;
            }

            set
            {
                if (value != _mousePointerCrosshairsAutoHide)
                {
                    _mousePointerCrosshairsAutoHide = value;
                    MousePointerCrosshairsSettingsConfig.Properties.CrosshairsAutoHide.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public bool MousePointerCrosshairsIsFixedLengthEnabled
        {
            get
            {
                return _mousePointerCrosshairsIsFixedLengthEnabled;
            }

            set
            {
                if (value != _mousePointerCrosshairsIsFixedLengthEnabled)
                {
                    _mousePointerCrosshairsIsFixedLengthEnabled = value;
                    MousePointerCrosshairsSettingsConfig.Properties.CrosshairsIsFixedLengthEnabled.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public int MousePointerCrosshairsFixedLength
        {
            get
            {
                return _mousePointerCrosshairsFixedLength;
            }

            set
            {
                if (value != _mousePointerCrosshairsFixedLength)
                {
                    _mousePointerCrosshairsFixedLength = value;
                    MousePointerCrosshairsSettingsConfig.Properties.CrosshairsFixedLength.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public int MousePointerCrosshairsOrientation
        {
            get
            {
                return _mousePointerCrosshairsOrientation;
            }

            set
            {
                if (value != _mousePointerCrosshairsOrientation)
                {
                    _mousePointerCrosshairsOrientation = value;
                    MousePointerCrosshairsSettingsConfig.Properties.CrosshairsOrientation.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public bool MousePointerCrosshairsAutoActivate
        {
            get
            {
                return _mousePointerCrosshairsAutoActivate;
            }

            set
            {
                if (value != _mousePointerCrosshairsAutoActivate)
                {
                    _mousePointerCrosshairsAutoActivate = value;
                    MousePointerCrosshairsSettingsConfig.Properties.AutoActivate.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public int GlidingCursorTravelSpeed
        {
            get => MousePointerCrosshairsSettingsConfig.Properties.GlidingTravelSpeed.Value;
            set
            {
                if (MousePointerCrosshairsSettingsConfig.Properties.GlidingTravelSpeed.Value != value)
                {
                    MousePointerCrosshairsSettingsConfig.Properties.GlidingTravelSpeed.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public int GlidingCursorDelaySpeed
        {
            get => MousePointerCrosshairsSettingsConfig.Properties.GlidingDelaySpeed.Value;
            set
            {
                if (MousePointerCrosshairsSettingsConfig.Properties.GlidingDelaySpeed.Value != value)
                {
                    MousePointerCrosshairsSettingsConfig.Properties.GlidingDelaySpeed.Value = value;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public HotkeySettings GlidingCursorActivationShortcut
        {
            get
            {
                return MousePointerCrosshairsSettingsConfig.Properties.GlidingCursorActivationShortcut;
            }

            set
            {
                if (MousePointerCrosshairsSettingsConfig.Properties.GlidingCursorActivationShortcut != value)
                {
                    MousePointerCrosshairsSettingsConfig.Properties.GlidingCursorActivationShortcut = value ?? MousePointerCrosshairsSettingsConfig.Properties.DefaultGlidingCursorActivationShortcut;
                    NotifyMousePointerCrosshairsPropertyChanged();
                }
            }
        }

        public void NotifyMousePointerCrosshairsPropertyChanged([CallerMemberName] string propertyName = null)
        {
            OnPropertyChanged(propertyName);

            SndMousePointerCrosshairsSettings outsettings = new SndMousePointerCrosshairsSettings(MousePointerCrosshairsSettingsConfig);
            SndModuleSettings<SndMousePointerCrosshairsSettings> ipcMessage = new SndModuleSettings<SndMousePointerCrosshairsSettings>(outsettings);
            SendConfigMSG(ipcMessage.ToJsonString());
            SettingsUtils.SaveSettings(MousePointerCrosshairsSettingsConfig.ToJsonString(), MousePointerCrosshairsSettings.ModuleName);
        }

        public bool IsAutoHideCursorEnabled
        {
            get => _isAutoHideCursorEnabled;
            set
            {
                if (_autoHideCursorEnabledStateIsGPOConfigured)
                {
                    return;
                }

                if (_isAutoHideCursorEnabled != value)
                {
                    _isAutoHideCursorEnabled = value;
                    GeneralSettingsConfig.Enabled.AutoHideCursor = value;
                    OnPropertyChanged(nameof(IsAutoHideCursorEnabled));
                    OnPropertyChanged(nameof(IsAutoHideCursorIdleDelayEnabled));

                    OutGoingGeneralSettings outgoing = new OutGoingGeneralSettings(GeneralSettingsConfig);
                    SendConfigMSG(outgoing.ToString());
                    NotifyAutoHideCursorPropertyChanged();
                }
            }
        }

        public bool IsAutoHideCursorEnabledGpoConfigured => _autoHideCursorEnabledStateIsGPOConfigured;

        public bool AutoHideCursorHideOnTyping
        {
            get => _autoHideCursorHideOnTyping;
            set
            {
                if (_autoHideCursorHideOnTyping != value)
                {
                    _autoHideCursorHideOnTyping = value;
                    AutoHideCursorSettingsConfig.Properties.HideOnTyping.Value = value;
                    NotifyAutoHideCursorPropertyChanged();
                }
            }
        }

        public bool AutoHideCursorHideOnIdle
        {
            get => _autoHideCursorHideOnIdle;
            set
            {
                if (_autoHideCursorHideOnIdle != value)
                {
                    _autoHideCursorHideOnIdle = value;
                    AutoHideCursorSettingsConfig.Properties.HideOnIdle.Value = value;
                    OnPropertyChanged(nameof(IsAutoHideCursorIdleDelayEnabled));
                    NotifyAutoHideCursorPropertyChanged();
                }
            }
        }

        public int AutoHideCursorIdleDelaySeconds
        {
            get => _autoHideCursorIdleDelaySeconds;
            set
            {
                int normalizedValue = Math.Clamp(
                    value,
                    AutoHideCursorProperties.MinimumIdleDelayMs / 1000,
                    AutoHideCursorProperties.MaximumIdleDelayMs / 1000);
                if (_autoHideCursorIdleDelaySeconds != normalizedValue)
                {
                    _autoHideCursorIdleDelaySeconds = normalizedValue;
                    AutoHideCursorSettingsConfig.Properties.IdleDelayMs.Value = normalizedValue * 1000;
                    NotifyAutoHideCursorPropertyChanged();
                }
            }
        }

        public bool IsAutoHideCursorIdleDelayEnabled => _isAutoHideCursorEnabled && _autoHideCursorHideOnIdle;

        private void NotifyAutoHideCursorPropertyChanged([CallerMemberName] string propertyName = null)
        {
            OnPropertyChanged(propertyName);

            SndAutoHideCursorSettings outsettings = new SndAutoHideCursorSettings(AutoHideCursorSettingsConfig);
            SndModuleSettings<SndAutoHideCursorSettings> ipcMessage = new SndModuleSettings<SndAutoHideCursorSettings>(outsettings);
            SendConfigMSG(ipcMessage.ToJsonString());
            SettingsUtils.SaveSettings(AutoHideCursorSettingsConfig.ToJsonString(), AutoHideCursorSettings.ModuleName);
        }

        public bool IsCursorWrapEnabled
        {
            get => _isCursorWrapEnabled;
            set
            {
                if (_cursorWrapEnabledStateIsGPOConfigured)
                {
                    // If it's GPO configured, shouldn't be able to change this state.
                    return;
                }

                if (_isCursorWrapEnabled != value)
                {
                    _isCursorWrapEnabled = value;

                    GeneralSettingsConfig.Enabled.CursorWrap = value;
                    OnPropertyChanged(nameof(IsCursorWrapEnabled));

                    OutGoingGeneralSettings outgoing = new OutGoingGeneralSettings(GeneralSettingsConfig);
                    SendConfigMSG(outgoing.ToString());

                    NotifyCursorWrapPropertyChanged();
                }
            }
        }

        public bool IsCursorWrapEnabledGpoConfigured
        {
            get => _cursorWrapEnabledStateIsGPOConfigured;
        }

        public HotkeySettings CursorWrapActivationShortcut
        {
            get
            {
                return CursorWrapSettingsConfig.Properties.ActivationShortcut;
            }

            set
            {
                if (CursorWrapSettingsConfig.Properties.ActivationShortcut != value)
                {
                    CursorWrapSettingsConfig.Properties.ActivationShortcut = value ?? CursorWrapSettingsConfig.Properties.DefaultActivationShortcut;
                    NotifyCursorWrapPropertyChanged();
                }
            }
        }

        public bool CursorWrapAutoActivate
        {
            get
            {
                return _cursorWrapAutoActivate;
            }

            set
            {
                if (value != _cursorWrapAutoActivate)
                {
                    _cursorWrapAutoActivate = value;
                    CursorWrapSettingsConfig.Properties.AutoActivate.Value = value;
                    NotifyCursorWrapPropertyChanged();
                }
            }
        }

        public bool CursorWrapDisableWrapDuringDrag
        {
            get
            {
                return _cursorWrapDisableWrapDuringDrag;
            }

            set
            {
                if (value != _cursorWrapDisableWrapDuringDrag)
                {
                    _cursorWrapDisableWrapDuringDrag = value;

                    // Ensure the property exists before setting value
                    if (CursorWrapSettingsConfig.Properties.DisableWrapDuringDrag == null)
                    {
                        CursorWrapSettingsConfig.Properties.DisableWrapDuringDrag = new BoolProperty(value);
                    }
                    else
                    {
                        CursorWrapSettingsConfig.Properties.DisableWrapDuringDrag.Value = value;
                    }

                    NotifyCursorWrapPropertyChanged();
                }
            }
        }

        public int CursorWrapWrapMode
        {
            get
            {
                return _cursorWrapWrapMode;
            }

            set
            {
                if (value != _cursorWrapWrapMode)
                {
                    _cursorWrapWrapMode = value;

                    // Ensure the property exists before setting value
                    if (CursorWrapSettingsConfig.Properties.WrapMode == null)
                    {
                        CursorWrapSettingsConfig.Properties.WrapMode = new IntProperty(value);
                    }
                    else
                    {
                        CursorWrapSettingsConfig.Properties.WrapMode.Value = value;
                    }

                    NotifyCursorWrapPropertyChanged();
                }
            }
        }

        public int CursorWrapActivationMode
        {
            get
            {
                return _cursorWrapActivationMode;
            }

            set
            {
                if (value != _cursorWrapActivationMode)
                {
                    _cursorWrapActivationMode = value;

                    // Ensure the property exists before setting value
                    if (CursorWrapSettingsConfig.Properties.ActivationMode == null)
                    {
                        CursorWrapSettingsConfig.Properties.ActivationMode = new IntProperty(value);
                    }
                    else
                    {
                        CursorWrapSettingsConfig.Properties.ActivationMode.Value = value;
                    }

                    NotifyCursorWrapPropertyChanged();
                }
            }
        }

        public bool CursorWrapDisableOnSingleMonitor
        {
            get
            {
                return _cursorWrapDisableOnSingleMonitor;
            }

            set
            {
                if (value != _cursorWrapDisableOnSingleMonitor)
                {
                    _cursorWrapDisableOnSingleMonitor = value;

                    // Ensure the property exists before setting value
                    if (CursorWrapSettingsConfig.Properties.DisableCursorWrapOnSingleMonitor == null)
                    {
                        CursorWrapSettingsConfig.Properties.DisableCursorWrapOnSingleMonitor = new BoolProperty(value);
                    }
                    else
                    {
                        CursorWrapSettingsConfig.Properties.DisableCursorWrapOnSingleMonitor.Value = value;
                    }

                    NotifyCursorWrapPropertyChanged();
                }
            }
        }

        public bool CursorWrapDisableInGameMode
        {
            get
            {
                return _cursorWrapDisableInGameMode;
            }

            set
            {
                if (value != _cursorWrapDisableInGameMode)
                {
                    _cursorWrapDisableInGameMode = value;

                    // Ensure the property exists before setting value
                    if (CursorWrapSettingsConfig.Properties.DisableCursorWrapInGameMode == null)
                    {
                        CursorWrapSettingsConfig.Properties.DisableCursorWrapInGameMode = new BoolProperty(value);
                    }
                    else
                    {
                        CursorWrapSettingsConfig.Properties.DisableCursorWrapInGameMode.Value = value;
                    }

                    NotifyCursorWrapPropertyChanged();
                }
            }
        }

        public void NotifyCursorWrapPropertyChanged([CallerMemberName] string propertyName = null)
        {
            OnPropertyChanged(propertyName);

            SndCursorWrapSettings outsettings = new SndCursorWrapSettings(CursorWrapSettingsConfig);
            SndModuleSettings<SndCursorWrapSettings> ipcMessage = new SndModuleSettings<SndCursorWrapSettings>(outsettings);
            SendConfigMSG(ipcMessage.ToJsonString());
            SettingsUtils.SaveSettings(CursorWrapSettingsConfig.ToJsonString(), CursorWrapSettings.ModuleName);
        }

        public bool IsMouseButtonLockEnabled
        {
            get => _isMouseButtonLockEnabled;
            set
            {
                if (_mouseButtonLockEnabledStateIsGPOConfigured)
                {
                    // If it's GPO configured, shouldn't be able to change this state.
                    return;
                }

                if (_isMouseButtonLockEnabled != value)
                {
                    _isMouseButtonLockEnabled = value;

                    GeneralSettingsConfig.Enabled.MouseButtonLock = value;
                    OnPropertyChanged(nameof(IsMouseButtonLockEnabled));

                    OutGoingGeneralSettings outgoing = new OutGoingGeneralSettings(GeneralSettingsConfig);
                    SendConfigMSG(outgoing.ToString());

                    NotifyMouseButtonLockPropertyChanged();
                }
            }
        }

        public bool IsMouseButtonLockEnabledGpoConfigured
        {
            get => _mouseButtonLockEnabledStateIsGPOConfigured;
        }

        public bool MouseButtonLockLmbEnabled
        {
            get => _mouseButtonLockLmbEnabled;
            set
            {
                if (value != _mouseButtonLockLmbEnabled)
                {
                    _mouseButtonLockLmbEnabled = value;
                    MouseButtonLockSettingsConfig.Properties.LmbLockEnabled.Value = value;
                    NotifyMouseButtonLockPropertyChanged();
                }
            }
        }

        public bool MouseButtonLockRmbEnabled
        {
            get => _mouseButtonLockRmbEnabled;
            set
            {
                if (value != _mouseButtonLockRmbEnabled)
                {
                    _mouseButtonLockRmbEnabled = value;
                    MouseButtonLockSettingsConfig.Properties.RmbLockEnabled.Value = value;
                    NotifyMouseButtonLockPropertyChanged();
                }
            }
        }

        public bool MouseButtonLockMmbEnabled
        {
            get => _mouseButtonLockMmbEnabled;
            set
            {
                if (value != _mouseButtonLockMmbEnabled)
                {
                    _mouseButtonLockMmbEnabled = value;
                    MouseButtonLockSettingsConfig.Properties.MmbLockEnabled.Value = value;
                    NotifyMouseButtonLockPropertyChanged();
                }
            }
        }

        public int MouseButtonLockHoldDurationMs
        {
            get => _mouseButtonLockHoldDurationMs;
            set
            {
                if (value != _mouseButtonLockHoldDurationMs)
                {
                    _mouseButtonLockHoldDurationMs = value;
                    MouseButtonLockSettingsConfig.Properties.HoldDurationMs.Value = value;
                    NotifyMouseButtonLockPropertyChanged();
                }
            }
        }

        public int MouseButtonLockMoveCancelPixels
        {
            get => _mouseButtonLockMoveCancelPixels;
            set
            {
                if (value != _mouseButtonLockMoveCancelPixels)
                {
                    _mouseButtonLockMoveCancelPixels = value;
                    MouseButtonLockSettingsConfig.Properties.MoveCancelPixels.Value = value;
                    NotifyMouseButtonLockPropertyChanged();
                }
            }
        }

        public void NotifyMouseButtonLockPropertyChanged([CallerMemberName] string propertyName = null)
        {
            OnPropertyChanged(propertyName);

            SndMouseButtonLockSettings outsettings = new SndMouseButtonLockSettings(MouseButtonLockSettingsConfig);
            SndModuleSettings<SndMouseButtonLockSettings> ipcMessage = new SndModuleSettings<SndMouseButtonLockSettings>(outsettings);
            SendConfigMSG(ipcMessage.ToJsonString());
            SettingsUtils.SaveSettings(MouseButtonLockSettingsConfig.ToJsonString(), MouseButtonLockSettings.ModuleName);
        }

        public void RefreshEnabledState()
        {
            InitializeEnabledValues();
            OnPropertyChanged(nameof(IsAutoHideCursorEnabled));
            OnPropertyChanged(nameof(IsAutoHideCursorIdleDelayEnabled));
            OnPropertyChanged(nameof(IsFindMyMouseEnabled));
            OnPropertyChanged(nameof(IsMouseHighlighterEnabled));
            OnPropertyChanged(nameof(IsMouseJumpEnabled));
            OnPropertyChanged(nameof(IsMousePointerCrosshairsEnabled));
            OnPropertyChanged(nameof(IsCursorWrapEnabled));
            OnPropertyChanged(nameof(IsMouseButtonLockEnabled));
            OnPropertyChanged(nameof(IsMouseButtonLockEnabledGpoConfigured));
        }

        private Func<string, int> SendConfigMSG { get; }

        private GpoRuleConfigured _autoHideCursorEnabledGpoRuleConfiguration;
        private bool _autoHideCursorEnabledStateIsGPOConfigured;
        private bool _isAutoHideCursorEnabled;
        private bool _autoHideCursorHideOnTyping;
        private bool _autoHideCursorHideOnIdle;
        private int _autoHideCursorIdleDelaySeconds;

        private GpoRuleConfigured _findMyMouseEnabledGpoRuleConfiguration;
        private bool _findMyMouseEnabledStateIsGPOConfigured;
        private bool _isFindMyMouseEnabled;
        private int _findMyMouseActivationMethod;
        private bool _findMyMouseIncludeWinKey;
        private bool _findMyMouseDoNotActivateOnGameMode;
        private string _findMyMouseBackgroundColor;
        private string _findMyMouseSpotlightColor;
        private int _findMyMouseSpotlightRadius;
        private int _findMyMouseAnimationDurationMs;
        private int _findMyMouseSpotlightInitialZoom;
        private string _findMyMouseExcludedApps;
        private int _findMyMouseShakingMinimumDistance;
        private int _findMyMouseShakingIntervalMs;
        private int _findMyMouseShakingFactor;

        private GpoRuleConfigured _highlighterEnabledGpoRuleConfiguration;
        private bool _highlighterEnabledStateIsGPOConfigured;
        private bool _isMouseHighlighterEnabled;
        private string _highlighterLeftButtonClickColor;
        private string _highlighterRightButtonClickColor;
        private string _highlighterAlwaysColor;
        private bool _isSpotlightModeEnabled;
        private bool _isRippleModeEnabled;
        private int _rippleSize;
        private double _rippleIntensity;
        private int _rippleDurationMs;
        private bool _rippleShowDragTrail;
        private bool _rippleShowReleasePulse;
        private int _highlighterRadius;
        private int _highlightFadeDelayMs;
        private int _highlightFadeDurationMs;
        private bool _highlighterAutoActivate;

        private bool _showMouse;
        private bool _showKeystrokes;
        private int _keystrokeDisplayMode;
        private int _keystrokePosition;
        private int _keystrokeTimeoutMs;
        private int _keystrokeTextSize;
        private string _keystrokeTextColor;
        private string _keystrokeBackgroundColor;
        private string _keystrokeStrokeColor;
        private int _keystrokeStrokeThickness;

        private GpoRuleConfigured _mousePointerCrosshairsEnabledGpoRuleConfiguration;
        private bool _mousePointerCrosshairsEnabledStateGPOConfigured;
        private bool _isMousePointerCrosshairsEnabled;
        private string _mousePointerCrosshairsColor;
        private int _mousePointerCrosshairsOpacity;
        private int _mousePointerCrosshairsRadius;
        private int _mousePointerCrosshairsThickness;
        private string _mousePointerCrosshairsBorderColor;
        private int _mousePointerCrosshairsBorderSize;
        private bool _mousePointerCrosshairsAutoHide;
        private bool _mousePointerCrosshairsIsFixedLengthEnabled;
        private int _mousePointerCrosshairsFixedLength;
        private int _mousePointerCrosshairsOrientation;
        private bool _mousePointerCrosshairsAutoActivate;
        private bool _isAnimationEnabledBySystem;

        private GpoRuleConfigured _cursorWrapEnabledGpoRuleConfiguration;
        private bool _cursorWrapEnabledStateIsGPOConfigured;
        private bool _isCursorWrapEnabled;
        private bool _cursorWrapAutoActivate;
        private bool _cursorWrapDisableWrapDuringDrag; // Will be initialized in constructor from settings
        private int _cursorWrapWrapMode; // 0=Both, 1=VerticalOnly, 2=HorizontalOnly
        private int _cursorWrapActivationMode; // 0=Always, 1=HoldingCtrl (wraps only while held), 2=HoldingShift (wraps only while held)
        private bool _cursorWrapDisableOnSingleMonitor; // Disable cursor wrap when only one monitor is connected
        private bool _cursorWrapDisableInGameMode; // Disable cursor wrap while a fullscreen game is running

        private GpoRuleConfigured _mouseButtonLockEnabledGpoRuleConfiguration;
        private bool _mouseButtonLockEnabledStateIsGPOConfigured;
        private bool _isMouseButtonLockEnabled;
        private bool _mouseButtonLockLmbEnabled;
        private bool _mouseButtonLockRmbEnabled;
        private bool _mouseButtonLockMmbEnabled;
        private int _mouseButtonLockHoldDurationMs;
        private int _mouseButtonLockMoveCancelPixels;
    }
}
