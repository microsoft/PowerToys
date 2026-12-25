#pragma warning disable IDE0073, SA1636
// Copyright (c) Brice Lambson
// The Brice Lambson licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.  Code forked from Brice Lambson's https://github.com/bricelam/ImageResizer/
#pragma warning restore IDE0073, SA1636

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using ImageResizer.Helpers;
using ImageResizer.Models;
using ManagedCommon;
using Microsoft.UI.Dispatching;

namespace ImageResizer.Properties
{
    /// <summary>
    /// Represents the availability state of AI Super Resolution feature.
    /// </summary>
    public enum AiAvailabilityState
    {
        NotSupported,      // System doesn't support AI (architecture issue or policy disabled)
        ModelNotReady,     // AI supported but model not downloaded
        Ready,             // AI fully ready to use
    }

    public sealed partial class Settings : IDataErrorInfo, INotifyPropertyChanged
    {
        private const int WatcherDebounceDelayMs = 500;
        private static readonly IFileSystem _fileSystem = new FileSystem();
        private static readonly JsonSerializerOptions _jsonSerializerOptions = new JsonSerializerOptions
        {
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };

        // Used to synchronize access to the settings.json file (in-process only)
        private static readonly System.Threading.Lock _jsonSyncLock = new();

        // Lock for debouncing watcher events.
        private static readonly Lock _debounceLock = new();

        // Cached UI thread DispatcherQueue for cross-thread property change notifications
        private static DispatcherQueue _uiDispatcherQueue;

        private static CompositeFormat _valueMustBeBetween;

        private static CompositeFormat ValueMustBeBetween =>
            _valueMustBeBetween ??= System.Text.CompositeFormat.Parse(ResourceLoaderInstance.GetString("ValueMustBeBetween"));

        private static string _settingsPath = _fileSystem.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys", "Image Resizer", "settings.json");

        // Watches for external changes to settings file.
        private static IFileSystemWatcher _watcher;
        private static bool _isWatcherInitialized;

        // Executed when the watcher detects a file update.
        private static Action _reloadAction;

        // Debounce token for watcher events.
        private static CancellationTokenSource _debounceCts;

        [Flags]
        private enum DialogOwnedOptions
        {
            None = 0,
            ShrinkOnly = 1 << 0,
            Replace = 1 << 1,
            IgnoreOrientation = 1 << 2,
            RemoveMetadata = 1 << 3,
            CustomSize = 1 << 4,
            AiSize = 1 << 5,
        }

        private bool _isFirstLoad = true;
        private bool _isReloading;
        private DialogOwnedOptions _dirtyDialogOptions;

        private string _fileNameFormat;
        private bool _shrinkOnly;
        private int _selectedSizeIndex;
        private bool _replace;
        private bool _ignoreOrientation;
        private bool _removeMetadata;
        private int _jpegQualityLevel;
        private PngInterlaceOption _pngInterlaceOption;
        private TiffCompressOption _tiffCompressOption;
        private string _fileName;
        private bool _keepDateModified;
        private System.Guid _fallbackEncoder;
        private CustomSize _customSize;
        private AiSize _aiSize;

        public Settings()
        {
            SelectedSizeIndex = 0;
            ShrinkOnly = false;
            Replace = false;
            IgnoreOrientation = true;
            RemoveMetadata = false;
            JpegQualityLevel = 90;
            PngInterlaceOption = Models.PngInterlaceOption.Default;
            TiffCompressOption = Models.TiffCompressOption.Default;
            FileName = "%1 (%2)";
            Sizes = new ObservableCollection<ResizeSize>
            {
                new ResizeSize(0, "$small$", ResizeFit.Fit, 854, 480, ResizeUnit.Pixel),
                new ResizeSize(1, "$medium$", ResizeFit.Fit, 1366, 768, ResizeUnit.Pixel),
                new ResizeSize(2, "$large$", ResizeFit.Fit, 1920, 1080, ResizeUnit.Pixel),
                new ResizeSize(3, "$phone$", ResizeFit.Fit, 320, 568, ResizeUnit.Pixel),
            };
            KeepDateModified = false;
            FallbackEncoder = new System.Guid("19e4a5aa-5662-4fc5-a0c0-1758028e1057");
            CustomSize = new CustomSize(ResizeFit.Fit, 1024, 640, ResizeUnit.Pixel);
            AiSize = new AiSize(2);
            AllSizes = new AllSizesCollection(this);
        }

