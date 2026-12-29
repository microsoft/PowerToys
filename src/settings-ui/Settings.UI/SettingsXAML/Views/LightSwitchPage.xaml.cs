// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PowerToys.GPOWrapper;
using Settings.UI.Library;
using Windows.Devices.Geolocation;

namespace Microsoft.PowerToys.Settings.UI.Views
{
    public sealed partial class LightSwitchPage : NavigablePage, IRefreshablePage, IDisposable
    {
        private static readonly TimeSpan GeoLocationTimeout = TimeSpan.FromSeconds(10);

        private readonly string appName = "LightSwitch";
        private readonly SettingsUtils settingsUtils;
        private readonly Func<string, int> sendConfigMsg = ShellPage.SendDefaultIPCMessage;

        private readonly SettingsRepository<GeneralSettings> generalSettingsRepository;
        private readonly SettingsRepository<LightSwitchSettings> moduleSettingsRepository;

        private readonly IFileSystem fileSystem;
        private readonly DispatcherQueue dispatcherQueue;
        private readonly LocationDialogController locationDialogController = new();
        private IFileSystemWatcher fileSystemWatcher;
        private CancellationTokenSource geoLocationCts;
        private bool suppressViewModelUpdates;
        private int disposed;

        private LightSwitchViewModel ViewModel { get; set; }

        public LightSwitchPage()
        {
            this.settingsUtils = SettingsUtils.Default;
            this.sendConfigMsg = ShellPage.SendDefaultIPCMessage;

            this.generalSettingsRepository = SettingsRepository<GeneralSettings>.GetInstance(this.settingsUtils);
            this.moduleSettingsRepository = SettingsRepository<LightSwitchSettings>.GetInstance(this.settingsUtils);

            var settingsPath = this.settingsUtils.GetSettingsFilePath(this.appName);
            this.dispatcherQueue = DispatcherQueue.GetForCurrentThread();
            this.fileSystem = new FileSystem();

            var initialization = InitializeSettings(
                this.fileSystem, settingsPath, this.moduleSettingsRepository, OnSettingsChanged);
            this.fileSystemWatcher = initialization.Watcher;

            // Pass them into the ViewModel
            this.ViewModel = new LightSwitchViewModel(this.generalSettingsRepository, initialization.Settings, ShellPage.SendDefaultIPCMessage);
            this.ViewModel.PropertyChanged += ViewModel_PropertyChanged;

            this.LoadSettings(this.generalSettingsRepository, this.moduleSettingsRepository);

            DataContext = this.ViewModel;

            this.InitializeComponent();
            Loaded += LightSwitchPage_Loaded;
            Loaded += (s, e) =>
            {
                if (Volatile.Read(ref this.disposed) == 0)
                {
                    this.ViewModel.OnPageLoaded();
                }
            };
            Unloaded += LightSwitchPage_Unloaded;
        }

        public void RefreshEnabledState()
        {
            if (Volatile.Read(ref this.disposed) != 0)
            {
                return;
            }

            this.ViewModel.RefreshEnabledState();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.disposed, 1) != 0)
            {
                return;
            }

            var requestCts = this.geoLocationCts;
            if (requestCts is not null)
            {
                this.geoLocationCts = null;
                try
                {
                    requestCts.Cancel();
                }
                catch (Exception)
                {
                    // Ignore cancellation failures during disposal.
                }
                finally
                {
                    requestCts.Dispose();
                }
            }

            if (this.fileSystemWatcher is not null)
            {
                this.fileSystemWatcher.EnableRaisingEvents = false;
                this.fileSystemWatcher.Dispose();
                this.fileSystemWatcher = null;
            }

            if (this.ViewModel is not null)
            {
                this.ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
                this.ViewModel.Dispose();
            }

