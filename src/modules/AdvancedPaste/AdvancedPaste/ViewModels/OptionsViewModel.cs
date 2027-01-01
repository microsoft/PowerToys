// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using AdvancedPaste.Controls;
using AdvancedPaste.Helpers;
using AdvancedPaste.Models;
using AdvancedPaste.Services;
using AdvancedPaste.Services.CustomActions;
using AdvancedPaste.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Win32;
using PowerScripts.Client;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using WinUIEx;

using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;

namespace AdvancedPaste.ViewModels
{
    public sealed partial class OptionsViewModel : ObservableObject, IProgress<double>, IDisposable
    {
        private readonly DispatcherQueue _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        private readonly DispatcherTimer _clipboardTimer;
        private readonly IUserSettings _userSettings;
        private readonly IPasteFormatExecutor _pasteFormatExecutor;
        private readonly IAICredentialsProvider _credentialsProvider;
        private readonly ICustomActionTransformService _customActionTransformService;
        private readonly PowerScriptDiscovery _powerScriptDiscovery;

        private CancellationTokenSource _pasteActionCancellationTokenSource;

        private string _currentClipboardHistoryId;
        private uint _lastClipboardSequenceNumber;
        private DateTimeOffset? _currentClipboardTimestamp;
        private ClipboardFormat _lastClipboardFormats = ClipboardFormat.None;
        private bool _clipboardHistoryUnavailableLogged;
        private IReadOnlyList<PowerScriptInfo> _powerScripts = [];
        private PowerScriptClipboard _powerScriptClipboard = PowerScriptClipboard.Empty;
        private DataPackage _pendingPowerScriptResult;
        private DateTime _nextTempCleanupUtc;

        public DataPackageView ClipboardData { get; set; }