        public static string SettingsPath { get => _settingsPath; set => _settingsPath = value; }

        internal static TimeSpan SettingsLockTimeout { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>
        /// Initializes the UI DispatcherQueue for cross-thread property change notifications.
        /// Must be called from the UI thread during app startup.
        /// </summary>
        public static void InitializeDispatcher()
        {
            _uiDispatcherQueue = DispatcherQueue.GetForCurrentThread();
        }

        private static void InitializeWatcher(Action reloadAction)
        {
            if (_isWatcherInitialized)
            {
                return;
            }

            _reloadAction = reloadAction;

            try
            {
                string settingsDirectory = _fileSystem.Path.GetDirectoryName(SettingsPath);
                string settingsFileName = _fileSystem.Path.GetFileName(SettingsPath);

                if (_fileSystem.Directory.Exists(settingsDirectory))
                {
                    _watcher = _fileSystem.FileSystemWatcher.New();
                    _watcher.Path = settingsDirectory;
                    _watcher.Filter = settingsFileName;
                    _watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.CreationTime;

                    _watcher.Changed += OnSettingsFileChanged;
                    _watcher.Created += OnSettingsFileChanged;

                    _watcher.EnableRaisingEvents = true;

                    _isWatcherInitialized = true;
                }
            }
            catch (Exception ex)
            {
                Logger.LogError(
                    "Failed to initialize settings file watcher.", ex);
            }
        }

        private static async void OnSettingsFileChanged(object sender, FileSystemEventArgs e)
        {
            try
            {
                await HandleSettingsFileChangedAsync();
            }
            catch (Exception ex)
            {
                // All expected exceptions are handled in the async method, e.g.
                // TaskCanceledException.
                Logger.LogError(
                    "Error reloading settings from watcher.", ex);
            }
        }

        private static async Task HandleSettingsFileChangedAsync()
        {
            CancellationToken token;

            // Cancel any pending reload request.
            lock (_debounceLock)
            {
                if (_debounceCts != null)
                {
                    _debounceCts.Cancel();
                    _debounceCts.Dispose();
                }

                // Create a new debounce token.
                _debounceCts = new();
                token = _debounceCts.Token;
            }

            try
            {
                await Task.Delay(WatcherDebounceDelayMs, token);

                if (!token.IsCancellationRequested)
                {
                    _reloadAction?.Invoke();
                }
            }
            catch (TaskCanceledException)
            {
                // Ignore cancellation. A new event superseded this one.
            }
        }

        private void ValidateSelectedSizeIndex()
        {
            var maxIndex = ImageResizer.App.AiAvailabilityState == AiAvailabilityState.NotSupported
                ? Sizes.Count
                : Sizes.Count + 1;

            if (_selectedSizeIndex > maxIndex)
            {
                _selectedSizeIndex = 0;
            }
        }

        [JsonIgnore]
        public IEnumerable<ResizeSize> AllSizes { get; set; }

        // Derived from FileName; ignored so serialization doesn't compute and cache it.
        // Older settings.json files may still contain it, and it's skipped on read.
        [JsonIgnore]
        public string FileNameFormat
            => _fileNameFormat
                ?? (_fileNameFormat = FileName
                    .Replace("{", "{{", StringComparison.OrdinalIgnoreCase)
                    .Replace("}", "}}", StringComparison.OrdinalIgnoreCase)
                    .Replace("%1", "{0}", StringComparison.OrdinalIgnoreCase)
                    .Replace("%2", "{1}", StringComparison.OrdinalIgnoreCase)
                    .Replace("%3", "{2}", StringComparison.OrdinalIgnoreCase)
                    .Replace("%4", "{3}", StringComparison.OrdinalIgnoreCase)
                    .Replace("%5", "{4}", StringComparison.OrdinalIgnoreCase)
                    .Replace("%6", "{5}", StringComparison.OrdinalIgnoreCase));

        [JsonIgnore]
        public ResizeSize SelectedSize
        {
            get
            {
                if (SelectedSizeIndex >= 0 && SelectedSizeIndex < Sizes.Count)
                {
                    return Sizes[SelectedSizeIndex];
                }
                else if (SelectedSizeIndex == Sizes.Count)
                {
                    return CustomSize;
                }
                else if (App.AiAvailabilityState != AiAvailabilityState.NotSupported &&
                    SelectedSizeIndex == Sizes.Count + 1)
                {
                    return AiSize;
                }
                else
                {
                    return CustomSize;
                }
            }

            set
            {
                var index = Sizes.IndexOf(value);
                if (index == -1)
                {
                    if (value is AiSize)
                    {
                        index = Sizes.Count + 1;
                    }
                    else
                    {
                        index = Sizes.Count;
                    }
                }

                SelectedSizeIndex = index;
            }
        }

        string IDataErrorInfo.Error => string.Empty;

        string IDataErrorInfo.this[string columnName]
        {
            get
            {
                if (columnName != nameof(JpegQualityLevel))
                {
                    return string.Empty;
                }

                if (JpegQualityLevel < 1 || JpegQualityLevel > 100)
                {
                    return string.Format(CultureInfo.CurrentCulture, ValueMustBeBetween, 1, 100);
                }

                return string.Empty;
            }
        }

        private class AllSizesCollection : IEnumerable<ResizeSize>, IList, INotifyCollectionChanged, INotifyPropertyChanged
        {
            private readonly object _syncRoot = new();
            private readonly Settings _settings;
            private ObservableCollection<ResizeSize> _sizes;
            private CustomSize _customSize;
            private AiSize _aiSize;

            public AllSizesCollection(Settings settings)
            {
                _settings = settings;
                _sizes = settings.Sizes;
                _customSize = settings.CustomSize;
                _aiSize = settings.AiSize;

                _sizes.CollectionChanged += HandleCollectionChanged;
                ((INotifyPropertyChanged)_sizes).PropertyChanged += HandlePropertyChanged;

                settings.PropertyChanged += (sender, e) =>
                {
                    if (e.PropertyName == nameof(Models.CustomSize))
                    {
                        _customSize = settings.CustomSize;
                        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
                    }
                    else if (e.PropertyName == nameof(Models.AiSize))
                    {
                        _aiSize = settings.AiSize;
                        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
                    }
                    else if (e.PropertyName == nameof(Sizes))
                    {
                        var oldSizes = _sizes;
                        oldSizes.CollectionChanged -= HandleCollectionChanged;
                        ((INotifyPropertyChanged)oldSizes).PropertyChanged -= HandlePropertyChanged;
                        _sizes = settings.Sizes;
                        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
                        _sizes.CollectionChanged += HandleCollectionChanged;
                        ((INotifyPropertyChanged)_sizes).PropertyChanged += HandlePropertyChanged;
                    }
                };
            }

            public event NotifyCollectionChangedEventHandler CollectionChanged;

            public event PropertyChangedEventHandler PropertyChanged;

            public bool IsReadOnly => true;

            public bool IsFixedSize => false;

            public bool IsSynchronized => false;

            public object SyncRoot => _syncRoot;

            public int Count
                => _sizes.Count + 1 + (ImageResizer.App.AiAvailabilityState != AiAvailabilityState.NotSupported ? 1 : 0);

            public ResizeSize this[int index]
            {
                get
                {
                    if (index >= 0 && index < _sizes.Count)
                    {
                        return _sizes[index];
                    }
                    else if (index == _sizes.Count)
                    {
                        return _customSize;
                    }
                    else if (ImageResizer.App.AiAvailabilityState != AiAvailabilityState.NotSupported && index == _sizes.Count + 1)
                    {
                        return _aiSize;
                    }
                    else
                    {
                        throw new ArgumentOutOfRangeException(nameof(index), index, $"Index {index} is out of range for AllSizesCollection.");
                    }
                }
            }

            object IList.this[int index]
            {
                get => this[index];
                set => throw new NotSupportedException();
            }

            public bool Contains(object value)
                => IndexOf(value) >= 0;

            public int IndexOf(object value)
            {
                for (int i = 0; i < Count; i++)
                {
                    if (Equals(this[i], value))
                    {
                        return i;
                    }
                }

                return -1;
            }

            public void CopyTo(Array array, int index)
            {
                ArgumentNullException.ThrowIfNull(array);
                if (array.Rank != 1)
                {
                    throw new ArgumentException("Only single-dimensional arrays are supported.", nameof(array));
                }

                ArgumentOutOfRangeException.ThrowIfNegative(index);
                if (array.Length - index < Count)
                {
                    throw new ArgumentException("Destination array is not long enough.", nameof(array));
                }

                for (int i = 0; i < Count; i++)
                {
                    array.SetValue(this[i], index + i);
                }
            }

            int IList.Add(object value)
                => throw new NotSupportedException();

            void IList.Clear()
                => throw new NotSupportedException();

            void IList.Insert(int index, object value)
                => throw new NotSupportedException();

            void IList.Remove(object value)
                => throw new NotSupportedException();

            void IList.RemoveAt(int index)
                => throw new NotSupportedException();

            public IEnumerator<ResizeSize> GetEnumerator()
                => new AllSizesEnumerator(this);

            private void HandleCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
                => OnCollectionChanged(e);

            private void HandlePropertyChanged(object sender, PropertyChangedEventArgs e)
                => PropertyChanged?.Invoke(this, e);

            private void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
                => CollectionChanged?.Invoke(this, e);

            IEnumerator IEnumerable.GetEnumerator()
                => GetEnumerator();

            private class AllSizesEnumerator : IEnumerator<ResizeSize>
            {
                private readonly AllSizesCollection _list;
                private int _index = -1;

                public AllSizesEnumerator(AllSizesCollection list)
                    => _list = list;

                public ResizeSize Current
                    => _list[_index];

                object IEnumerator.Current
                    => Current;

                public void Dispose()
                {
                }

                public bool MoveNext()
                    => ++_index < _list.Count;

                public void Reset()
                    => _index = -1;
            }
        }

        // Lazy<T> guarantees thread-safe single initialization without explicit locking.
        // Reload() is called before InitializeWatcher() so the settings directory is
        // created (if absent) before the watcher attempts to observe it.
        private static readonly Lazy<Settings> _defaultLazy = new(() =>
        {
            var s = new Settings();
            s.Reload();
            InitializeWatcher(s.Reload);
            return s;
        });

        [JsonIgnore]
        public static Settings Default => _defaultLazy.Value;

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_selectedSizeIndex")]
        public int SelectedSizeIndex
        {
            get => _selectedSizeIndex;
            set
            {
                if (_selectedSizeIndex == value)
                {
                    return;
                }

                _selectedSizeIndex = value;
                NotifyPropertyChanged();
                NotifyPropertyChanged(nameof(SelectedSize));
            }
        }

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_shrinkOnly")]
        public bool ShrinkOnly
        {
            get => _shrinkOnly;
            set
            {
                if (_shrinkOnly != value)
                {
                    _shrinkOnly = value;
                    MarkDialogOptionDirty(DialogOwnedOptions.ShrinkOnly);
                }

                NotifyPropertyChanged();
            }
        }

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_replace")]
        public bool Replace
        {
            get => _replace;
            set
            {
                if (_replace != value)
                {
                    _replace = value;
                    MarkDialogOptionDirty(DialogOwnedOptions.Replace);
                }

                NotifyPropertyChanged();
            }
        }

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_ignoreOrientation")]
        public bool IgnoreOrientation
        {
            get => _ignoreOrientation;
            set
            {
                if (_ignoreOrientation != value)
                {
                    _ignoreOrientation = value;
                    MarkDialogOptionDirty(DialogOwnedOptions.IgnoreOrientation);
                }

                NotifyPropertyChanged();
            }
        }

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_removeMetadata")]
        public bool RemoveMetadata
        {
            get => _removeMetadata;
            set
            {
                if (_removeMetadata != value)
                {
                    _removeMetadata = value;
                    MarkDialogOptionDirty(DialogOwnedOptions.RemoveMetadata);
                }

                NotifyPropertyChanged();
            }
        }

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_jpegQualityLevel")]
        public int JpegQualityLevel
        {
            get => _jpegQualityLevel;
            set
            {
                _jpegQualityLevel = value;
                NotifyPropertyChanged();
            }
        }

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_pngInterlaceOption")]
        public PngInterlaceOption PngInterlaceOption
        {
            get => _pngInterlaceOption;
            set
            {
                _pngInterlaceOption = value;
                NotifyPropertyChanged();
            }
        }

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_tiffCompressOption")]
        public TiffCompressOption TiffCompressOption
        {
            get => _tiffCompressOption;
            set
            {
                _tiffCompressOption = value;
                NotifyPropertyChanged();
            }
        }

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_fileName")]
        public string FileName
        {
            get => _fileName;
            set
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    throw new System.ArgumentNullException(nameof(FileName));
                }

                _fileName = value;
                _fileNameFormat = null;
                NotifyPropertyChanged();
            }
        }

