// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.CompilerServices;

using global::PowerToys.GPOWrapper;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    public partial class MouseUtilsViewModel : PageViewModelBase
    {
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

        private MousePointerCrosshairsSettings MousePointerCrosshairsSettingsConfig { get; set; }

        private void InitializeMousePointerCrosshairsSettings(ISettingsRepository<MousePointerCrosshairsSettings> mousePointerCrosshairsSettingsRepository)
        {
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
        }

        private void InitializeMousePointerCrosshairsEnabledValues()
        {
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
    }
}
