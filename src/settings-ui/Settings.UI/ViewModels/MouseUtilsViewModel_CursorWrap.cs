// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.CompilerServices;

using global::PowerToys.GPOWrapper;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    public partial class MouseUtilsViewModel : PageViewModelBase
    {
        private GpoRuleConfigured _cursorWrapEnabledGpoRuleConfiguration;
        private bool _cursorWrapEnabledStateIsGPOConfigured;
        private bool _isCursorWrapEnabled;
        private bool _cursorWrapAutoActivate;
        private bool _cursorWrapDisableWrapDuringDrag; // Will be initialized in constructor from settings
        private int _cursorWrapWrapMode; // 0=Both, 1=VerticalOnly, 2=HorizontalOnly
        private int _cursorWrapActivationMode; // 0=Always, 1=HoldingCtrl (wraps only while held), 2=HoldingShift (wraps only while held)
        private bool _cursorWrapDisableOnSingleMonitor; // Disable cursor wrap when only one monitor is connected
        private bool _cursorWrapDisableInGameMode; // Disable cursor wrap while a fullscreen game is running

        private CursorWrapSettings CursorWrapSettingsConfig { get; set; }

        private void InitializeCursorWrapSettings(ISettingsRepository<CursorWrapSettings> cursorWrapSettingsRepository)
        {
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
        }

        private void InitializeCursorWrapEnabledValues()
        {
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
    }
}