        [JsonInclude]
        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_sizes")]
        public ObservableCollection<ResizeSize> Sizes { get; private set; }

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_keepDateModified")]
        public bool KeepDateModified
        {
            get => _keepDateModified;
            set
            {
                _keepDateModified = value;
                NotifyPropertyChanged();
            }
        }

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_fallbackEncoder")]
        public Guid FallbackEncoder
        {
            get => _fallbackEncoder;
            set
            {
                _fallbackEncoder = value;
                NotifyPropertyChanged();
            }
        }

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_customSize")]
        public CustomSize CustomSize
        {
            get => _customSize;
            set
            {
                if (!ReferenceEquals(_customSize, value))
                {
                    if (_customSize != null)
                    {
                        _customSize.PropertyChanged -= HandleCustomSizePropertyChanged;
                    }

                    _customSize = value;
                    if (_customSize != null)
                    {
                        _customSize.PropertyChanged += HandleCustomSizePropertyChanged;
                    }

                    MarkDialogOptionDirty(DialogOwnedOptions.CustomSize);
                }

                NotifyPropertyChanged();
            }
        }

        [JsonConverter(typeof(WrappedJsonValueConverter))]
        [JsonPropertyName("imageresizer_aiSize")]
        public AiSize AiSize
        {
            get => _aiSize;
            set
            {
                if (!ReferenceEquals(_aiSize, value))
                {
                    if (_aiSize != null)
                    {
                        _aiSize.PropertyChanged -= HandleAiSizePropertyChanged;
                    }

                    _aiSize = value;
                    if (_aiSize != null)
                    {
                        _aiSize.PropertyChanged += HandleAiSizePropertyChanged;
                    }

                    MarkDialogOptionDirty(DialogOwnedOptions.AiSize);
                }

                NotifyPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void NotifyPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private void MarkDialogOptionDirty(DialogOwnedOptions option)
        {
            if (!_isFirstLoad && !_isReloading)
            {
                _dirtyDialogOptions |= option;
            }
        }

        private void HandleCustomSizePropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            MarkDialogOptionDirty(DialogOwnedOptions.CustomSize);
        }

        private void HandleAiSizePropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            MarkDialogOptionDirty(DialogOwnedOptions.AiSize);
        }