        [ObservableProperty]
        private ClipboardItem _currentClipboardItem;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsCustomAIAvailable))]
        [NotifyPropertyChangedFor(nameof(ClipboardHasData))]
        [NotifyPropertyChangedFor(nameof(ClipboardHasDataForCustomAI))]
        [NotifyPropertyChangedFor(nameof(InputTxtBoxPlaceholderText))]
        [NotifyPropertyChangedFor(nameof(CustomAIUnavailableErrorText))]
        private ClipboardFormat _availableClipboardFormats;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowClipboardHistoryButton))]
        private bool _clipboardHistoryEnabled;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CustomAIUnavailableErrorText))]
        [NotifyPropertyChangedFor(nameof(IsCustomAIServiceEnabled))]
        [NotifyPropertyChangedFor(nameof(IsCustomAIAvailable))]
        [NotifyPropertyChangedFor(nameof(AllowedAIProviders))]
        [NotifyPropertyChangedFor(nameof(ActiveAIProvider))]
        [NotifyPropertyChangedFor(nameof(ActiveAIProviderTooltip))]
        [NotifyPropertyChangedFor(nameof(TermsLinkUri))]
        [NotifyPropertyChangedFor(nameof(PrivacyLinkUri))]
        [NotifyPropertyChangedFor(nameof(HasTermsLink))]
        [NotifyPropertyChangedFor(nameof(HasPrivacyLink))]
        [NotifyPropertyChangedFor(nameof(HasLegalLinks))]
        private bool _isAllowedByGPO;

        [ObservableProperty]
        private PasteActionError _pasteActionError = PasteActionError.None;

        [ObservableProperty]
        private string _query = string.Empty;

        private bool _pasteFormatsDirty;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasIndeterminateTransformProgress))]
        private double _transformProgress = double.NaN;

        public ObservableCollection<PasteFormat> StandardPasteFormats { get; } = [];

        public ObservableCollection<PasteFormat> CustomActionPasteFormats { get; } = [];

        public int PowerScriptCount => GetApplicablePowerScripts().Count;

        public bool IsPowerScriptRunning { get; private set; }

        internal nint PasteTarget { get; set; }

        public bool HasPendingPowerScriptResult => _pendingPowerScriptResult is not null;

        private void SetPendingPowerScriptResult(DataPackage result)
        {
            _pendingPowerScriptResult = result;
            OnPropertyChanged(nameof(HasPendingPowerScriptResult));
        }

        [RelayCommand]
        private void CopyPowerScriptResult()
        {
            if (_pendingPowerScriptResult is not { } result)
            {
                return;
            }

            try
            {
                ClipboardHelper.CopyResult(result);
                SetPendingPowerScriptResult(null);
            }
            catch (Exception ex)
            {
                Logger.LogError("Unable to copy the PowerScript result", ex);
                PasteActionError = PasteActionError.FromException(ex);
            }
        }

        public bool IsCustomAIServiceEnabled
        {
            get
            {
                if (!IsAllowedByGPO || !_userSettings.IsAIEnabled)
                {
                    return false;
                }

                // Check if there are any allowed providers
                if (!AllowedAIProviders.Any())
                {
                    return false;
                }

                // We should handle the IsAIEnabled logic in settings, don't check again here.
                // If setting says yes, and here should pass check, and if error happens, it happens.
                return true;
            }
        }

        public bool IsCustomAIAvailable => IsCustomAIServiceEnabled && ClipboardHasDataForCustomAI;

        public bool IsAdvancedAIEnabled
        {
            get
            {
                if (!IsAllowedByGPO || !_userSettings.IsAIEnabled)
                {
                    return false;
                }

                if (!AdvancedAIProviderResolver.TryResolveAdvancedProvider(_userSettings?.PasteAIConfiguration, providerIdOverride: null, out _))
                {
                    return false;
                }

                return _credentialsProvider.IsConfigured();
            }
        }

        public ObservableCollection<PasteAIProviderDefinition> AIProviders => _userSettings?.PasteAIConfiguration?.Providers ?? new ObservableCollection<PasteAIProviderDefinition>();

        public IEnumerable<PasteAIProviderDefinition> AllowedAIProviders
        {
            get
            {
                var providers = AIProviders;
                if (providers is null || providers.Count == 0)
                {
                    return Enumerable.Empty<PasteAIProviderDefinition>();
                }

                return providers.Where(IsProviderAllowedByGPO);
            }
        }

        public PasteAIProviderDefinition ActiveAIProvider
        {
            get
            {
                var provider = _userSettings?.PasteAIConfiguration?.ActiveProvider;
                if (provider is null || !IsProviderAllowedByGPO(provider))
                {
                    return null;
                }

                return provider;
            }
        }

        public string ActiveAIProviderTooltip
        {
            get
            {
                var resourceLoader = ResourceLoaderInstance.ResourceLoader;
                var provider = ActiveAIProvider;

                if (provider is null)
                {
                    return resourceLoader.GetString("AIProviderButtonTooltipEmpty");
                }

                var format = resourceLoader.GetString("AIProviderButtonTooltipFormat");
                var displayName = provider.DisplayName;

                if (!string.IsNullOrEmpty(format))
                {
                    return string.Format(CultureInfo.CurrentCulture, format, displayName);
                }

                return displayName;
            }
        }

        private AIServiceTypeMetadata GetActiveProviderMetadata()
        {
            var provider = ActiveAIProvider ?? AllowedAIProviders.FirstOrDefault();
            var serviceType = provider?.ServiceTypeKind ?? AIServiceType.OpenAI;
            return AIServiceTypeRegistry.GetMetadata(serviceType);
        }

        public Uri TermsLinkUri
        {
            get
            {
                var metadata = GetActiveProviderMetadata();
                return metadata.HasTermsLink ? metadata.TermsUri : null;
            }
        }

        public Uri PrivacyLinkUri
        {
            get
            {
                var metadata = GetActiveProviderMetadata();
                return metadata.HasPrivacyLink ? metadata.PrivacyUri : null;
            }
        }

        public bool HasTermsLink => GetActiveProviderMetadata().HasTermsLink;

        public bool HasPrivacyLink => GetActiveProviderMetadata().HasPrivacyLink;

        public bool HasLegalLinks => HasTermsLink || HasPrivacyLink;

        public bool ClipboardHasData => AvailableClipboardFormats != ClipboardFormat.None;

        public bool ClipboardHasDataForCustomAI => PasteFormat.SupportsClipboardFormats(CustomAIFormat, AvailableClipboardFormats);

        public bool ShowClipboardPreview => _userSettings.EnableClipboardPreview;

        public bool ShowClipboardHistoryButton => ClipboardHistoryEnabled;

        public bool ShowAIPasteSection => _userSettings.ShowAIPaste && IsAllowedByGPO;

        public bool HasIndeterminateTransformProgress => double.IsNaN(TransformProgress);

        private PasteFormats CustomAIFormat => GetCustomAIFormat();

        private PasteFormats GetCustomAIFormat(string providerIdOverride = null) =>
            _userSettings.IsAIEnabled && AdvancedAIProviderResolver.TryResolveAdvancedProvider(_userSettings?.PasteAIConfiguration, providerIdOverride, out _)
                ? PasteFormats.KernelQuery
                : PasteFormats.CustomTextTransformation;

        private bool Visible
        {
            get
            {
                try
                {
                    return GetMainWindow()?.Visible is true;
                }
                catch (COMException)
                {
                    return false; // window is closed
                }
            }
        }

        public event EventHandler PreviewRequested;

        public OptionsViewModel(IFileSystem fileSystem, IAICredentialsProvider credentialsProvider, IUserSettings userSettings, IPasteFormatExecutor pasteFormatExecutor, ICustomActionTransformService customActionTransformService)
        {
            _credentialsProvider = credentialsProvider;
            _userSettings = userSettings;
            _pasteFormatExecutor = pasteFormatExecutor;
            _customActionTransformService = customActionTransformService;
            _powerScriptDiscovery = new(
                () => Task.Run(PowerScriptsService.GetAdvancedPasteScriptsAsync),
                scripts =>
                {
                    if (scripts.Count == 0 && _powerScripts.Count == 0)
                    {
                        return;
                    }

                    _powerScripts = scripts;
                    OnPropertyChanged(nameof(PowerScriptCount));
                    EnqueueRefreshPasteFormats();
                },
                ex =>
                {
                    Logger.LogError("Unable to discover Advanced Paste PowerScripts.", ex);
                    if (!IsBusy && !PasteActionError.HasText)
                    {
                        PasteActionError = PasteActionError.FromException(new PasteActionException(
                            ResourceLoaderInstance.ResourceLoader.GetString("PowerScriptsDiscoveryFailed"), ex));
                    }
                });

            GeneratedResponses = [];
            GeneratedResponses.CollectionChanged += (s, e) =>
            {
                OnPropertyChanged(nameof(HasMultipleResponses));
                OnPropertyChanged(nameof(CurrentIndexDisplay));
            };

            ClipboardHistoryEnabled = IsClipboardHistoryEnabled();
            UpdateOpenAIKey();
            _clipboardTimer = new() { Interval = TimeSpan.FromSeconds(1) };
            _clipboardTimer.Tick += ClipboardTimer_Tick;
            _clipboardTimer.Start();

            RefreshPasteFormats();
            UpdateAIProviderActiveFlags();
            _userSettings.Changed += UserSettings_Changed;
            PropertyChanged += (_, e) =>
            {
                string[] dirtyingProperties = [nameof(Query), nameof(IsCustomAIServiceEnabled), nameof(IsCustomAIAvailable), nameof(AvailableClipboardFormats)];

                if (dirtyingProperties.Contains(e.PropertyName))
                {
                    EnqueueRefreshPasteFormats();
                }
            };

            try
            {
                // Delete file that is no longer needed but might have been written by previous version and contain sensitive information.
                fileSystem.File.Delete(new SettingsUtils(fileSystem).GetSettingsFilePath(Constants.AdvancedPasteModuleName, "lastQuery.json"));
            }
            catch
            {
            }
        }

        private static MainWindow GetMainWindow() => (App.Current as App)?.GetMainWindow();

        private async void ClipboardTimer_Tick(object sender, object e)
        {
            if (Visible)
            {
                await ReadClipboardAsync();
            }
        }

        private void UserSettings_Changed(object sender, EventArgs e)
        {
            UpdateAIProviderActiveFlags();
            OnPropertyChanged(nameof(IsCustomAIServiceEnabled));
            OnPropertyChanged(nameof(ClipboardHasDataForCustomAI));
            OnPropertyChanged(nameof(IsCustomAIAvailable));
            OnPropertyChanged(nameof(IsAdvancedAIEnabled));
            OnPropertyChanged(nameof(AIProviders));
            OnPropertyChanged(nameof(AllowedAIProviders));
            OnPropertyChanged(nameof(ShowClipboardPreview));
            OnPropertyChanged(nameof(ShowAIPasteSection));
            OnPropertyChanged(nameof(PowerScriptCount));

            NotifyActiveProviderChanged();

            EnqueueRefreshPasteFormats();
        }

        private void EnqueueRefreshPasteFormats()
        {
            if (_pasteFormatsDirty)
            {
                return;
            }

            _pasteFormatsDirty = true;
            _dispatcherQueue.TryEnqueue(() =>
            {
                RefreshPasteFormats();
                _pasteFormatsDirty = false;
            });
        }

        private PasteFormat CreateStandardPasteFormat(PasteFormats format)
        {
            var providerId = GetProviderIdForFormat(format);
            return PasteFormat.CreateStandardFormat(format, AvailableClipboardFormats, IsCustomAIServiceEnabled, ResourceLoaderInstance.ResourceLoader.GetString, providerId);
        }

        private PasteFormat CreateCustomAIPasteFormat(string name, string prompt, bool isSavedQuery, string providerId = null) =>
            PasteFormat.CreateCustomAIFormat(GetCustomAIFormat(providerId), name, prompt, isSavedQuery, AvailableClipboardFormats, IsCustomAIServiceEnabled, providerId);

        private string GetProviderIdForFormat(PasteFormats format) =>
            format switch
            {
                PasteFormats.FixSpellingAndGrammar => _userSettings.FixSpellingAndGrammarProviderId,
                _ => string.Empty,
            };

        private IReadOnlyList<PowerScriptInfo> GetApplicablePowerScripts() =>
            PowerScriptsService.GetApplicableScripts(_powerScripts, enabled: true, _powerScriptClipboard);

        private IEnumerable<PasteFormat> CreatePowerScriptPasteFormats() =>
            GetApplicablePowerScripts().Select(script => PasteFormat.CreatePowerScriptFormat(script, isEnabled: true));

        private void UpdateAIProviderActiveFlags()
        {
            var providers = _userSettings?.PasteAIConfiguration?.Providers;
            if (providers is not null)
            {
                var activeId = ActiveAIProvider?.Id;

                foreach (var provider in providers)
                {
                    provider.IsActive = !string.IsNullOrEmpty(activeId) && string.Equals(provider.Id, activeId, StringComparison.OrdinalIgnoreCase);
                }
            }

            NotifyActiveProviderChanged();
        }

        private void NotifyActiveProviderChanged()
        {
            OnPropertyChanged(nameof(ActiveAIProvider));
            OnPropertyChanged(nameof(ActiveAIProviderTooltip));
            OnPropertyChanged(nameof(TermsLinkUri));
            OnPropertyChanged(nameof(PrivacyLinkUri));
            OnPropertyChanged(nameof(HasTermsLink));
            OnPropertyChanged(nameof(HasPrivacyLink));
            OnPropertyChanged(nameof(HasLegalLinks));
        }

        private void RefreshPasteFormats()
        {
            var ctrlString = ResourceLoaderInstance.ResourceLoader.GetString("CtrlKey");
            int shortcutNum = 0;

            string GetNextShortcutText()
            {
                shortcutNum++;
                return shortcutNum <= 9 ? $"{ctrlString}+{shortcutNum}" : string.Empty;
            }

            IEnumerable<PasteFormat> FilterAndSort(IEnumerable<PasteFormat> pasteFormats) =>
                from pasteFormat in pasteFormats
                let comparison = StringComparison.CurrentCultureIgnoreCase
                where pasteFormat.Name.Contains(Query, comparison) || pasteFormat.Prompt.Contains(Query, comparison)
                orderby pasteFormat.IsEnabled descending
                select pasteFormat;

            void UpdateFormats(ObservableCollection<PasteFormat> collection, IEnumerable<PasteFormat> pasteFormats)
            {
                // Hack: Clear collection via repeated RemoveAt to avoid this crash, which seems to occasionally occur when using Clear:
                // https://github.com/microsoft/microsoft-ui-xaml/issues/8684
                while (collection.Count > 0)
                {
                    collection.RemoveAt(collection.Count - 1);
                }

                foreach (var format in FilterAndSort(pasteFormats))
                {
                    if (format.IsEnabled)
                    {
                        format.ShortcutText = GetNextShortcutText();
                    }

                    collection.Add(format);
                }
            }

            UpdateFormats(StandardPasteFormats, Enum.GetValues<PasteFormats>()
                                                    .Where(format => PasteFormat.MetadataDict[format].IsCoreAction || _userSettings.AdditionalActions.Contains(format))
                                                    .Select(CreateStandardPasteFormat)
                                                    .Concat(CreatePowerScriptPasteFormats()));

            UpdateFormats(
                CustomActionPasteFormats,
                IsCustomAIServiceEnabled ? _userSettings.CustomActions.Select(customAction => CreateCustomAIPasteFormat(customAction.Name, customAction.Prompt, isSavedQuery: true, customAction.ProviderId)) : []);
        }

        public void Dispose()
        {
            _clipboardTimer.Stop();
            _pasteActionCancellationTokenSource?.Dispose();
            GC.SuppressFinalize(this);
        }

        public async Task ReadClipboardAsync()
        {
            if (IsBusy)
            {
                return;
            }

            try
            {
                var sequence = NativeMethods.GetClipboardSequenceNumber();
                var clipboard = Clipboard.GetContent();
                ClipboardData = clipboard;
                AvailableClipboardFormats = clipboard != null ? await clipboard.GetAvailableFormatsAsync() : ClipboardFormat.None;
                var snapshot = await PowerScriptClipboard.ReadAsync(clipboard);
                if (snapshot.HasText != _powerScriptClipboard.HasText || snapshot.HasBitmap != _powerScriptClipboard.HasBitmap ||
                    !snapshot.Files.SequenceEqual(_powerScriptClipboard.Files, StringComparer.OrdinalIgnoreCase))
                {
                    _powerScriptClipboard = snapshot;
                    OnPropertyChanged(nameof(PowerScriptCount));
                    EnqueueRefreshPasteFormats();
                }

                await UpdateClipboardPreviewAsync();

                // Skip ambiguous storage items (e.g. mixed files and folders) and unpublished results.
                if (DateTime.UtcNow >= _nextTempCleanupUtc && clipboard != null && _pendingPowerScriptResult is null &&
                    (!clipboard.Contains(StandardDataFormats.StorageItems) || (snapshot.Files.Count > 0 && snapshot.Files.All(System.IO.Path.IsPathFullyQualified))) &&
                    sequence == NativeMethods.GetClipboardSequenceNumber())
                {
                    _nextTempCleanupUtc = DateTime.UtcNow.AddDays(1);
                    try
                    {
                        await Task.Run(() => AdvancedPasteTempFileManager.CleanupStaleDirectories(TimeSpan.FromDays(1), snapshot.Files));
                    }
                    catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                    {
                        Logger.LogDebug($"Unable to enumerate Advanced Paste temporary files: {ex.Message}");
                    }
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                // Logger.LogDebug("Failed to read clipboard content", ex);
                ClipboardData = null;
                AvailableClipboardFormats = ClipboardFormat.None;
                _powerScriptClipboard = PowerScriptClipboard.Empty;
                OnPropertyChanged(nameof(PowerScriptCount));
                EnqueueRefreshPasteFormats();
                await UpdateClipboardPreviewAsync();
            }
        }

        private async Task UpdateClipboardPreviewAsync()
        {
            if (ClipboardData is null || !ClipboardHasData)
            {
                ResetClipboardPreview();
                _currentClipboardHistoryId = null;
                _lastClipboardSequenceNumber = 0;
                _currentClipboardTimestamp = null;
                _lastClipboardFormats = ClipboardFormat.None;
                return;
            }

            var formatsChanged = AvailableClipboardFormats != _lastClipboardFormats;
            _lastClipboardFormats = AvailableClipboardFormats;

            var clipboardChanged = await UpdateClipboardTimestampAsync(formatsChanged);

            // Create ClipboardItem directly from current clipboard data using helper
            CurrentClipboardItem = await ClipboardItemHelper.CreateFromCurrentClipboardAsync(
                ClipboardData,
                AvailableClipboardFormats,
                _currentClipboardTimestamp,
                clipboardChanged ? null : CurrentClipboardItem?.Image);
        }

        private async Task<bool> UpdateClipboardTimestampAsync(bool formatsChanged)
        {
            bool clipboardChanged = formatsChanged;

            var currentSequenceNumber = NativeMethods.GetClipboardSequenceNumber();
            if (_lastClipboardSequenceNumber != currentSequenceNumber)
            {
                clipboardChanged = true;
                _lastClipboardSequenceNumber = currentSequenceNumber;
            }

            if (Clipboard.IsHistoryEnabled())
            {
                try
                {
                    var historyItems = await Clipboard.GetHistoryItemsAsync();
                    if (historyItems.Status == ClipboardHistoryItemsResultStatus.Success && historyItems.Items.Count > 0)
                    {
                        var latest = historyItems.Items[0];
                        if (_currentClipboardHistoryId != latest.Id)
                        {
                            clipboardChanged = true;
                            _currentClipboardHistoryId = latest.Id;
                        }

                        _currentClipboardTimestamp = latest.Timestamp;
                        _clipboardHistoryUnavailableLogged = false;
                        return clipboardChanged;
                    }
                }
                catch (Exception ex)
                {
                    if (!_clipboardHistoryUnavailableLogged)
                    {
                        Logger.LogDebug("Failed to access clipboard history timestamp", ex.Message);
                        _clipboardHistoryUnavailableLogged = true;
                    }
                }
            }

            if (!_currentClipboardTimestamp.HasValue || clipboardChanged)
            {
                _currentClipboardTimestamp = DateTimeOffset.Now;
                clipboardChanged = true;
            }

            return clipboardChanged;
        }

        private void ResetClipboardPreview()
        {
            // Clear to avoid leaks due to Garbage Collection not clearing the bitmap from memory
            if (CurrentClipboardItem?.Image is not null)
            {
                CurrentClipboardItem.Image.ClearValue(BitmapImage.UriSourceProperty);
            }

            CurrentClipboardItem = null;
        }

        internal async Task<long> OnShowAsync()
        {
            var generation = _powerScriptDiscovery.Invalidate();
            _powerScripts = [];
            PasteActionError = PasteActionError.None;
            Query = string.Empty;
            CoachingExplanation = null;

            await ReadClipboardAsync();

            OnPropertyChanged(nameof(PowerScriptCount));
            RefreshPasteFormats();

            if (UpdateOpenAIKey())
            {
                GetMainWindow()?.StartLoading();

                _dispatcherQueue.TryEnqueue(() =>
                {
                    GetMainWindow()?.FinishLoading(IsCustomAIServiceEnabled);
                    OnPropertyChanged(nameof(InputTxtBoxPlaceholderText));
                    OnPropertyChanged(nameof(CustomAIUnavailableErrorText));
                    OnPropertyChanged(nameof(IsCustomAIServiceEnabled));
                    OnPropertyChanged(nameof(IsAdvancedAIEnabled));
                    OnPropertyChanged(nameof(IsCustomAIAvailable));
                });
            }

            ClipboardHistoryEnabled = IsClipboardHistoryEnabled();
            GeneratedResponses.Clear();
            return generation;
        }

        internal void DiscoverPowerScripts(long generation) => _ = _powerScriptDiscovery.RefreshAsync(generation);

        internal void InvalidatePowerScriptDiscovery() => _powerScriptDiscovery.Invalidate();

        // List to store generated responses
        public ObservableCollection<string> GeneratedResponses { get; set; } = [];

        // Index to keep track of the current response
        private int _currentResponseIndex;

        public int CurrentResponseIndex
        {
            get => _currentResponseIndex;
            set
            {
                if (value >= 0 && value < GeneratedResponses.Count)
                {
                    SetProperty(ref _currentResponseIndex, value);
                    CustomFormatResult = GeneratedResponses[_currentResponseIndex];
                    OnPropertyChanged(nameof(CurrentIndexDisplay));
                }
            }
        }

        public bool HasMultipleResponses => GeneratedResponses.Count > 1;

        public string CurrentIndexDisplay => $"{CurrentResponseIndex + 1}/{GeneratedResponses.Count}";

        public string InputTxtBoxPlaceholderText
            => ResourceLoaderInstance.ResourceLoader.GetString(ClipboardHasData ? "CustomFormatTextBox/PlaceholderText" : "ClipboardEmptyWarning");

        public string CustomAIUnavailableErrorText
        {
            get
            {
                if (!IsAllowedByGPO)
                {
                    return ResourceLoaderInstance.ResourceLoader.GetString("OpenAIGpoDisabled");
                }

                if (!IsCustomAIServiceEnabled)
                {
                    return ResourceLoaderInstance.ResourceLoader.GetString("OpenAINotConfigured");
                }

                if (!ClipboardHasDataForCustomAI)
                {
                    return ResourceLoaderInstance.ResourceLoader.GetString("ClipboardEmptyWarning");
                }
                else
                {
                    return string.Empty;
                }
            }
        }

        [ObservableProperty]
        private string _customFormatResult;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasCoachingExplanation))]
        private string _coachingExplanation;

        public bool HasCoachingExplanation => !string.IsNullOrEmpty(CoachingExplanation);

        [RelayCommand]
        public async Task PasteCustomAsync()
        {
            var text = GeneratedResponses.ElementAtOrDefault(CurrentResponseIndex);

            if (!string.IsNullOrEmpty(text))
            {
                await CopyPasteAndHideAsync(DataPackageHelpers.CreateFromText(text));
            }
        }

        private async Task CopyPasteAndHideAsync(DataPackage package)
        {
            await ClipboardHelper.TryCopyPasteAsync(package, HideWindow);
            Query = string.Empty;

            // Delete any temp files created. A delay is needed to ensure the file is not in use by the target application -
            // for example, when pasting onto File Explorer, the paste operation will trigger a file copy.
            _ = Task.Run(() => package.GetView().TryCleanupAfterDelayAsync(TimeSpan.FromSeconds(30)));
        }

        // Command to select the previous custom format
        [RelayCommand]
        public void PreviousCustomFormat()
        {
            if (CurrentResponseIndex > 0)
            {
                CurrentResponseIndex--;
            }
        }

        // Command to select the next custom format
        [RelayCommand]
        public void NextCustomFormat()
        {
            if (CurrentResponseIndex < GeneratedResponses.Count - 1)
            {
                CurrentResponseIndex++;
            }
        }

        // Command to open the Settings window.
        [RelayCommand]
        public void OpenSettings()
        {
            try
            {
                var exePath = System.IO.Path.Combine(
                    ManagedCommon.PowerToysPathResolver.GetPowerToysInstallPath(),
                    "PowerToys.exe");

                if (exePath != null && System.IO.File.Exists(exePath))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = exePath,
                        Arguments = "--open-settings=AdvancedPaste",
                        UseShellExecute = false,
                    });
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to open settings", ex);
            }

            GetMainWindow()?.Close();
        }

        internal async Task ExecutePasteFormatAsync(PasteFormats format, PasteActionSource source, bool forceCoaching = false)
        {
            await ReadClipboardAsync();
            await ExecutePasteFormatAsync(CreateStandardPasteFormat(format), source, forceCoaching);
        }

        internal async Task ExecutePasteFormatAsync(PasteFormat pasteFormat, PasteActionSource source, bool forceCoaching = false)
        {
            if (IsBusy)
            {
                Logger.LogWarning($"Execution of {pasteFormat.Format} from {source} suppressed as busy");
                return;
            }

            if (!pasteFormat.IsEnabled)
            {
                PasteActionError = PasteActionError.FromResourceId(pasteFormat.SupportsClipboardFormats(AvailableClipboardFormats) ? "PasteError" : "ClipboardEmptyWarning");
                return;
            }

            var elapsedWatch = Stopwatch.StartNew();
            Logger.LogDebug($"Started executing {pasteFormat.Format} from source {source}");

            IsPowerScriptRunning = pasteFormat.Format == PasteFormats.PowerScript;
            IsBusy = true;
            _pasteActionCancellationTokenSource = new();
            TransformProgress = double.NaN;
            PasteActionError = PasteActionError.None;
            Query = pasteFormat.Query;

            try
            {
                // Minimum time to show busy spinner for AI actions when triggered by global keyboard shortcut.
                var aiActionMinTaskTime = TimeSpan.FromSeconds(1.5);
                var delayTask = (Visible && source == PasteActionSource.GlobalKeyboardShortcut) ? Task.Delay(aiActionMinTaskTime) : Task.CompletedTask;
                var pasteIntent = IsPowerScriptRunning
                    ? new PowerScriptPasteIntent(PasteTarget, NativeMethods.GetClipboardSequenceNumber())
                    : default;
                var clipboard = Clipboard.GetContent();
                DataPackage dataPackage;
                if (pasteFormat.Format == PasteFormats.PowerScript)
                {
                    SetPendingPowerScriptResult(null);
                    var parameters = await PowerScriptParametersPage.ShowAsync(pasteFormat.Script, _pasteActionCancellationTokenSource.Token);
                    dataPackage = await Task.Run(() => PowerScriptsService.TransformAsync(pasteFormat.Script, clipboard, parameters, _pasteActionCancellationTokenSource.Token));
                }
                else
                {
                    dataPackage = await _pasteFormatExecutor.ExecutePasteFormatAsync(pasteFormat, clipboard, source, _pasteActionCancellationTokenSource.Token, this);
                }

                await delayTask;

                var outputText = pasteFormat.Metadata.CanPreview ? await dataPackage.GetView().GetTextOrEmptyAsync() : string.Empty;
                bool isCoachingAction = pasteFormat.Format == PasteFormats.FixSpellingAndGrammar &&
                    (forceCoaching || (_userSettings.FixSpellingAndGrammarCoachingEnabled && !_userSettings.FixSpellingAndGrammarCoachingShortcutSet));
                bool shouldPreview = pasteFormat.Metadata.CanPreview && _userSettings.ShowCustomPreview && !string.IsNullOrEmpty(outputText) && source != PasteActionSource.GlobalKeyboardShortcut;

                // Coaching mode forces preview even for global keyboard shortcuts
                if (isCoachingAction && !string.IsNullOrEmpty(outputText))
                {
                    shouldPreview = true;
                }

                if (shouldPreview)
                {
                    GeneratedResponses.Add(outputText);
                    CurrentResponseIndex = GeneratedResponses.Count - 1;

                    if (isCoachingAction)
                    {
                        await GenerateCoachingExplanationAsync(outputText);
                    }
                    else
                    {
                        CoachingExplanation = null;
                    }

                    PreviewRequested?.Invoke(this, EventArgs.Empty);
                }
                else if (IsPowerScriptRunning)
                {
                    await DeliverPowerScriptResultAsync(pasteIntent, dataPackage, _pasteActionCancellationTokenSource.Token);
                }
                else
                {
                    await CopyPasteAndHideAsync(dataPackage);
                }
            }
            catch (OperationCanceledException) when (_pasteActionCancellationTokenSource.IsCancellationRequested)
            {
                Logger.LogDebug("Paste action canceled.");
            }
            catch (Exception ex)
            {
                Logger.LogError("Error executing paste format", ex);
                PasteActionError = PasteActionError.FromException(ex);
            }

            IsBusy = false;
            IsPowerScriptRunning = false;
            _pasteActionCancellationTokenSource?.Dispose();
            _pasteActionCancellationTokenSource = null;
            elapsedWatch.Stop();
            Logger.LogDebug($"Finished executing {pasteFormat.Format} from source {source}; timeTakenMs={elapsedWatch.ElapsedMilliseconds}");
        }

        private async Task DeliverPowerScriptResultAsync(PowerScriptPasteIntent intent, DataPackage result, CancellationToken token)
        {
            var pasted = false;
            try
            {
                var picker = GetMainWindow();
                pasted = await intent.TryDeliverAsync(
                    picker?.GetWindowHandle() ?? 0,
                    () => (nint)Windows.Win32.PInvoke.GetForegroundWindow(),
                    NativeMethods.GetClipboardSequenceNumber,
                    () => picker?.Hide(),
                    () => picker?.AppWindow.Show(false),
                    expected => ClipboardHelper.TryCopyPowerScriptResultAsync(result, expected, token),
                    ClipboardHelper.SendPasteKeyCombination,
                    token);
                if (pasted)
                {
                    Query = string.Empty;
                }
            }
            finally
            {
                if (!pasted && !token.IsCancellationRequested)
                {
                    SetPendingPowerScriptResult(result);
                }
            }
        }

        private async Task GenerateCoachingExplanationAsync(string correctedText)
        {
            try
            {
                var originalText = ClipboardData != null ? await ClipboardData.GetTextOrEmptyAsync() : string.Empty;

                if (string.IsNullOrEmpty(originalText))
                {
                    CoachingExplanation = null;
                    return;
                }

                static string NormalizeForComparison(string s) =>
                    s.Replace('\u2018', '\'') // left single quote
                     .Replace('\u2019', '\'') // right single quote / apostrophe
                     .Replace('\u201C', '"') // left double quote
                     .Replace('\u201D', '"') // right double quote
                     .Replace('\u2013', '-') // en dash
                     .Replace('\u2014', '-'); // em dash

                if (string.Equals(NormalizeForComparison(originalText), NormalizeForComparison(correctedText), StringComparison.Ordinal))
                {
                    CoachingExplanation = null;
                    return;
                }

                var coachingInstruction = string.IsNullOrWhiteSpace(_userSettings.FixSpellingAndGrammarCoachingPrompt)
                    ? AdvancedPasteDefaultPrompts.FixSpellingAndGrammarCoaching
                    : _userSettings.FixSpellingAndGrammarCoachingPrompt;
                var coachingInputText = $"Original:\n\"{originalText}\"\n\nCorrected:\n\"{correctedText}\"";

                var coachingSystemPrompt = string.IsNullOrWhiteSpace(_userSettings.FixSpellingAndGrammarCoachingSystemPrompt)
                    ? AdvancedPasteDefaultPrompts.FixSpellingAndGrammarCoachingSystem
                    : _userSettings.FixSpellingAndGrammarCoachingSystemPrompt;

                var coachingProviderId = _userSettings.FixSpellingAndGrammarCoachingProviderId;
                if (string.IsNullOrWhiteSpace(coachingProviderId))
                {
                    coachingProviderId = _userSettings.FixSpellingAndGrammarProviderId;
                }

                var result = await _customActionTransformService.TransformAsync(
                    coachingInstruction,
                    coachingInputText,
                    null,
                    _pasteActionCancellationTokenSource?.Token ?? CancellationToken.None,
                    null,
                    coachingSystemPrompt,
                    string.IsNullOrWhiteSpace(coachingProviderId) ? null : coachingProviderId);

                CoachingExplanation = result?.Content;
            }
            catch (Exception ex)
            {
                Logger.LogError("Error generating coaching explanation", ex);
                CoachingExplanation = null;
            }
        }

        internal async Task ExecutePasteFormatAsync(VirtualKey key)
        {
            var pasteFormat = StandardPasteFormats.Concat(CustomActionPasteFormats)
                                                  .Where(pasteFormat => pasteFormat.IsEnabled)
                                                  .ElementAtOrDefault(key - VirtualKey.Number1);

            if (pasteFormat != null)
            {
                await ExecutePasteFormatAsync(pasteFormat, PasteActionSource.InAppKeyboardShortcut);
            }
        }

        internal async Task ExecuteCustomActionAsync(int customActionId, PasteActionSource source)
        {
            Logger.LogTrace();

            var customAction = _userSettings.CustomActions.FirstOrDefault(customAction => customAction.Id == customActionId);

            if (customAction != null)
            {
                await ReadClipboardAsync();
                await ExecutePasteFormatAsync(CreateCustomAIPasteFormat(customAction.Name, customAction.Prompt, isSavedQuery: true, customAction.ProviderId), source);
            }
        }

        internal async Task ExecuteCustomAIFormatFromCurrentQueryAsync(PasteActionSource triggerSource)
        {
            var customAction = _userSettings.CustomActions
                                            .FirstOrDefault(customAction => Models.KernelQueryCache.CacheKey.PromptComparer.Equals(customAction.Prompt, Query));

            await ExecutePasteFormatAsync(CreateCustomAIPasteFormat(customAction?.Name ?? "Default", Query, isSavedQuery: customAction != null, customAction?.ProviderId), triggerSource);
        }

        private void HideWindow() => GetMainWindow()?.Hide();

        private bool IsClipboardHistoryEnabled()
        {
            string registryKey = @"HKEY_CURRENT_USER\Software\Microsoft\Clipboard\";
            try
            {
                int enableClipboardHistory = (int)Registry.GetValue(registryKey, "EnableClipboardHistory", false);
                return enableClipboardHistory != 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void UpdateAllowedByGPO()
        {
            IsAllowedByGPO = AdvancedPastePolicy.IsOnlineAIAllowed;
        }

        private bool IsProviderAllowedByGPO(PasteAIProviderDefinition provider)
        {
            return AdvancedPastePolicy.IsProviderAllowed(provider);
        }

        private bool UpdateOpenAIKey()
        {
            UpdateAllowedByGPO();

            return _credentialsProvider.Refresh();
        }

        [RelayCommand]
        private async Task SetActiveProviderAsync(PasteAIProviderDefinition provider)
        {
            if (provider is null || string.IsNullOrEmpty(provider.Id))
            {
                return;
            }

            if (string.Equals(ActiveAIProvider?.Id, provider.Id, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            try
            {
                await _userSettings.SetActiveAIProviderAsync(provider.Id);
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to activate AI provider", ex);
                return;
            }

            UpdateAIProviderActiveFlags();
            OnPropertyChanged(nameof(AIProviders));
            NotifyActiveProviderChanged();
            EnqueueRefreshPasteFormats();
        }

        public async Task CancelPasteActionAsync()
        {
            if (_pasteActionCancellationTokenSource != null)
            {
                await _pasteActionCancellationTokenSource.CancelAsync();
            }
        }

        void IProgress<double>.Report(double value)
        {
            ReportProgress(value);
        }

        private void ReportProgress(double value)
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                TransformProgress = value;
            });
        }
    }
}
