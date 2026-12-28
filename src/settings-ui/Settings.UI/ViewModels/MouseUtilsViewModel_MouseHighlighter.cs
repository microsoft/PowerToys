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

        private MouseHighlighterSettings MouseHighlighterSettingsConfig { get; set; }

        private void InitializeMouseHighlighterSettings(ISettingsRepository<MouseHighlighterSettings> mouseHighlighterSettingsRepository)
        {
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
        }

        private void InitializeMouseHighlighterEnabledValues()
        {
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

        public void NotifyMouseHighlighterPropertyChanged([CallerMemberName] string propertyName = null)
        {
            OnPropertyChanged(propertyName);

            SndMouseHighlighterSettings outsettings = new SndMouseHighlighterSettings(MouseHighlighterSettingsConfig);
            SndModuleSettings<SndMouseHighlighterSettings> ipcMessage = new SndModuleSettings<SndMouseHighlighterSettings>(outsettings);
            SendConfigMSG(ipcMessage.ToJsonString());
            SettingsUtils.SaveSettings(MouseHighlighterSettingsConfig.ToJsonString(), MouseHighlighterSettings.ModuleName);
        }
    }
}