        public void Save()
        {
            lock (_jsonSyncLock)
            {
                if (!SettingsFileMutex.TryExecuteLocked(SettingsPath, SaveCore, SettingsLockTimeout))
                {
                    Logger.LogError("Skipped saving Image Resizer settings because the shared settings lock could not be acquired.");
                }
            }
        }

        private static bool IsValidDiskSnapshot(Settings diskSettings)
            => diskSettings != null
                && diskSettings.Sizes != null
                && !diskSettings.Sizes.Any(size => size == null)
                && !string.IsNullOrWhiteSpace(diskSettings.FileName);

        /// <summary>
        /// Writes dialog-owned settings to disk while preserving Settings-UI-owned fields
        /// currently persisted in <see cref="SettingsPath"/>. Must be called under both
        /// <see cref="_jsonSyncLock"/> and <see cref="SettingsFileMutex"/>.
        /// </summary>
        private void SaveCore()
        {
            Settings settingsToWrite = this;

            if (_fileSystem.File.Exists(SettingsPath))
            {
                try
                {
                    string existingJson = _fileSystem.File.ReadAllText(SettingsPath);
                    var diskSettings = JsonSerializer.Deserialize<SettingsWrapper>(existingJson, _jsonSerializerOptions)?.Properties;
                    if (IsValidDiskSnapshot(diskSettings))
                    {
                        if (diskSettings.Sizes.Count > 0)
                        {
                            IdRecoveryHelper.RecoverInvalidIds(diskSettings.Sizes);
                        }

                        bool isCustomSize = SelectedSize is CustomSize;
                        bool isAiSize = SelectedSize is AiSize;
                        int? selectedId = SelectedSize is IHasId userSize ? userSize.Id : null;

                        diskSettings._shrinkOnly = _shrinkOnly;
                        diskSettings._replace = _replace;
                        diskSettings._ignoreOrientation = _ignoreOrientation;
                        diskSettings._removeMetadata = _removeMetadata;
                        diskSettings._customSize = _customSize;
                        diskSettings._aiSize = _aiSize;
                        diskSettings._selectedSizeIndex = ResolveSelectedSizeIndex(
                            isCustomSize,
                            isAiSize,
                            selectedId,
                            diskSettings.Sizes);

                        settingsToWrite = diskSettings;
                    }
                    else
                    {
                        Logger.LogWarning("Existing settings snapshot on disk is incomplete or invalid; writing current dialog settings instead.");
                    }
                }
                catch (Exception ex) when (ex is JsonException or ArgumentException)
                {
                    Logger.LogError($"Failed to parse existing settings JSON before saving, writing current settings: {ex.Message}");
                }
            }

            string jsonData = JsonSerializer.Serialize(new SettingsWrapper() { Properties = settingsToWrite }, _jsonSerializerOptions);

            IFileInfo file = _fileSystem.FileInfo.New(SettingsPath);
            file.Directory.Create();

            _fileSystem.File.WriteAllText(SettingsPath, jsonData);
            _dirtyDialogOptions = DialogOwnedOptions.None;
        }

