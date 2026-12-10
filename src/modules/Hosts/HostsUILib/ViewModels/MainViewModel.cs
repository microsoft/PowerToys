// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.WinUI;
using CommunityToolkit.WinUI.Collections;
using HostsUILib.Exceptions;
using HostsUILib.Helpers;
using HostsUILib.Models;
using HostsUILib.Settings;
using Microsoft.UI.Dispatching;

using static HostsUILib.Settings.IUserSettings;

namespace HostsUILib.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        private readonly IHostsService _hostsService;
        private readonly IUserSettings _userSettings;
        private readonly IDuplicateService _duplicateService;
        private readonly DispatcherQueue _dispatcherQueue;

        private bool _readingHosts;
        private bool _suppressSave;

        [ObservableProperty]
        private Entry _selected;

        [ObservableProperty]
        private bool _error;

        [ObservableProperty]
        private string _errorMessage;

        [ObservableProperty]
        private bool _isReadOnly;

        [ObservableProperty]
        private bool _fileChanged;

        [ObservableProperty]
        private string _addressFilter;

        [ObservableProperty]
        private string _hostsFilter;

        [ObservableProperty]
        private string _commentFilter;

        [ObservableProperty]
        private string _additionalLines;

        [ObservableProperty]
        private bool _isLoading;

        [ObservableProperty]
        private bool _filtered;

        [ObservableProperty]
        private bool _showOnlyDuplicates;

        [ObservableProperty]
        private bool _showSplittedEntriesTooltip;

        partial void OnShowOnlyDuplicatesChanged(bool value)
        {
            ApplyFilters();
        }

        /// <summary>
        /// Shows only active entries when <see langword="true"/>, only inactive entries when
        /// <see langword="false"/>, and all entries when <see langword="null"/> (the default).
        /// </summary>
        [ObservableProperty]
        private bool? _activeFilter;

        partial void OnActiveFilterChanged(bool? value)
        {
            ApplyFilters();
        }

        private ObservableCollection<Entry> _entries;

        public AdvancedCollectionView Entries { get; private set; }

        public int NextId => _entries?.Count > 0 ? _entries.Max(e => e.Id) + 1 : 0;

        public IUserSettings UserSettings => _userSettings;

        public static MainViewModel Instance { get; set; }

        private readonly OpenSettingsFunction _openSettingsFunction;
        private readonly QuitFunction _quitFunction;
        private readonly IElevationHelper _elevationHelper;

        /// <summary>
        /// Gets a value indicating whether Group Policy disables the Hosts File Editor.
        /// When true, the hosts file is neither read nor written.
        /// </summary>
        public bool IsDisabledByPolicy { get; }

        public bool IsElevated => _elevationHelper.IsElevated;

        public bool CanOpenSettings => _openSettingsFunction != null;

        public bool CanQuit => _quitFunction != null;

        public bool ShowElevationPrompt => !IsDisabledByPolicy && !IsElevated && _elevationHelper.CanRequestElevation;

        /// <param name="hostService">Reads and writes the hosts file.</param>
        /// <param name="userSettings">Editor settings supplied by the host.</param>
        /// <param name="duplicateService">Detects duplicate entries.</param>
        /// <param name="logger">Optional. Logging is disabled when null.</param>
        /// <param name="openSettingsFunction">Optional. The settings button is hidden when null.</param>
        /// <param name="elevationHelper">Optional. Defaults to checking the current process token.</param>
        /// <param name="quitFunction">Optional. The startup warning has no quit button when null.</param>
        public MainViewModel(
            IHostsService hostService,
            IUserSettings userSettings,
            IDuplicateService duplicateService,
            ILogger logger = null,
            OpenSettingsFunction openSettingsFunction = null,
            IElevationHelper elevationHelper = null,
            QuitFunction quitFunction = null)
            : this(hostService, userSettings, duplicateService, logger, openSettingsFunction, elevationHelper, quitFunction, GroupPolicy.IsHostsFileEditorDisabled, DispatcherQueue.GetForCurrentThread())
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="MainViewModel"/> class for a host that applies its own
        /// policy check and supplies the UI thread's dispatcher.
        /// </summary>
        /// <param name="isDisabledByPolicy">Called once; when it returns <see langword="true"/> the hosts file is neither read nor written.</param>
        /// <param name="dispatcherQueue">The dispatcher of the thread that owns the page.</param>
        /// <inheritdoc cref="MainViewModel(IHostsService, IUserSettings, IDuplicateService, ILogger, OpenSettingsFunction, IElevationHelper, QuitFunction)" path="/param"/>
        public MainViewModel(
            IHostsService hostService,
            IUserSettings userSettings,
            IDuplicateService duplicateService,
            ILogger logger,
            OpenSettingsFunction openSettingsFunction,
            IElevationHelper elevationHelper,
            QuitFunction quitFunction,
            Func<bool> isDisabledByPolicy,
            DispatcherQueue dispatcherQueue)
        {
            _dispatcherQueue = dispatcherQueue;
            _hostsService = hostService;
            _userSettings = userSettings;
            _duplicateService = duplicateService;
            _elevationHelper = elevationHelper ?? new ElevationHelper();
            _openSettingsFunction = openSettingsFunction;
            _quitFunction = quitFunction;

            LoggerInstance.Logger = logger;

            IsDisabledByPolicy = isDisabledByPolicy();
            if (IsDisabledByPolicy)
            {
                LoggerInstance.Logger.LogWarning("Tried to start with a GPO policy setting the utility to always be disabled. Please contact your systems administrator.");
                return;
            }

            _hostsService.FileChanged += (s, e) => _dispatcherQueue.TryEnqueue(() => FileChanged = true);
            _userSettings.LoopbackDuplicatesChanged += (s, e) => ReadHosts();
        }

        public void Add(Entry entry)
        {
            entry.PropertyChanged += Entry_PropertyChanged;
            _entries.Add(entry);
            _duplicateService.CheckDuplicates(entry.Address, entry.SplittedHosts);
        }

        public void Update(int index, Entry entry)
        {
            var existingEntry = Entries[index] as Entry;
            var oldAddress = existingEntry.Address;
            var oldHosts = existingEntry.SplittedHosts;

            existingEntry.Address = entry.Address;
            existingEntry.Comment = entry.Comment;
            existingEntry.Hosts = entry.Hosts;
            existingEntry.Active = entry.Active;

            _duplicateService.CheckDuplicates(oldAddress, oldHosts);
            _duplicateService.CheckDuplicates(entry.Address, entry.SplittedHosts);
        }

        public void DeleteSelected()
        {
            var address = Selected.Address;
            var hosts = Selected.SplittedHosts;
            _entries.Remove(Selected);
            _duplicateService.CheckDuplicates(address, hosts);
        }

        public void UpdateAdditionalLines(string lines)
        {
            AdditionalLines = lines;
            _ = Task.Run(SaveAsync);
        }

        public void Move(int oldIndex, int newIndex)
        {
            if (Filtered)
            {
                return;
            }

            // Swap the IDs
            var entry1 = _entries[oldIndex];
            var entry2 = _entries[newIndex];
            (entry2.Id, entry1.Id) = (entry1.Id, entry2.Id);

            // Move entries in the UI
            _entries.Move(oldIndex, newIndex);
        }

        [RelayCommand]
        public void DeleteEntry(Entry entry)
        {
            if (entry is not null)
            {
                var address = entry.Address;
                var hosts = entry.SplittedHosts;
                _entries.Remove(entry);
                _duplicateService.CheckDuplicates(address, hosts);
            }
        }

        [RelayCommand]
        public void ReadHosts()
        {
            if (_readingHosts || IsDisabledByPolicy)
            {
                return;
            }

            _readingHosts = true;

            _dispatcherQueue.TryEnqueue(() =>
            {
                FileChanged = false;

                // Only the first read hides the list; a reload updates the visible rows in place.
                IsLoading = _entries == null;
            });

            Task.Run(async () =>
            {
                try
                {
                    var data = await _hostsService.ReadAsync();
                    await _dispatcherQueue.EnqueueAsync(() => LoadEntries(data));
                    _duplicateService.Initialize(_entries);
                }
                catch (Exception ex)
                {
                    LoggerInstance.Logger.LogError("Failed to read the hosts file", ex);
                    await _dispatcherQueue.EnqueueAsync(() => IsLoading = false);
                }
                finally
                {
                    _readingHosts = false;
                }
            });
        }

        /// <summary>
        /// Shows the entries read from the hosts file. The first call creates the collection; later
        /// calls update the existing <see cref="Entry"/> objects in place, so the list keeps its rows,
        /// selection and scroll position. Must run on the UI thread.
        /// </summary>
        internal void LoadEntries(HostsData data)
        {
            ShowSplittedEntriesTooltip = data.SplittedEntries;
            AdditionalLines = data.AdditionalLines;

            if (_entries == null)
            {
                _entries = new ObservableCollection<Entry>(data.Entries);

                foreach (var e in _entries)
                {
                    e.PropertyChanged += Entry_PropertyChanged;
                }

                _entries.CollectionChanged += Entries_CollectionChanged;
                Entries = CreateEntriesView(_entries);
                ApplyFilters();
                OnPropertyChanged(nameof(Entries));
            }
            else
            {
                MergeEntries(data.Entries);
            }

            IsLoading = false;
        }

        private void MergeEntries(IReadOnlyList<Entry> entries)
        {
            // The values come from the hosts file, so updating the rows must not write the file back.
            _suppressSave = true;

            try
            {
                UpdateInPlace(_entries, entries, Entry_PropertyChanged);
            }
            finally
            {
                _suppressSave = false;
            }

            if (Filtered)
            {
                Entries.RefreshFilter();
            }
        }

        /// <summary>
        /// Makes <paramref name="target"/> match <paramref name="source"/>, reusing the existing entries
        /// by position so their list rows are kept.
        /// </summary>
        internal static void UpdateInPlace(ObservableCollection<Entry> target, IReadOnlyList<Entry> source, PropertyChangedEventHandler entryChanged)
        {
            var common = Math.Min(target.Count, source.Count);

            for (var i = 0; i < common; i++)
            {
                target[i].UpdateFrom(source[i]);
            }

            while (target.Count > source.Count)
            {
                target[target.Count - 1].PropertyChanged -= entryChanged;
                target.RemoveAt(target.Count - 1);
            }

            for (var i = common; i < source.Count; i++)
            {
                source[i].PropertyChanged += entryChanged;
                target.Add(source[i]);
            }
        }

        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Sorting uses a comparer instead of a property name, so AdvancedCollectionView does not use reflection.")]
        private static AdvancedCollectionView CreateEntriesView(ObservableCollection<Entry> entries)
        {
            var view = new AdvancedCollectionView(entries, true);
            view.SortDescriptions.Add(new SortDescription(SortDirection.Ascending, Comparer<Entry>.Create((x, y) => x.Id.CompareTo(y.Id))));
            return view;
        }

        [RelayCommand]
        public void ApplyFilters()
        {
            var filter = CreateFilter();
            Filtered = filter != null;

            if (Entries == null)
            {
                return;
            }

            Entries.Filter = filter;
            Entries.RefreshFilter();
        }

        /// <summary>
        /// Gets the predicate for the current filters, or <see langword="null"/> when no filter is set.
        /// </summary>
        internal Predicate<object> CreateFilter()
        {
            var expressions = new List<Expression<Func<object, bool>>>(4);

            if (!string.IsNullOrWhiteSpace(AddressFilter))
            {
                expressions.Add(e => ((Entry)e).Address.Contains(AddressFilter, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(HostsFilter))
            {
                expressions.Add(e => ((Entry)e).Hosts.Contains(HostsFilter, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(CommentFilter))
            {
                expressions.Add(e => ((Entry)e).Comment.Contains(CommentFilter, StringComparison.OrdinalIgnoreCase));
            }

            if (ShowOnlyDuplicates)
            {
                expressions.Add(e => ((Entry)e).Duplicate);
            }

            if (ActiveFilter is bool active)
            {
                expressions.Add(e => ((Entry)e).Active == active);
            }

            Expression<Func<object, bool>> filterExpression = null;

            foreach (var e in expressions)
            {
                filterExpression = filterExpression == null ? e : filterExpression.And(e);
            }

            return filterExpression == null ? null : filterExpression.Compile().Invoke;
        }

        [RelayCommand]
        public void ClearFilters()
        {
            AddressFilter = null;
            HostsFilter = null;
            CommentFilter = null;
            ShowOnlyDuplicates = false;
            ActiveFilter = null;
            ApplyFilters();
        }

        public async Task PingSelectedAsync()
        {
            var selected = Selected;
            selected.Ping = null;
            selected.Pinging = true;
            selected.Ping = await _hostsService.PingAsync(Selected.Address);
            selected.Pinging = false;
        }

        [RelayCommand]
        public void OpenSettings()
        {
            _openSettingsFunction?.Invoke();
        }

        [RelayCommand]
        public void RequestElevation()
        {
            _elevationHelper.RequestElevation();
        }

        public void Quit()
        {
            _quitFunction?.Invoke();
        }

        [RelayCommand]
        public void OpenHostsFile()
        {
            _hostsService.OpenHostsFile();
        }

        [RelayCommand]
        public void OverwriteHosts()
        {
            _hostsService.RemoveReadOnlyAttribute();
            _ = Task.Run(SaveAsync);
        }

        private void Entry_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (_suppressSave)
            {
                return;
            }

            if (Filtered && (e.PropertyName == nameof(Entry.Hosts)
                || e.PropertyName == nameof(Entry.Address)
                || e.PropertyName == nameof(Entry.Comment)
                || e.PropertyName == nameof(Entry.Active)
                || e.PropertyName == nameof(Entry.Duplicate)))
            {
                Entries.RefreshFilter();
            }

            // Ping and duplicate should not trigger a file save
            if (e.PropertyName == nameof(Entry.Ping)
                || e.PropertyName == nameof(Entry.Pinging)
                || e.PropertyName == nameof(Entry.Duplicate))
            {
                return;
            }

            _ = Task.Run(SaveAsync);
        }

        private void Entries_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (_suppressSave)
            {
                return;
            }

            _ = Task.Run(SaveAsync);
        }

        private async Task SaveAsync()
        {
            if (IsDisabledByPolicy)
            {
                return;
            }

            bool error = true;
            string errorMessage = string.Empty;
            bool isReadOnly = false;

            try
            {
                await _hostsService.WriteAsync(AdditionalLines, _entries);
                error = false;
            }
            catch (NotRunningElevatedException)
            {
                var resourceLoader = ResourceLoaderInstance.ResourceLoader;
                errorMessage = resourceLoader.GetString("FileSaveError_NotElevated");
            }
            catch (ReadOnlyHostsException)
            {
                isReadOnly = true;
                var resourceLoader = ResourceLoaderInstance.ResourceLoader;
                errorMessage = resourceLoader.GetString("FileSaveError_ReadOnly");
            }
            catch (IOException ex) when ((ex.HResult & 0x0000FFFF) == 32)
            {
                // There are some edge cases where a big hosts file is being locked by svchost.exe https://github.com/microsoft/PowerToys/issues/28066
                var resourceLoader = ResourceLoaderInstance.ResourceLoader;
                errorMessage = resourceLoader.GetString("FileSaveError_FileInUse");
            }
            catch (Exception ex)
            {
                LoggerInstance.Logger.LogError("Failed to save hosts file", ex);
                var resourceLoader = ResourceLoaderInstance.ResourceLoader;
                errorMessage = resourceLoader.GetString("FileSaveError_Generic");
            }

            await _dispatcherQueue.EnqueueAsync(() =>
            {
                Error = error;
                ErrorMessage = errorMessage;
                IsReadOnly = isReadOnly;
            });
        }
    }
}