            GC.SuppressFinalize(this);
        }

        protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
        {
            base.OnNavigatingFrom(e);

            if (e?.Cancel == true)
            {
                return;
            }

            this.CancelGeoLocationRequest();

            // Hide any open ContentDialog before Frame replaces Content while the visual tree is still live.
            // Hiding it inside Page.Unloaded during WinUI 3 window close triggers a native 0xC0000005 crash.
            this.locationDialogController.TryHideOpenDialog(
                hasXamlRoot: this.XamlRoot is not null && this.LocationDialog?.XamlRoot is not null,
                hideDialog: () => this.LocationDialog?.Hide(),
                logWarning: message => Logger.LogWarning(message));
        }

        internal static (IFileSystemWatcher Watcher, LightSwitchSettings Settings) InitializeSettings(
            IFileSystem fileSystem,
            string settingsPath,
            ISettingsRepository<LightSwitchSettings> settingsRepository,
            Action onChanged)
        {
            // Dashboard can have cached this repository before a CLI file replacement.
            // Subscribe first so an edit during the initial read also triggers a reload.
            var watcher = CreateSettingsWatcher(fileSystem, settingsPath, onChanged);
            try
            {
                settingsRepository.ReloadSettings();

                // Preserve the repository's cached/default fallback if reading fails.
                return (watcher, settingsRepository.SettingsConfig);
            }
            catch
            {
                watcher.Dispose();
                throw;
            }
        }

        internal static IFileSystemWatcher CreateSettingsWatcher(IFileSystem fileSystem, string settingsPath, Action onChanged)
        {
            var watcher = fileSystem.FileSystemWatcher.New();
            watcher.Path = fileSystem.Path.GetDirectoryName(settingsPath);
            watcher.Filter = fileSystem.Path.GetFileName(settingsPath);

            // CLI saves replace the file. FileName enables the rename/create notifications.
            watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.FileName;
            watcher.Changed += SettingsChanged;
            watcher.Created += SettingsChanged;
            watcher.Renamed += SettingsChanged;
            watcher.EnableRaisingEvents = true;
            return watcher;

            void SettingsChanged(object sender, FileSystemEventArgs e) => onChanged();
        }

        internal static async Task<GeoLocationDetectionResult> DetectGeoLocationAsync(
            Func<Task<GeolocationAccessStatus>> requestAccessAsync,
            Func<CancellationToken, Task<(double Latitude, double Longitude)>> getPositionAsync,
            TimeSpan timeout,
            CancellationToken cancellationToken,
            Action<string> logWarning = null,
            Action<string> logInfo = null)
        {
            ArgumentNullException.ThrowIfNull(requestAccessAsync);
            ArgumentNullException.ThrowIfNull(getPositionAsync);

            if (cancellationToken.IsCancellationRequested)
            {
                return GeoLocationDetectionResult.CreateCancelled();
            }

            GeolocationAccessStatus accessStatus;
            try
            {
                accessStatus = await requestAccessAsync();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return GeoLocationDetectionResult.CreateCancelled();
            }
            catch (Exception ex)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return GeoLocationDetectionResult.CreateCancelled();
                }

                logWarning?.Invoke($"Location detection access request failed: {ex.Message}");
                return GeoLocationDetectionResult.CreateError(GeoLocationErrorKind.Unavailable);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return GeoLocationDetectionResult.CreateCancelled();
            }

            if (accessStatus != GeolocationAccessStatus.Allowed)
            {
                logWarning?.Invoke($"Location detection access request returned {accessStatus}.");
                return GeoLocationDetectionResult.CreateError(GeoLocationErrorKind.Unavailable);
            }

            try
            {
                using var timeoutCts = new CancellationTokenSource(timeout);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
                var (rawLatitude, rawLongitude) = await getPositionAsync(linkedCts.Token);

                if (cancellationToken.IsCancellationRequested)
                {
                    return GeoLocationDetectionResult.CreateCancelled();
                }

                if (!double.IsFinite(rawLatitude) || !double.IsFinite(rawLongitude))
                {
                    logInfo?.Invoke($"Location detection returned non-finite coordinates ({rawLatitude}, {rawLongitude}).");
                    return GeoLocationDetectionResult.CreateError(GeoLocationErrorKind.Timeout);
                }

                return GeoLocationDetectionResult.CreateSuccess(Math.Round(rawLatitude), Math.Round(rawLongitude));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return GeoLocationDetectionResult.CreateCancelled();
            }
            catch (OperationCanceledException)
            {
                return GeoLocationDetectionResult.CreateError(GeoLocationErrorKind.Timeout);
            }
            catch (UnauthorizedAccessException ex)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return GeoLocationDetectionResult.CreateCancelled();
                }

                logWarning?.Invoke($"Location detection access denied: {ex.Message}");
                return GeoLocationDetectionResult.CreateError(GeoLocationErrorKind.Unavailable);
            }
            catch (Exception ex)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return GeoLocationDetectionResult.CreateCancelled();
                }

                logInfo?.Invoke($"Location error: {ex.Message}");
                return GeoLocationDetectionResult.CreateError(GeoLocationErrorKind.Timeout);
            }
        }

        private async void LightSwitchPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (Volatile.Read(ref this.disposed) != 0)
            {
                return;
            }

            await ViewModel.InitializeProfilesAsync();

            if (Volatile.Read(ref this.disposed) != 0)
            {
                return;
            }

            if (this.ViewModel.SearchLocations.Count == 0)
            {
                foreach (var city in SearchLocationLoader.GetAll())
                {
                    this.ViewModel.SearchLocations.Add(city);
                }
            }

            this.ViewModel.InitializeScheduleMode();
        }

        private void LightSwitchPage_Unloaded(object sender, RoutedEventArgs e)
        {
            // Keep LocationDialog.Hide() out of Page.Unloaded: calling it during WinUI 3 window teardown
            // crashes with 0xC0000005. Open dialogs are hidden in OnNavigatingFrom instead.
            this.Dispose();
        }

        private async void GetGeoLocation_Click(object sender, RoutedEventArgs e)
        {
            if (Volatile.Read(ref this.disposed) != 0 ||
                !this.IsLoaded ||
                !this.locationDialogController.IsDialogOpen ||
                this.geoLocationCts is not null)
            {
                return;
            }

            this.LatitudeBox.IsEnabled = false;
            this.LongitudeBox.IsEnabled = false;
            this.SyncButton.IsEnabled = false;
            this.SyncLoader.IsActive = true;
            this.SyncLoader.Visibility = Visibility.Visible;
            this.LocationResultPanel.Visibility = Visibility.Collapsed;
            this.LocationErrorText.Text = string.Empty;
            this.LocationErrorText.Visibility = Visibility.Collapsed;

            this.geoLocationCts = new CancellationTokenSource();
            var requestCts = this.geoLocationCts;
            var requestToken = requestCts.Token;

            try
            {
                var detection = await DetectGeoLocationAsync(
                    requestAccessAsync: () => Geolocator.RequestAccessAsync().AsTask(),
                    getPositionAsync: GetCurrentGeoPositionAsync,
                    timeout: GeoLocationTimeout,
                    cancellationToken: requestToken,
                    logWarning: message => Logger.LogWarning(message),
                    logInfo: message => Logger.LogInfo(message));

                if (detection.Cancelled ||
                    requestToken.IsCancellationRequested ||
                    !ReferenceEquals(this.geoLocationCts, requestCts) ||
                    Volatile.Read(ref this.disposed) != 0 ||
                    !this.IsLoaded ||
                    !this.locationDialogController.IsDialogOpen)
                {
                    return;
                }

                if (!detection.Succeeded)
                {
                    string resourceKey = detection.ErrorKind == GeoLocationErrorKind.Unavailable
                        ? "LightSwitch_LocationError_Unavailable"
                        : "LightSwitch_LocationError_Timeout";
                    this.ShowLocationError(GetLocationErrorMessage(resourceKey));
                    return;
                }

                double latitude = detection.Latitude;
                double longitude = detection.Longitude;

                this.ViewModel.LocationPanelLatitude = latitude;
                this.ViewModel.LocationPanelLongitude = longitude;

                var result = SunCalc.CalculateSunriseSunset(latitude, longitude, DateTime.Now.Year, DateTime.Now.Month, DateTime.Now.Day);

                this.ViewModel.LocationPanelLightTimeMinutes = (result.SunriseHour * 60) + result.SunriseMinute;
                this.ViewModel.LocationPanelDarkTimeMinutes = (result.SunsetHour * 60) + result.SunsetMinute;

                // Since we use this mode, we can remove the selected city data.
                this.ViewModel.SelectedCity = null;

                this.SyncButton.IsEnabled = true;
                this.SyncLoader.IsActive = false;
                this.SyncLoader.Visibility = Visibility.Collapsed;
                this.LocationDialog.IsPrimaryButtonEnabled = true;
                this.LatitudeBox.IsEnabled = true;
                this.LongitudeBox.IsEnabled = true;
                this.LocationResultPanel.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to apply detected Light Switch location.", ex);

                try
                {
                    if (!requestToken.IsCancellationRequested &&
                        ReferenceEquals(this.geoLocationCts, requestCts) &&
                        Volatile.Read(ref this.disposed) == 0 &&
                        this.IsLoaded &&
                        this.locationDialogController.IsDialogOpen)
                    {
                        this.ShowLocationError(GetLocationErrorMessage("LightSwitch_LocationError_Timeout"));
                    }
                }
                catch (Exception restoreEx)
                {
                    Logger.LogError("Failed to restore Light Switch location dialog state.", restoreEx);
                }
            }
            finally
            {
                if (ReferenceEquals(this.geoLocationCts, requestCts))
                {
                    this.geoLocationCts = null;
                    requestCts.Dispose();
                }
            }
        }

        private static async Task<(double Latitude, double Longitude)> GetCurrentGeoPositionAsync(CancellationToken cancellationToken)
        {
            var geolocator = new Geolocator { DesiredAccuracy = PositionAccuracy.Default };
            Geoposition pos = await geolocator.GetGeopositionAsync().AsTask(cancellationToken);
            return (pos.Coordinate.Point.Position.Latitude, pos.Coordinate.Point.Position.Longitude);
        }

        private static string GetLocationErrorMessage(string resourceKey)
        {
            try
            {
                return ResourceLoaderInstance.ResourceLoader.GetString(resourceKey);
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to load Light Switch location error resource '{resourceKey}'.", ex);
                return string.Empty;
            }
        }

        private void CancelGeoLocationRequest()
        {
            var requestCts = this.geoLocationCts;
            if (requestCts is null)
            {
                return;
            }

            this.geoLocationCts = null;
            try
            {
                requestCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Ignore cancellation races if the request already completed and disposed its token source.
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to cancel Light Switch location detection: {ex.Message}");
            }
            finally
            {
                requestCts.Dispose();
            }
        }

        private void ShowLocationError(string message)
        {
            this.SyncButton.IsEnabled = true;
            this.SyncLoader.IsActive = false;
            this.SyncLoader.Visibility = Visibility.Collapsed;
            this.LocationResultPanel.Visibility = Visibility.Collapsed;
            this.LatitudeBox.IsEnabled = true;
            this.LongitudeBox.IsEnabled = true;
            this.LocationErrorText.Text = message ?? string.Empty;
            this.LocationErrorText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void LatLonBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            double latitude = this.LatitudeBox.Value;
            double longitude = this.LongitudeBox.Value;

            if (double.IsNaN(latitude) || double.IsNaN(longitude) || (latitude == 0 && longitude == 0))
            {
                return;
            }

            var result = SunCalc.CalculateSunriseSunset(latitude, longitude, DateTime.Now.Year, DateTime.Now.Month, DateTime.Now.Day);

            this.ViewModel.LocationPanelLightTimeMinutes = (result.SunriseHour * 60) + result.SunriseMinute;
            this.ViewModel.LocationPanelDarkTimeMinutes = (result.SunsetHour * 60) + result.SunsetMinute;

            this.LocationErrorText.Text = string.Empty;
            this.LocationErrorText.Visibility = Visibility.Collapsed;
            this.LocationResultPanel.Visibility = Visibility.Visible;
            if (this.LocationDialog != null)
            {
                this.LocationDialog.IsPrimaryButtonEnabled = true;
            }
        }

        private void LocationDialog_PrimaryButtonClick(object sender, ContentDialogButtonClickEventArgs args)
        {
            if (double.IsNaN(this.LatitudeBox.Value) || double.IsNaN(this.LongitudeBox.Value))
            {
                return;
            }

            double latitude = this.LatitudeBox.Value;
            double longitude = this.LongitudeBox.Value;

            this.ViewModel.UpdateSunTimes(latitude, longitude);

            this.SunriseModeChartState();
        }

        private void ViewModel_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (Volatile.Read(ref this.disposed) != 0 || this.suppressViewModelUpdates || this.ViewModel.IsRefreshingModuleSettings)
            {
                return;
            }

            if (e.PropertyName == "IsEnabled")
            {
                if (this.ViewModel.IsEnabled != this.generalSettingsRepository.SettingsConfig.Enabled.LightSwitch)
                {
                    this.generalSettingsRepository.SettingsConfig.Enabled.LightSwitch = this.ViewModel.IsEnabled;

                    var generalSettingsMessage = new OutGoingGeneralSettings(this.generalSettingsRepository.SettingsConfig).ToString();
                    Logger.LogInfo($"Saved general settings from Light Switch page.");

                    this.sendConfigMsg?.Invoke(generalSettingsMessage);
                }
            }
            else
            {
                if (this.ViewModel.ModuleSettings != null)
                {
                    SndLightSwitchSettings currentSettings = new(this.moduleSettingsRepository.SettingsConfig);
                    SndModuleSettings<SndLightSwitchSettings> csIpcMessage = new(currentSettings);

                    SndLightSwitchSettings outSettings = new(this.ViewModel.ModuleSettings);
                    SndModuleSettings<SndLightSwitchSettings> outIpcMessage = new(outSettings);

                    string csMessage = csIpcMessage.ToJsonString();
                    string outMessage = outIpcMessage.ToJsonString();

                    if (!csMessage.Equals(outMessage, StringComparison.Ordinal))
                    {
                        Logger.LogInfo($"Saved Light Switch settings from Light Switch page.");

                        this.sendConfigMsg?.Invoke(outMessage);
                    }
                }
            }
        }

        private void LoadSettings(SettingsRepository<GeneralSettings> generalSettingsRepository, SettingsRepository<LightSwitchSettings> moduleSettingsRepository)
        {
            if (generalSettingsRepository != null)
            {
                if (moduleSettingsRepository != null)
                {
                    UpdateViewModelSettings(moduleSettingsRepository.SettingsConfig, generalSettingsRepository.SettingsConfig);
                }
                else
                {
                    throw new ArgumentNullException(nameof(moduleSettingsRepository));
                }
            }
            else
            {
                throw new ArgumentNullException(nameof(generalSettingsRepository));
            }
        }

        private void UpdateViewModelSettings(LightSwitchSettings lightSwitchSettings, GeneralSettings generalSettings)
        {
            if (lightSwitchSettings != null)
            {
                if (generalSettings != null)
                {
                    this.ViewModel.IsEnabled = generalSettings.Enabled.LightSwitch;
                    this.ViewModel.ModuleSettings = (LightSwitchSettings)lightSwitchSettings.Clone();

                    UpdateEnabledState(generalSettings.Enabled.LightSwitch);
                }
                else
                {
                    throw new ArgumentNullException(nameof(generalSettings));
                }
            }
            else
            {
                throw new ArgumentNullException(nameof(lightSwitchSettings));
            }
        }

        private void OnSettingsChanged()
        {
            if (Volatile.Read(ref this.disposed) != 0)
            {
                return;
            }

            this.dispatcherQueue.TryEnqueue(() =>
            {
                if (Volatile.Read(ref this.disposed) != 0)
                {
                    return;
                }

                this.suppressViewModelUpdates = true;
                try
                {
                    this.moduleSettingsRepository.ReloadSettings();
                    this.LoadSettings(this.generalSettingsRepository, this.moduleSettingsRepository);
                }
                finally
                {
                    this.suppressViewModelUpdates = false;
                }
            });
        }

        private void UpdateEnabledState(bool recommendedState)
        {
            ViewModel.RefreshEnabledState();
        }

        private async void SyncLocationButton_Click(object sender, RoutedEventArgs e)
        {
            await this.locationDialogController.TryOpenAsync(
                isLoaded: this.IsLoaded,
                hasXamlRoot: this.LocationDialog is not null && this.XamlRoot is not null,
                isDisposed: Volatile.Read(ref this.disposed) != 0,
                prepareDialog: this.PrepareLocationDialog,
                showDialogAsync: () => this.LocationDialog.ShowAsync().AsTask(),
                onDialogClosed: this.CancelGeoLocationRequest,
                logError: (message, ex) => Logger.LogError(message, ex));
        }

        private void PrepareLocationDialog()
        {
            this.LocationDialog.XamlRoot ??= this.XamlRoot;
            this.LocationDialog.IsPrimaryButtonEnabled = false;
            this.LocationResultPanel.Visibility = Visibility.Collapsed;
            this.LocationErrorText.Text = string.Empty;
            this.LocationErrorText.Visibility = Visibility.Collapsed;
            this.SyncButton.IsEnabled = true;
            this.SyncLoader.IsActive = false;
            this.SyncLoader.Visibility = Visibility.Collapsed;
            this.LatitudeBox.IsEnabled = true;
            this.LongitudeBox.IsEnabled = true;
        }

        private void CityAutoSuggestBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput && !string.IsNullOrWhiteSpace(sender.Text))
            {
                string query = sender.Text.ToLower(CultureInfo.CurrentCulture);

                // Filter your cities (assuming ViewModel.Cities is a List<City>)
                var filtered = this.ViewModel.SearchLocations
                    .Where(c =>
                        (c.City?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
                        (c.Country?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false))
                    .ToList();

                sender.ItemsSource = filtered;
            }
        }

        /* private void CityAutoSuggestBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
        {
            if (args.SelectedItem is SearchLocation location)
            {
                ViewModel.SelectedCity = location;

                // CityAutoSuggestBox.Text = $"{location.City}, {location.Country}";
                LocationDialog.IsPrimaryButtonEnabled = true;
                LocationResultPanel.Visibility = Visibility.Visible;
            }
        } */

        private void ModeSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            switch (this.ViewModel.ScheduleMode)
            {
                case "FixedHours":
                    VisualStateManager.GoToState(this, "ManualState", true);
                    this.TimelineCard.Visibility = Visibility.Visible;
                    break;
                case "SunsetToSunrise":
                    VisualStateManager.GoToState(this, "SunsetToSunriseState", true);
                    this.SunriseModeChartState();
                    break;
                case "FollowNightLight":
                    VisualStateManager.GoToState(this, "FollowNightLightState", true);
                    TimelineCard.Visibility = Visibility.Collapsed;
                    break;
                default:
                    VisualStateManager.GoToState(this, "OffState", true);
                    this.TimelineCard.Visibility = Visibility.Collapsed;
                    break;
            }
        }

        private void OpenNightLightSettings_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Helpers.StartProcessHelper.Start(Helpers.StartProcessHelper.NightLightSettings);
            }
            catch (Exception ex)
            {
                Logger.LogError("Error while trying to open the system night light settings", ex);
            }
        }

        private void SunriseModeChartState()
        {
            if (this.ViewModel.Latitude != "0.0" && this.ViewModel.Longitude != "0.0")
            {
                this.TimelineCard.Visibility = Visibility.Visible;
                this.LocationWarningBar.Visibility = Visibility.Collapsed;
            }
            else
            {
                this.TimelineCard.Visibility = Visibility.Collapsed;
                this.LocationWarningBar.Visibility = Visibility.Visible;
            }
        }

        private void NavigatePowerDisplaySettings_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            ShellPage.Navigate(typeof(PowerDisplayPage));
        }

        internal enum GeoLocationErrorKind
        {
            None,
            Unavailable,
            Timeout,
        }

        internal readonly record struct GeoLocationDetectionResult(double Latitude, double Longitude, GeoLocationErrorKind ErrorKind, bool Cancelled)
        {
            public bool Succeeded => !this.Cancelled && this.ErrorKind == GeoLocationErrorKind.None;

            public static GeoLocationDetectionResult CreateSuccess(double latitude, double longitude)
            {
                return new GeoLocationDetectionResult(latitude, longitude, GeoLocationErrorKind.None, false);
            }

            public static GeoLocationDetectionResult CreateError(GeoLocationErrorKind errorKind)
            {
                return new GeoLocationDetectionResult(0, 0, errorKind, false);
            }

            public static GeoLocationDetectionResult CreateCancelled()
            {
                return new GeoLocationDetectionResult(0, 0, GeoLocationErrorKind.None, true);
            }
        }

        internal sealed class LocationDialogController
        {
            public bool IsDialogOpen { get; private set; }

            public async Task<bool> TryOpenAsync(
                bool isLoaded,
                bool hasXamlRoot,
                bool isDisposed,
                Action prepareDialog,
                Func<Task> showDialogAsync,
                Action onDialogClosed = null,
                Action<string, Exception> logError = null)
            {
                ArgumentNullException.ThrowIfNull(prepareDialog);
                ArgumentNullException.ThrowIfNull(showDialogAsync);

                if (this.IsDialogOpen || isDisposed || !isLoaded || !hasXamlRoot)
                {
                    return false;
                }

                this.IsDialogOpen = true;
                try
                {
                    prepareDialog();
                    await showDialogAsync();
                    return true;
                }
                catch (Exception ex)
                {
                    logError?.Invoke("Failed to show Light Switch location dialog.", ex);
                    return false;
                }
                finally
                {
                    this.IsDialogOpen = false;
                    onDialogClosed?.Invoke();
                }
            }

            public bool TryHideOpenDialog(bool hasXamlRoot, Action hideDialog, Action<string> logWarning = null)
            {
                ArgumentNullException.ThrowIfNull(hideDialog);

                if (!this.IsDialogOpen || !hasXamlRoot)
                {
                    return false;
                }

                try
                {
                    hideDialog();
                    return true;
                }
                catch (Exception ex)
                {
                    logWarning?.Invoke($"Failed to hide Light Switch location dialog: {ex.Message}");
                    return false;
                }
            }
        }
    }
}