        public void Reload()
        {
            string oldSettingsDir = _fileSystem.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys", "ImageResizer");
            string settingsDir = _fileSystem.Path.GetDirectoryName(SettingsPath);

            if (_fileSystem.Directory.Exists(oldSettingsDir) && !_fileSystem.Directory.Exists(settingsDir))
            {
                _fileSystem.Directory.Move(oldSettingsDir, settingsDir);
            }

            // Read and deserialize under lock; ReloadCore runs outside the lock
            // because jsonSettings is an in-memory snapshot with no file I/O.
            Settings jsonSettings;
            bool lockAcquired;
            lock (_jsonSyncLock)
            {
                lockAcquired = SettingsFileMutex.TryExecuteLocked(
                    SettingsPath,
                    () =>
                    {
                        if (!_fileSystem.File.Exists(SettingsPath))
                        {
                            SaveCore();
                            _isFirstLoad = false;
                            return null;
                        }

                        string jsonData = _fileSystem.File.ReadAllText(SettingsPath);
                        try
                        {
                            return JsonSerializer.Deserialize<SettingsWrapper>(jsonData, _jsonSerializerOptions)?.Properties ?? new Settings();
                        }
                        catch (Exception ex) when (ex is JsonException or ArgumentException)
                        {
                            Logger.LogError($"Failed to parse settings JSON, using defaults: {ex.Message}");
                            return new Settings();
                        }
                    },
                    out jsonSettings,
                    SettingsLockTimeout);
            }

            if (!lockAcquired)
            {
                Logger.LogWarning("Skipped reloading Image Resizer settings because the shared settings lock could not be acquired.");
                return;
            }

            if (jsonSettings == null)
            {
                return;
            }

            // Apply deserialized snapshot to live properties on the UI thread.
            if (_uiDispatcherQueue != null)
            {
                if (_uiDispatcherQueue.HasThreadAccess)
                {
                    ReloadCore(jsonSettings);
                }
                else
                {
                    if (!_uiDispatcherQueue.TryEnqueue(() => ReloadCore(jsonSettings)))
                    {
                        Logger.LogWarning("Settings reload skipped: dispatcher queue is unavailable.");
                    }
                }
            }
            else
            {
                // No UI context (unit tests or CLI mode) — call directly.
                ReloadCore(jsonSettings);
            }
        }

