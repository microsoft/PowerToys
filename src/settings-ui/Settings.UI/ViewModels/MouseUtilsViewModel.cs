// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    public partial class MouseUtilsViewModel : PageViewModelBase
    {
        protected override string ModuleName => "MouseUtils";

        private SettingsUtils SettingsUtils { get; set; }

        private GeneralSettings GeneralSettingsConfig { get; set; }

        public MouseUtilsViewModel(SettingsUtils settingsUtils, ISettingsRepository<GeneralSettings> settingsRepository, ISettingsRepository<AutoHideCursorSettings> autoHideCursorSettingsRepository, ISettingsRepository<FindMyMouseSettings> findMyMouseSettingsRepository, ISettingsRepository<MouseHighlighterSettings> mouseHighlighterSettingsRepository, ISettingsRepository<MouseJumpSettings> mouseJumpSettingsRepository, ISettingsRepository<MousePointerCrosshairsSettings> mousePointerCrosshairsSettingsRepository, ISettingsRepository<CursorWrapSettings> cursorWrapSettingsRepository, ISettingsRepository<MouseButtonLockSettings> mouseButtonLockSettingsRepository, Func<string, int> ipcMSGCallBackFunc)
        {
            SettingsUtils = settingsUtils;

            // To obtain the general settings configurations of PowerToys Settings.
            ArgumentNullException.ThrowIfNull(settingsRepository);

            GeneralSettingsConfig = settingsRepository.SettingsConfig;

            InitializeEnabledValues();

            this.InitializeAutoHideCursorSettings(autoHideCursorSettingsRepository);
            this.InitializeFindMyMouseSettings(findMyMouseSettingsRepository);
            this.InitializeMouseHighlighterSettings(mouseHighlighterSettingsRepository);
            this.InitializeMouseJumpSettings(mouseJumpSettingsRepository);
            this.InitializeMousePointerCrosshairsSettings(mousePointerCrosshairsSettingsRepository);
            this.InitializeCursorWrapSettings(cursorWrapSettingsRepository);
            this.InitializeMouseButtonLockSettings(mouseButtonLockSettingsRepository);

            // set the callback functions value to handle outgoing IPC message.
            SendConfigMSG = ipcMSGCallBackFunc;
        }

        private void InitializeEnabledValues()
        {
            this.InitializeAutoHideCursorEnabledValues();
            this.InitializeFindMyMouseEnabledValues();
            this.InitializeMouseHighlighterEnabledValues();
            this.InitializeMouseJumpEnabledValues();
            this.InitializeMousePointerCrosshairsEnabledValues();
            this.InitializeCursorWrapEnabledValues();
            this.InitializeMouseButtonLockEnabledValues();
        }

        public override Dictionary<string, HotkeySettings[]> GetAllHotkeySettings()
        {
            var hotkeysDict = new Dictionary<string, HotkeySettings[]>
            {
                [FindMyMouseSettings.ModuleName] = [FindMyMouseActivationShortcut],
                [MouseHighlighterSettings.ModuleName] = [MouseHighlighterActivationShortcut],
                [MousePointerCrosshairsSettings.ModuleName] = [
                    MousePointerCrosshairsActivationShortcut,
                    GlidingCursorActivationShortcut],
                [MouseJumpSettings.ModuleName] = [MouseJumpActivationShortcut],
                [CursorWrapSettings.ModuleName] = [CursorWrapActivationShortcut],
            };

            return hotkeysDict;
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

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // The settings object is shared, so a view model that stays subscribed would keep
                // re-sending and re-saving Mouse Jump's settings after its page has gone.
                MouseJumpSettingsConfig.Properties.ThumbnailSize.PropertyChanged -= MouseJumpThumbnailSizePropertyChanged;
            }

            base.Dispose(disposing);
        }

        private Func<string, int> SendConfigMSG { get; }
    }
}
