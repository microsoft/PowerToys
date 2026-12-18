// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Microsoft.PowerToys.Common.UI.Controls;
using Microsoft.PowerToys.Settings.UI.Controls;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.HotkeyConflicts;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.UnitTests.BackwardsCompatibility;
using Microsoft.PowerToys.Settings.UI.UnitTests.Mocks;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Settings.UI.UnitTests
{
    [TestClass]
    public class ShortcutControlTests
    {
        [TestMethod]
        [DataRow(true, State.Normal, "Normal")]
        [DataRow(true, State.Warning, "Warning")]
        [DataRow(true, State.Error, "Invalid")]
        [DataRow(false, State.Normal, "Disabled")]
        [DataRow(false, State.Warning, "Disabled")]
        [DataRow(false, State.Error, "Disabled")]
        public void KeyVisual_GetVisualStateName_DisabledTakesPrecedenceOverWarningAndError(bool isEnabled, State state, string expectedVisualState)
        {
            Assert.AreEqual(expectedVisualState, KeyVisual.GetVisualStateName(isEnabled, state));
        }

        [TestMethod]
        public void Reset_ColorPickerViewModel_PushesNullAndRestoresDefault()
        {
            var settings = new ColorPickerSettings();
            var ipcMessages = new List<string>();
            using var viewModel = CreateColorPickerViewModel(settings, msg =>
            {
                ipcMessages.Add(msg);
                return 0;
            });

            viewModel.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x4B); // Ctrl+Alt+K
            ipcMessages.Clear();

            using var control = SimulatedShortcutControl.Bind(
                viewModel,
                nameof(ColorPickerViewModel.ActivationShortcut),
                () => viewModel.ActivationShortcut,
                value => viewModel.ActivationShortcut = value);

            control.Reset();

            var expected = settings.Properties.DefaultActivationShortcut;
            Assert.AreEqual(1, control.PushedToSource.Count);
            Assert.IsNull(control.PushedToSource[0]);
            AssertHotkeyEquals(expected, viewModel.ActivationShortcut);
            AssertHotkeyEquals(expected, control.HotkeySettings);
            Assert.AreSame(viewModel.ActivationShortcut, control.HotkeySettings);
            Assert.AreSame(viewModel.ActivationShortcut, control.DependencyPropertyValue);
            Assert.AreEqual(1, ipcMessages.Count);

            // Resetting again while already at the default must push null and keep the restored default.
            control.PushedToSource.Clear();
            control.Reset();

            Assert.AreEqual(1, control.PushedToSource.Count);
            Assert.IsNull(control.PushedToSource[0]);
            AssertHotkeyEquals(expected, viewModel.ActivationShortcut);
            AssertHotkeyEquals(expected, control.HotkeySettings);
            Assert.AreSame(viewModel.ActivationShortcut, control.HotkeySettings);
        }

        [TestMethod]
        public void Reset_LightSwitchViewModel_UnsubscribesPreviousBeforeNotifyingAndAvoidsDuplicateHandlersOnStaticDefault()
        {
            var settings = new LightSwitchSettings();
            using var viewModel = CreateLightSwitchViewModel(settings);
            viewModel.ToggleThemeActivationShortcut = new HotkeySettings(false, true, true, false, 0x4C); // Ctrl+Alt+L

            using var control = SimulatedShortcutControl.Bind(
                viewModel,
                nameof(LightSwitchViewModel.ToggleThemeActivationShortcut),
                () => viewModel.ToggleThemeActivationShortcut,
                value => viewModel.ToggleThemeActivationShortcut = value);

            // First reset transitions from custom shortcut to the static readonly default.
            control.Reset();

            var staticDefault = LightSwitchProperties.DefaultToggleThemeHotkey;
            Assert.AreEqual(1, control.PushedToSource.Count);
            Assert.IsNull(control.PushedToSource[0]);
            Assert.AreSame(staticDefault, viewModel.ToggleThemeActivationShortcut);
            Assert.AreSame(staticDefault, control.HotkeySettings);

            // Resetting again while already at the static readonly default must unsubscribe before
            // pushing null so PropertyChanged handlers do not accumulate on the shared instance.
            control.PushedToSource.Clear();
            control.Reset();
            control.Reset();

            Assert.AreSame(staticDefault, control.HotkeySettings);

            bool originalHasConflict = staticDefault.HasConflict;
            try
            {
                control.ResetHotkeyPropertyChangedCalls();
                staticDefault.HasConflict = !originalHasConflict;

                Assert.AreEqual(1, control.HotkeyPropertyChangedCalls);
            }
            finally
            {
                staticDefault.HasConflict = originalHasConflict;
            }
        }

        [TestMethod]
        public void Reset_GeneralViewModel_RestoresNonNullEmptyDefault()
        {
            var settings = new GeneralSettings();
            var repository = new Mock<ISettingsRepository<GeneralSettings>>();
            repository.SetupGet(x => x.SettingsConfig).Returns(settings);

            using var viewModel = new TestGeneralViewModel(repository.Object);
            viewModel.QuickAccessShortcut = new HotkeySettings(false, true, true, false, 0x51); // Ctrl+Alt+Q

            using var control = SimulatedShortcutControl.Bind(
                viewModel,
                nameof(GeneralViewModel.QuickAccessShortcut),
                () => viewModel.QuickAccessShortcut,
                value => viewModel.QuickAccessShortcut = value);

            control.Reset();

            Assert.AreEqual(1, control.PushedToSource.Count);
            Assert.IsNull(control.PushedToSource[0]);
            Assert.IsNotNull(viewModel.QuickAccessShortcut);
            Assert.IsTrue(viewModel.QuickAccessShortcut.IsEmpty());
            Assert.AreSame(viewModel.QuickAccessShortcut, control.HotkeySettings);
            Assert.AreSame(viewModel.QuickAccessShortcut, control.DependencyPropertyValue);

            // Resetting when already empty must still restore a non-null empty default.
            control.PushedToSource.Clear();
            control.Reset();

            Assert.AreEqual(1, control.PushedToSource.Count);
            Assert.IsNull(control.PushedToSource[0]);
            Assert.IsNotNull(control.HotkeySettings);
            Assert.IsTrue(control.HotkeySettings.IsEmpty());
            Assert.AreSame(viewModel.QuickAccessShortcut, control.HotkeySettings);
        }

        [TestMethod]
        public void Reset_PowerDisplayViewModel_RestoresDefaultWithStableReferenceAndSignalsModule()
        {
            var namedEvents = new List<string>();
            using var viewModel = CreatePowerDisplayViewModel(out var settings, namedEvents);
            viewModel.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x50); // Ctrl+Alt+P
            namedEvents.Clear();

            using var control = SimulatedShortcutControl.Bind(
                viewModel,
                nameof(PowerDisplayViewModel.ActivationShortcut),
                () => viewModel.ActivationShortcut,
                value => viewModel.ActivationShortcut = value);

            control.Reset();

            var expected = settings.Properties.DefaultActivationShortcut;
            Assert.AreEqual(1, control.PushedToSource.Count);
            Assert.IsNull(control.PushedToSource[0]);
            AssertHotkeyEquals(expected, viewModel.ActivationShortcut);
            Assert.AreSame(viewModel.ActivationShortcut, control.HotkeySettings);
            Assert.AreSame(viewModel.ActivationShortcut, viewModel.GetAllHotkeySettings()[PowerDisplaySettings.ModuleName].Single());
            Assert.AreEqual(1, namedEvents.Count);
        }

        [TestMethod]
        public void Reset_ClassicBinding_SyncsDependencyPropertyValueIntoBackingField()
        {
            var settings = new ColorPickerSettings();
            using var viewModel = CreateColorPickerViewModel(settings, _ => 0);
            viewModel.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x4B);

            using var control = SimulatedShortcutControl.Bind(
                viewModel,
                nameof(ColorPickerViewModel.ActivationShortcut),
                () => viewModel.ActivationShortcut,
                value => viewModel.ActivationShortcut = value,
                useClassicBinding: true);

            control.Reset();

            var expected = settings.Properties.DefaultActivationShortcut;
            Assert.AreEqual(1, control.PushedToSource.Count);
            Assert.IsNull(control.PushedToSource[0]);
            AssertHotkeyEquals(expected, control.HotkeySettings);
            Assert.AreSame(viewModel.ActivationShortcut, control.HotkeySettings);
            Assert.AreSame(viewModel.ActivationShortcut, control.DependencyPropertyValue);
            Assert.AreEqual(2, control.UiUpdateCalls);

            control.ResetHotkeyPropertyChangedCalls();
            control.HotkeySettings.HasConflict = true;
            Assert.AreEqual(1, control.HotkeyPropertyChangedCalls);
        }

        [TestMethod]
        public void Reset_GuardedOrUnboundControl_FallsBackToPreviousOrEmptyHotkey()
        {
            // Simulate a guarded ViewModel setter (such as PeekViewModel with EnableSpaceToActivate = true)
            // that ignores null without raising PropertyChanged.
            var guardedSource = new GuardedHotkeySource(new HotkeySettings(false, false, false, false, 0x20), isGuarded: true);
            using var guardedControl = SimulatedShortcutControl.Bind(
                guardedSource,
                nameof(GuardedHotkeySource.ActivationShortcut),
                () => guardedSource.ActivationShortcut,
                value => guardedSource.ActivationShortcut = value);

            guardedControl.Reset();

            Assert.AreEqual(2, guardedControl.PushedToSource.Count);
            Assert.IsNull(guardedControl.PushedToSource[0]);
            Assert.AreSame(guardedSource.ActivationShortcut, guardedControl.PushedToSource[1]);
            Assert.AreSame(guardedSource.ActivationShortcut, guardedControl.HotkeySettings);
            Assert.AreSame(guardedSource.ActivationShortcut, guardedControl.DependencyPropertyValue);

            guardedControl.ResetHotkeyPropertyChangedCalls();
            guardedControl.HotkeySettings.HasConflict = true;
            Assert.AreEqual(1, guardedControl.HotkeyPropertyChangedCalls);

            // Simulate an unbound control whose previous backing field was null.
            using var unboundControl = SimulatedShortcutControl.CreateUnbound(initialValue: null);
            unboundControl.Reset();

            Assert.IsNotNull(unboundControl.HotkeySettings);
            Assert.IsTrue(unboundControl.HotkeySettings.IsEmpty());
            Assert.AreSame(unboundControl.HotkeySettings, unboundControl.DependencyPropertyValue);
        }

        [TestMethod]
        public void Reset_ShortcutConflictModuleHotkeyData_RestoresDefaultWithoutReentry()
        {
            var settings = new ColorPickerSettings();
            settings.Properties.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x4B);
            var accessor = settings.GetAllHotkeyAccessors()[0];

            var moduleData = new ModuleHotkeyData
            {
                ModuleName = ColorPickerSettings.ModuleName,
                HotkeyID = 0,
                HotkeySettings = settings.Properties.ActivationShortcut,
            };

            int vmHandlerCalls = 0;
            PropertyChangedEventHandler vmHandler = null;
            vmHandler = (sender, args) =>
            {
                if (sender is ModuleHotkeyData data && args.PropertyName == nameof(ModuleHotkeyData.HotkeySettings))
                {
                    vmHandlerCalls++;
                    ShortcutConflictViewModel.ApplyHotkeyUpdate(data, accessor, vmHandler);
                }
            };

            moduleData.PropertyChanged += vmHandler;

            using var control = SimulatedShortcutControl.Bind(
                moduleData,
                nameof(ModuleHotkeyData.HotkeySettings),
                () => moduleData.HotkeySettings,
                value => moduleData.HotkeySettings = value);

            control.Reset();

            var expected = settings.Properties.DefaultActivationShortcut;
            Assert.AreEqual(1, control.PushedToSource.Count);
            Assert.IsNull(control.PushedToSource[0]);
            Assert.AreEqual(1, vmHandlerCalls);
            AssertHotkeyEquals(expected, settings.Properties.ActivationShortcut);
            Assert.AreSame(settings.Properties.ActivationShortcut, moduleData.HotkeySettings);
            Assert.AreSame(moduleData.HotkeySettings, control.HotkeySettings);
        }

        [TestMethod]
        public void Clear_PushesEmptyHotkeyWithoutRestoringDefault()
        {
            var colorPickerSettings = new ColorPickerSettings();
            var ipcMessages = new List<string>();
            using var colorPickerViewModel = CreateColorPickerViewModel(colorPickerSettings, msg =>
            {
                ipcMessages.Add(msg);
                return 0;
            });

            using var colorPickerControl = SimulatedShortcutControl.Bind(
                colorPickerViewModel,
                nameof(ColorPickerViewModel.ActivationShortcut),
                () => colorPickerViewModel.ActivationShortcut,
                value => colorPickerViewModel.ActivationShortcut = value);

            bool cleared = colorPickerControl.Clear();

            Assert.IsTrue(cleared);
            Assert.AreEqual(1, colorPickerControl.PushedToSource.Count);
            Assert.IsNotNull(colorPickerControl.PushedToSource[0]);
            Assert.IsTrue(colorPickerControl.PushedToSource[0].IsEmpty());
            Assert.IsTrue(colorPickerViewModel.ActivationShortcut.IsEmpty());
            Assert.IsTrue(colorPickerControl.HotkeySettings.IsEmpty());
            Assert.AreEqual(1, ipcMessages.Count);

            // Clearing when already empty must return false without pushing a redundant update.
            colorPickerControl.PushedToSource.Clear();
            ipcMessages.Clear();

            bool clearedAgain = colorPickerControl.Clear();

            Assert.IsFalse(clearedAgain);
            Assert.AreEqual(0, colorPickerControl.PushedToSource.Count);
            Assert.AreEqual(0, ipcMessages.Count);

            // Clearing a null backing field pushes an empty HotkeySettings and returns true.
            using var unboundControl = SimulatedShortcutControl.CreateUnbound(initialValue: null);
            Assert.IsTrue(unboundControl.Clear());
            Assert.IsNotNull(unboundControl.HotkeySettings);
            Assert.IsTrue(unboundControl.HotkeySettings.IsEmpty());
        }

        [TestMethod]
        public void ApplyHotkeySettingsChange_WhenSetToNull_UnsubscribesOldAndStillInvokesOnUpdated()
        {
            var initial = new HotkeySettings(true, false, false, true, 0x43);
            HotkeySettings backingField = null;
            HotkeySettings dependencyProperty = null;
            int propertyChangedCalls = 0;
            int uiUpdateCalls = 0;
            PropertyChangedEventHandler handler = (_, _) => propertyChangedCalls++;

            bool setInitialChanged = ShortcutControl.ApplyHotkeySettingsChange(
                ref backingField,
                initial,
                handler,
                v => dependencyProperty = v,
                () => uiUpdateCalls++);

            Assert.IsTrue(setInitialChanged);
            Assert.AreSame(initial, backingField);
            Assert.AreSame(initial, dependencyProperty);
            Assert.AreEqual(1, uiUpdateCalls);

            bool setNullChanged = ShortcutControl.ApplyHotkeySettingsChange(
                ref backingField,
                null,
                handler,
                v => dependencyProperty = v,
                () => uiUpdateCalls++);

            Assert.IsTrue(setNullChanged);
            Assert.IsNull(backingField);
            Assert.IsNull(dependencyProperty);
            Assert.AreEqual(2, uiUpdateCalls);

            initial.HasConflict = true;
            Assert.AreEqual(0, propertyChangedCalls);
        }

        private static void AssertHotkeyEquals(HotkeySettings expected, HotkeySettings actual)
        {
            Assert.IsNotNull(actual);
            Assert.AreEqual(expected.Win, actual.Win);
            Assert.AreEqual(expected.Ctrl, actual.Ctrl);
            Assert.AreEqual(expected.Alt, actual.Alt);
            Assert.AreEqual(expected.Shift, actual.Shift);
            Assert.AreEqual(expected.Code, actual.Code);
        }

        private static ColorPickerViewModel CreateColorPickerViewModel(
            ColorPickerSettings colorPickerSettings,
            Func<string, int> ipcCallback)
        {
            var settingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ColorPickerSettings>();
            var generalSettingsRepository = new Mock<ISettingsRepository<GeneralSettings>>();
            generalSettingsRepository.SetupGet(repository => repository.SettingsConfig).Returns(new GeneralSettings());
            var colorPickerSettingsRepository = new Mock<ISettingsRepository<ColorPickerSettings>>();
            colorPickerSettingsRepository.SetupGet(repository => repository.SettingsConfig).Returns(colorPickerSettings);

            return new ColorPickerViewModel(
                settingsUtils.Object,
                generalSettingsRepository.Object,
                colorPickerSettingsRepository.Object,
                ipcCallback);
        }

        private static LightSwitchViewModel CreateLightSwitchViewModel(LightSwitchSettings settings)
        {
            var generalSettingsRepository =
                new BackCompatTestProperties.MockSettingsRepository<GeneralSettings>(
                    ISettingsUtilsMocks.GetStubSettingsUtils<GeneralSettings>().Object);

            return new LightSwitchViewModel(generalSettingsRepository, settings, _ => 0);
        }

        private static PowerDisplayViewModel CreatePowerDisplayViewModel(
            out PowerDisplaySettings settings,
            List<string> namedEvents)
        {
            var powerDisplaySettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<PowerDisplaySettings>();
            var generalSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<GeneralSettings>();
            var generalRepository = new BackCompatTestProperties.MockSettingsRepository<GeneralSettings>(generalSettingsUtils.Object);

            settings = powerDisplaySettingsUtils.Object.GetSettingsOrDefault<PowerDisplaySettings>(PowerDisplaySettings.ModuleName);

            return new PowerDisplayViewModel(
                powerDisplaySettingsUtils.Object,
                generalRepository,
                new BackCompatTestProperties.MockSettingsRepository<PowerDisplaySettings>(powerDisplaySettingsUtils.Object),
                _ => 0,
                (_, _) => { },
                eventName => namedEvents.Add(eventName));
        }

        private sealed class TestGeneralViewModel : GeneralViewModel
        {
            public TestGeneralViewModel(ISettingsRepository<GeneralSettings> settingsRepository)
                : base(
                    settingsRepository,
                    string.Empty,
                    string.Empty,
                    false,
                    false,
                    _ => 0,
                    _ => 0,
                    () => { })
            {
            }

            protected override DispatcherQueue GetDispatcherQueue()
            {
                return null;
            }
        }

        private sealed class GuardedHotkeySource : INotifyPropertyChanged
        {
            private HotkeySettings _activationShortcut;

            public GuardedHotkeySource(HotkeySettings initial, bool isGuarded)
            {
                _activationShortcut = initial;
                IsGuarded = isGuarded;
            }

            public event PropertyChangedEventHandler PropertyChanged;

            public bool IsGuarded { get; set; }

            public HotkeySettings ActivationShortcut
            {
                get => _activationShortcut;
                set
                {
                    if (_activationShortcut != value)
                    {
                        if (IsGuarded)
                        {
                            return;
                        }

                        _activationShortcut = value;
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ActivationShortcut)));
                    }
                }
            }
        }

        private sealed class SimulatedShortcutControl : IDisposable
        {
            private readonly Action<HotkeySettings> _pushToSource;
            private readonly Action _unsubscribeSource;
            private readonly bool _useClassicBinding;
            private HotkeySettings _backingField;
            private HotkeySettings _dependencyProperty;
            private bool _updatingFromSource;

            private SimulatedShortcutControl(
                HotkeySettings initialValue,
                Action<HotkeySettings> pushToSource,
                bool useClassicBinding,
                out Action<HotkeySettings> updateFromSource)
            {
                _pushToSource = pushToSource;
                _useClassicBinding = useClassicBinding;

                // Capture the source->target callback before subscribing so Bind can wire it cleanly.
                updateFromSource = ApplySourceUpdate;

                if (initialValue != null)
                {
                    _updatingFromSource = true;
                    try
                    {
                        HotkeySettings = initialValue;
                    }
                    finally
                    {
                        _updatingFromSource = false;
                    }
                }
            }

            private SimulatedShortcutControl(
                INotifyPropertyChanged source,
                string propertyName,
                Func<HotkeySettings> getSourceValue,
                Action<HotkeySettings> setSourceValue,
                bool useClassicBinding)
                : this(getSourceValue(), setSourceValue, useClassicBinding, out var updateFromSource)
            {
                PropertyChangedEventHandler handler = (_, args) =>
                {
                    if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName == propertyName)
                    {
                        updateFromSource(getSourceValue());
                    }
                };

                source.PropertyChanged += handler;
                _unsubscribeSource = () => source.PropertyChanged -= handler;
            }

            public HotkeySettings HotkeySettings
            {
                get => _backingField;
                set
                {
                    ShortcutControl.ApplyHotkeySettingsChange(
                        ref _backingField,
                        value,
                        OnHotkeySettingsPropertyChanged,
                        SetDependencyProperty,
                        () => UiUpdateCalls++);
                }
            }

            public HotkeySettings DependencyPropertyValue => _dependencyProperty;

            public List<HotkeySettings> PushedToSource { get; } = new List<HotkeySettings>();

            public int HotkeyPropertyChangedCalls { get; private set; }

            public int UiUpdateCalls { get; private set; }

            public static SimulatedShortcutControl Bind(
                INotifyPropertyChanged source,
                string propertyName,
                Func<HotkeySettings> getSourceValue,
                Action<HotkeySettings> setSourceValue,
                bool useClassicBinding = false)
            {
                return new SimulatedShortcutControl(
                    source,
                    propertyName,
                    getSourceValue,
                    setSourceValue,
                    useClassicBinding);
            }

            public static SimulatedShortcutControl CreateUnbound(HotkeySettings initialValue)
            {
                return new SimulatedShortcutControl(initialValue, null, false, out _);
            }

            public void Reset()
            {
                ShortcutControl.ApplyReset(
                    () => _backingField,
                    value => _backingField = value,
                    () => _dependencyProperty,
                    SetDependencyProperty,
                    value => HotkeySettings = value,
                    OnHotkeySettingsPropertyChanged);
            }

            public bool Clear()
            {
                return ShortcutControl.ApplyClear(_backingField, value => HotkeySettings = value);
            }

            public void ResetHotkeyPropertyChangedCalls()
            {
                HotkeyPropertyChangedCalls = 0;
            }

            public void Dispose()
            {
                _unsubscribeSource?.Invoke();
                if (_backingField != null)
                {
                    _backingField.PropertyChanged -= OnHotkeySettingsPropertyChanged;
                }
            }

            private void ApplySourceUpdate(HotkeySettings value)
            {
                _updatingFromSource = true;
                try
                {
                    if (_useClassicBinding)
                    {
                        // Classic {Binding} writes the DependencyProperty directly, bypassing the CLR setter.
                        _dependencyProperty = value;
                    }
                    else
                    {
                        HotkeySettings = value;
                    }
                }
                finally
                {
                    _updatingFromSource = false;
                }
            }

            private void SetDependencyProperty(HotkeySettings value)
            {
                if (_dependencyProperty == value)
                {
                    return;
                }

                _dependencyProperty = value;

                if (!_updatingFromSource && _pushToSource != null)
                {
                    var valueToPush = _useClassicBinding ? _dependencyProperty : HotkeySettings;
                    PushedToSource.Add(valueToPush);
                    _pushToSource(valueToPush);
                }
            }

            private void OnHotkeySettingsPropertyChanged(object sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(HotkeySettings.HasConflict) ||
                    e.PropertyName == nameof(HotkeySettings.ConflictDescription))
                {
                    HotkeyPropertyChangedCalls++;
                }
            }
        }
    }
}