        private void ReloadCore(Settings jsonSettings)
        {
            if (jsonSettings == null)
            {
                return;
            }

            bool isFirstLoad = _isFirstLoad;
            _isReloading = true;
            try
            {
                if (isFirstLoad || !_dirtyDialogOptions.HasFlag(DialogOwnedOptions.ShrinkOnly))
                {
                    ShrinkOnly = jsonSettings.ShrinkOnly;
                }

                if (isFirstLoad || !_dirtyDialogOptions.HasFlag(DialogOwnedOptions.Replace))
                {
                    Replace = jsonSettings.Replace;
                }

                if (isFirstLoad || !_dirtyDialogOptions.HasFlag(DialogOwnedOptions.IgnoreOrientation))
                {
                    IgnoreOrientation = jsonSettings.IgnoreOrientation;
                }

                if (isFirstLoad || !_dirtyDialogOptions.HasFlag(DialogOwnedOptions.RemoveMetadata))
                {
                    RemoveMetadata = jsonSettings.RemoveMetadata;
                }

                JpegQualityLevel = jsonSettings.JpegQualityLevel;
                PngInterlaceOption = jsonSettings.PngInterlaceOption;
                TiffCompressOption = jsonSettings.TiffCompressOption;
                if (!string.IsNullOrWhiteSpace(jsonSettings.FileName))
                {
                    FileName = jsonSettings.FileName;
                }

                KeepDateModified = jsonSettings.KeepDateModified;
                FallbackEncoder = jsonSettings.FallbackEncoder;

                // Keep the existing valid preset list if the on-disk snapshot had a null list.
                var reloadedSizes = jsonSettings.Sizes?.Where(size => size != null).ToList();
                var effectiveSizes = reloadedSizes ?? Sizes.ToList();

                // Recover invalid IDs before any ID-based matching step. This handles corrupted or
                // user-edited settings files.
                if (effectiveSizes.Count > 0)
                {
                    IdRecoveryHelper.RecoverInvalidIds(effectiveSizes);
                }

                // Remember previous selection to try to preserve it.
                bool wasCustomSize = SelectedSize is CustomSize;
                bool wasAiSize = SelectedSize is AiSize;
                int? selectedId = SelectedSize is IHasId userSize ? userSize.Id : null;

                // Replace Custom/AI instances from disk unless the user has unsaved edits in this dialog.
                if (isFirstLoad || !_dirtyDialogOptions.HasFlag(DialogOwnedOptions.CustomSize))
                {
                    CustomSize = jsonSettings.CustomSize ?? new CustomSize(ResizeFit.Fit, 1024, 640, ResizeUnit.Pixel);
                }

                if (isFirstLoad || !_dirtyDialogOptions.HasFlag(DialogOwnedOptions.AiSize))
                {
                    AiSize = jsonSettings.AiSize ?? new AiSize(2);
                }

                // Default to the index from the settings file on first load.
                int targetIndex = jsonSettings.SelectedSizeIndex;

                if (isFirstLoad)
                {
                    _isFirstLoad = false;
                    _dirtyDialogOptions = DialogOwnedOptions.None;
                }
                else
                {
                    targetIndex = ResolveSelectedSizeIndex(wasCustomSize, wasAiSize, selectedId, effectiveSizes);
                }

                // Validate index. Ensures that if AI is not supported, we don't select an out-of-
                // range index. Also handles the file value being corrupt or out of range.
                int maxIndex = App.AiAvailabilityState == AiAvailabilityState.NotSupported
                    ? effectiveSizes.Count // CustomSize only
                    : effectiveSizes.Count + 1; // CustomSize + AiSize

                if (targetIndex > maxIndex || targetIndex < 0)
                {
                    targetIndex = effectiveSizes.Count; // Fall back to CustomSize
                }

                if (reloadedSizes != null)
                {
                    Sizes.Clear();
                    if (reloadedSizes.Count > 0)
                    {
                        Sizes.AddRange(reloadedSizes);
                    }
                }

                _selectedSizeIndex = targetIndex;
                NotifyPropertyChanged(nameof(SelectedSizeIndex));
                NotifyPropertyChanged(nameof(SelectedSize));
            }
            finally
            {
                _isReloading = false;
            }
        }

        private static int ResolveSelectedSizeIndex(
            bool wasCustomSize,
            bool wasAiSize,
            int? selectedId,
            IList<ResizeSize> sizes)
        {
            int targetIndex;
            if (wasCustomSize)
            {
                targetIndex = sizes.Count;
            }
            else if (wasAiSize)
            {
                targetIndex = sizes.Count + 1;
            }
            else if (selectedId is not null)
            {
                // Match by Id for user-defined size presets, defaulting to CustomSize if not found.
                targetIndex = sizes.Count;

                for (int i = 0; i < sizes.Count; i++)
                {
                    if (sizes[i].Id == selectedId)
                    {
                        targetIndex = i;
                        break;
                    }
                }
            }
            else
            {
                targetIndex = sizes.Count;
            }

            int maxIndex = App.AiAvailabilityState == AiAvailabilityState.NotSupported
                ? sizes.Count
                : sizes.Count + 1;

            return targetIndex > maxIndex || targetIndex < 0
                ? sizes.Count
                : targetIndex;
        }
    }
}
