// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

using Mages.Core.Runtime.Converters;
using ManagedCommon.Threading;
using Microsoft.PowerLauncher.Telemetry;
using Microsoft.PowerToys.Telemetry;
using PowerLauncher.Helper;
using PowerLauncher.Plugin;
using PowerLauncher.Storage;
using PowerToys.Interop;
using Wox.Infrastructure;
using Wox.Infrastructure.Hotkey;
using Wox.Infrastructure.Storage;
using Wox.Infrastructure.UserSettings;
using Wox.Plugin;
using Wox.Plugin.Logger;

namespace PowerLauncher.ViewModel
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1309:Use ordinal string comparison", Justification = "Using CurrentCultureIgnoreCase for user facing strings. Each usage is attributed with a comment.")]
    public class MainViewModel : BaseModel, IMainViewModel, ISavable, IDisposable
    {
        private string _currentQuery;
        private static string _emptyQuery = string.Empty;

        private static bool _disposed;

        private readonly WoxJsonStorage<QueryHistory> _historyItemsStorage;
        private readonly WoxJsonStorage<UserSelectedRecord> _userSelectedRecordStorage;
        private readonly PowerToysRunSettings _settings;
        private readonly QueryHistory _history;
        private readonly UserSelectedRecord _userSelectedRecord;
        private static readonly Lock _addResultsLock = new Lock();
        private readonly System.Diagnostics.Stopwatch _hotkeyTimer = new System.Diagnostics.Stopwatch();

        // Bounds each non-cancelable plugin to one call without allowing a hung plugin to block the others.
        private readonly PluginQueryExecutionGate _pluginQueryExecutionGate = new();
        private static readonly TimeSpan QueryShutdownTimeout = TimeSpan.FromSeconds(2);
        private static readonly CompositeFormat RegisterHotkeyFailed = System.Text.CompositeFormat.Parse(Properties.Resources.registerHotkeyFailed);

        private string _queryTextBeforeLeaveResults;

        private QuerySession _currentQuerySession;

        // Snapshot used by synchronous history updates that can run without an active query session.
        private CancellationToken _updateToken;

        private long _queryGeneration;
        private IReadOnlyDictionary<PluginPair, Query> _currentPluginQueries = new Dictionary<PluginPair, Query>();
        private const int QueryDebounceDelayMilliseconds = 20;
        private CancellationToken _nativeWaiterCancelToken;
        private bool _saved;
        private ushort _hotkeyHandle;

        private const int _globalHotKeyId = 0x0001;
        private IntPtr _globalHotKeyHwnd;
        private uint _globalHotKeyVK;
        private uint _globalHotKeyFSModifiers;
        private bool _usingGlobalHotKey;

        internal HotkeyManager HotkeyManager { get; private set; }

        public MainViewModel(PowerToysRunSettings settings, CancellationToken nativeThreadCancelToken)
        {
            _saved = false;
            _queryTextBeforeLeaveResults = string.Empty;
            _currentQuery = _emptyQuery;
            _disposed = false;

            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _nativeWaiterCancelToken = nativeThreadCancelToken;
            _historyItemsStorage = new WoxJsonStorage<QueryHistory>();
            _userSelectedRecordStorage = new WoxJsonStorage<UserSelectedRecord>();
            _history = _historyItemsStorage.Load();
            _userSelectedRecord = _userSelectedRecordStorage.Load();

            ContextMenu = new ResultsViewModel(_settings, this);
            Results = new ResultsViewModel(_settings, this);
            History = new ResultsViewModel(_settings, this);
            _selectedResults = Results;
            InitializeKeyCommands();
            RegisterResultsUpdatedEvent();
        }

        public void RemoveUserSelectedRecord(Result result)
        {
            _userSelectedRecord.Remove(result);
        }

        public void RegisterHotkey(IntPtr hwnd)
        {
            Log.Info("RegisterHotkey()", GetType());

            var dispatcher = Application.Current.Dispatcher;

            // Allow OOBE to call PowerToys Run.
            NativeEventWaiter.WaitForEventLoop(Constants.PowerLauncherSharedEvent(), OnHotkey, action => dispatcher.BeginInvoke(action), _nativeWaiterCancelToken);

            if (_settings.StartedFromPowerToysRunner)
            {
                // Allow runner to call PowerToys Run from the centralized keyboard hook.
                NativeEventWaiter.WaitForEventLoop(Constants.PowerLauncherCentralizedHookSharedEvent(), OnCentralizedKeyboardHookHotKey, action => dispatcher.BeginInvoke(action), _nativeWaiterCancelToken);
            }

            _settings.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(PowerToysRunSettings.Hotkey) || e.PropertyName == nameof(PowerToysRunSettings.UseCentralizedKeyboardHook))
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        if (!string.IsNullOrEmpty(_settings.PreviousHotkey))
                        {
                            if (_usingGlobalHotKey)
                            {
                                NativeMethods.UnregisterHotKey(_globalHotKeyHwnd, _globalHotKeyId);
                                _usingGlobalHotKey = false;
                                Log.Info("Unregistering previous global hotkey", GetType());
                            }

                            if (_hotkeyHandle != 0)
                            {
                                HotkeyManager?.UnregisterHotkey(_hotkeyHandle);
                                _hotkeyHandle = 0;
                                Log.Info("Unregistering previous low level key handler", GetType());
                            }
                        }

                        if (!string.IsNullOrEmpty(_settings.Hotkey))
                        {
                            SetHotkey(hwnd, _settings.Hotkey, OnHotkey);
                        }
                    });
                }
                else if (e.PropertyName == nameof(PowerToysRunSettings.ShowPluginsOverview))
                {
                    RefreshPluginsOverview();
                }
            };

            SetHotkey(hwnd, _settings.Hotkey, OnHotkey);

            // TODO: Custom plugin hotkeys.
            // SetCustomPluginHotkey();
        }

        public void RegisterSettingsChangeListener(System.ComponentModel.PropertyChangedEventHandler handler)
        {
            _settings.PropertyChanged += handler;
        }

        private void RegisterResultsUpdatedEvent()
        {
            foreach (var pair in PluginManager.GetPluginsForInterface<IResultUpdated>())
            {
                var plugin = (IResultUpdated)pair.Plugin;
                plugin.ResultsUpdated += (s, e) =>
                {
                    QuerySession querySession;
                    lock (_addResultsLock)
                    {
                        querySession = _currentQuerySession;
                        if (querySession == null ||
                            !_currentPluginQueries.TryGetValue(pair, out var currentQuery) ||
                            !IsCurrentQuery(currentQuery, e.Query))
                        {
                            return;
                        }
                    }

                    var updateToken = querySession.Token;
                    Task.Run(
                        () =>
                        {
                            updateToken.ThrowIfCancellationRequested();
                            lock (_addResultsLock)
                            {
                                if (!ReferenceEquals(querySession, _currentQuerySession) ||
                                    !_currentPluginQueries.TryGetValue(pair, out var currentQuery) ||
                                    !IsCurrentQuery(currentQuery, e.Query))
                                {
                                    return;
                                }

                                PluginManager.UpdatePluginMetadata(e.Results, pair.Metadata, e.Query);
                                UpdateResultView(e.Results, e.Query.RawQuery, updateToken);
                            }
                        },
                        updateToken);
                };
            }
        }

        internal static bool AreEquivalentQueries(Query firstQuery, Query secondQuery)
        {
            return firstQuery != null &&
                   secondQuery != null &&
                   string.Equals(firstQuery.ActionKeyword, secondQuery.ActionKeyword, StringComparison.Ordinal) &&
                   string.Equals(firstQuery.Search, secondQuery.Search, StringComparison.Ordinal) &&
                   string.Equals(firstQuery.RawQuery, secondQuery.RawQuery, StringComparison.Ordinal);
        }

        internal static bool IsCurrentQuery(Query currentQuery, Query eventQuery)
        {
            if (currentQuery == null || eventQuery == null)
            {
                return false;
            }

            // Legacy binary IResultUpdated plugins report generation 0 and may reconstruct
            // their query without preserving ActionKeyword or Search.
            if (eventQuery.QueryGeneration == 0)
            {
                return string.Equals(currentQuery.RawQuery, eventQuery.RawQuery, StringComparison.CurrentCultureIgnoreCase);
            }

            return currentQuery.QueryGeneration == eventQuery.QueryGeneration &&
                   AreEquivalentQueries(currentQuery, eventQuery);
        }

        internal static async Task RunQueryPhasesAsync<TItem, TResult>(
            IReadOnlyCollection<TItem> queryItems,
            Func<TItem, Task<TResult>> runNonDelayedQuery,
            Func<IReadOnlyList<TResult>, bool> completeNonDelayedPhase,
            Func<TItem, Task> runDelayedQuery)
        {
            var nonDelayedTasks = queryItems.Select(
                queryItem => Task.Run(
                    () => runNonDelayedQuery(queryItem),
                    CancellationToken.None)).ToArray();
            var nonDelayedResults = await Task.WhenAll(nonDelayedTasks).ConfigureAwait(false);

            if (!completeNonDelayedPhase(nonDelayedResults))
            {
                return;
            }

            var delayedTasks = queryItems.Select(
                queryItem => Task.Run(
                    () => runDelayedQuery(queryItem),
                    CancellationToken.None)).ToArray();
            await Task.WhenAll(delayedTasks).ConfigureAwait(false);
        }

        private void OpenResultsEvent(object index, bool isMouseClick)
        {
            var results = SelectedResults;

            if (index != null)
            {
                // Using InvariantCulture since this is internal
                results.SelectedIndex = int.Parse(index.ToString(), CultureInfo.InvariantCulture);
            }

            if (results.SelectedItem != null)
            {
                bool executeResultRequired = false;

                if (isMouseClick)
                {
                    executeResultRequired = true;
                }
                else
                {
                    // If there is a context button selected fire the action for that button instead, and the main command will not be executed
                    executeResultRequired = !results.SelectedItem.ExecuteSelectedContextButton();
                }

                if (executeResultRequired)
                {
                    var result = results.SelectedItem.Result;

                    // SelectedItem returns null if selection is empty.
                    if (result != null && result.Action != null)
                    {
                        bool hideWindow = true;

                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            hideWindow = result.Action(new ActionContext
                            {
                                SpecialKeyState = KeyboardHelper.CheckModifiers(),
                            });
                        });

                        if (hideWindow)
                        {
                            Hide();
                        }

                        if (SelectedIsFromQueryResults())
                        {
                            _userSelectedRecord.Add(result);
                            _history.Add(result.OriginQuery.RawQuery);
                        }
                        else
                        {
                            SelectedResults = Results;
                        }
                    }
                }
            }
        }

        private void InitializeKeyCommands()
        {
            IgnoreCommand = new RelayCommand(_ => { });

            EscCommand = new RelayCommand(_ =>
            {
                if (!SelectedIsFromQueryResults())
                {
                    SelectedResults = Results;
                }
                else
                {
                    Hide();
                }
            });

            SelectNextItemCommand = new RelayCommand(_ =>
            {
                SelectedResults.SelectNextResult();
            });

            SelectPrevItemCommand = new RelayCommand(_ =>
            {
                SelectedResults.SelectPrevResult();
            });

            SelectNextTabItemCommand = new RelayCommand(_ =>
            {
                SelectedResults.SelectNextTabItem();
            });

            SelectPrevTabItemCommand = new RelayCommand(_ =>
            {
                SelectedResults.SelectPrevTabItem();
            });

            SelectNextContextMenuItemCommand = new RelayCommand(_ =>
            {
                SelectedResults.SelectNextContextMenuItem();
            });

            SelectPreviousContextMenuItemCommand = new RelayCommand(_ =>
            {
                SelectedResults.SelectPreviousContextMenuItem();
            });

            SelectNextPageCommand = new RelayCommand(_ =>
            {
                SelectedResults.SelectNextPage();
            });

            SelectPrevPageCommand = new RelayCommand(_ =>
            {
                SelectedResults.SelectPrevPage();
            });

            OpenResultWithKeyboardCommand = new RelayCommand(index =>
            {
                OpenResultsEvent(index, false);
            });

            OpenResultWithMouseCommand = new RelayCommand(index =>
            {
                OpenResultsEvent(index, true);
            });

            ClearQueryCommand = new RelayCommand(_ =>
            {
                if (!string.IsNullOrEmpty(QueryText))
                {
                    ChangeQueryText(string.Empty, true);

                    // Push Event to UI SystemQuery has changed
                    OnPropertyChanged(nameof(SystemQueryText));
                }
            });

            SelectNextOverviewPluginCommand = new RelayCommand(_ =>
            {
                SelectNextOverviewPlugin();
            });

            SelectPrevOverviewPluginCommand = new RelayCommand(_ =>
            {
                SelectPrevOverviewPlugin();
            });
        }

        private ResultsViewModel _results;

        public ResultsViewModel Results
        {
            get => _results;
            private set
            {
                if (value != _results)
                {
                    _results = value;
                    OnPropertyChanged(nameof(Results));
                }
            }
        }

        public ResultsViewModel ContextMenu { get; private set; }

        public ResultsViewModel History { get; private set; }

        private string _systemQueryText = string.Empty;

        public string SystemQueryText
        {
            get => _systemQueryText;
            set
            {
                if (_systemQueryText != value)
                {
                    _systemQueryText = value;
                    OnPropertyChanged(nameof(SystemQueryText));
                }
            }
        }

        private string _queryText = string.Empty;

        public string QueryText
        {
            get => _queryText;

            set
            {
                if (_queryText != value)
                {
                    _queryText = value;

                    SetPluginsOverviewVisibility();
                    OnPropertyChanged(nameof(QueryText));
                }
            }
        }

        /// <summary>
        /// we need move cursor to end when we manually changed query
        /// but we don't want to move cursor to end when query is updated from TextBox.
        /// Also we don't want to force the results to change unless explicitly told to.
        /// </summary>
        /// <param name="queryText">Text that is being queried from user</param>
        /// <param name="requery">Optional Parameter that if true, will automatically execute a query against the updated text</param>
        public void ChangeQueryText(string queryText, bool requery = false)
        {
            var sameQueryText = SystemQueryText == queryText;

            SystemQueryText = queryText;

            if (sameQueryText)
            {
                OnPropertyChanged(nameof(SystemQueryText));
            }

            if (requery)
            {
                QueryText = queryText;
                Query();
            }
        }

        public void SetPluginsOverviewVisibility()
        {
            if (_settings.ShowPluginsOverview != PowerToysRunSettings.ShowPluginsOverviewMode.None && (string.IsNullOrEmpty(_queryText) || string.IsNullOrWhiteSpace(_queryText)))
            {
                PluginsOverviewVisibility = Visibility.Visible;
            }
            else
            {
                PluginsOverviewVisibility = Visibility.Collapsed;
            }
        }

        public void SetFontSize()
        {
            App.Current.Resources["TitleFontSize"] = (double)_settings.TitleFontSize;
        }

        public bool LastQuerySelected { get; set; }

        private ResultsViewModel _selectedResults;

        private ResultsViewModel SelectedResults
        {
            get
            {
                return _selectedResults;
            }

            set
            {
                _selectedResults = value;
                if (SelectedIsFromQueryResults())
                {
                    ContextMenu.Visibility = Visibility.Collapsed;
                    History.Visibility = Visibility.Collapsed;
                    ChangeQueryText(_queryTextBeforeLeaveResults);
                }
                else
                {
                    Results.Visibility = Visibility.Collapsed;
                    _queryTextBeforeLeaveResults = QueryText;
                }

                _selectedResults.Visibility = Visibility.Collapsed;
            }
        }

        public bool LoadedAtLeastOnce { get; set; }

        private Visibility _visibility;

        public Visibility MainWindowVisibility
        {
            get
            {
                return _visibility;
            }

            set
            {
                if (_visibility != value)
                {
                    _visibility = value;
                    if (LoadedAtLeastOnce)
                    {
                        // Don't trigger telemetry on cold boot. Must have been loaded at least once.
                        if (value == Visibility.Visible)
                        {
                            PowerToysTelemetry.Log.WriteEvent(new LauncherShowEvent(_settings.Hotkey));
                        }
                        else
                        {
                            PowerToysTelemetry.Log.WriteEvent(new LauncherHideEvent());
                        }
                    }

                    OnPropertyChanged(nameof(MainWindowVisibility));
                }
            }
        }

        public ICommand IgnoreCommand { get; private set; }

        public ICommand EscCommand { get; private set; }

        public ICommand SelectNextItemCommand { get; private set; }

        public ICommand SelectPrevItemCommand { get; private set; }

        public ICommand SelectNextContextMenuItemCommand { get; private set; }

        public ICommand SelectPreviousContextMenuItemCommand { get; private set; }

        public ICommand SelectNextTabItemCommand { get; private set; }

        public ICommand SelectPrevTabItemCommand { get; private set; }

        public ICommand SelectNextPageCommand { get; private set; }

        public ICommand SelectPrevPageCommand { get; private set; }

        public ICommand OpenResultWithKeyboardCommand { get; private set; }

        public ICommand OpenResultWithMouseCommand { get; private set; }

        public ICommand ClearQueryCommand { get; private set; }

        public ICommand SelectNextOverviewPluginCommand { get; private set; }

        public ICommand SelectPrevOverviewPluginCommand { get; private set; }

        public class QueryTuningOptions
        {
            public int SearchClickedItemWeight { get; set; }

            public bool SearchQueryTuningEnabled { get; set; }

            public bool SearchWaitForSlowResults { get; set; }
        }

        public void Query()
        {
            Query(null);
        }

        public void Query(bool? delayedExecution)
        {
            if (SelectedIsFromQueryResults())
            {
                QueryResults(delayedExecution);
            }
            else if (HistorySelected())
            {
                QueryHistory();
            }
        }

        private void QueryHistory()
        {
            // Using CurrentCulture since query is received from user and used in downstream comparisons using CurrentCulture
            var query = QueryText.ToLower(CultureInfo.CurrentCulture).Trim();
            History.Clear();

            var results = new List<Result>();
            foreach (var h in _history.Items)
            {
                var title = Properties.Resources.executeQuery;
                var time = Properties.Resources.lastExecuteTime;
                var result = new Result
                {
                    Title = string.Format(CultureInfo.InvariantCulture, title, h.Query),
                    SubTitle = string.Format(CultureInfo.InvariantCulture, time, h.ExecutedDateTime),
                    IcoPath = "Images\\history.png",
                    OriginQuery = new Query(h.Query),
                    Action = _ =>
                    {
                        SelectedResults = Results;
                        ChangeQueryText(h.Query);
                        return false;
                    },
                };
                results.Add(result);
            }

            if (!string.IsNullOrEmpty(query))
            {
                var filtered = results.Where(
                    r => StringMatcher.FuzzySearch(query, r.Title).IsSearchPrecisionScoreMet() ||
                         StringMatcher.FuzzySearch(query, r.SubTitle).IsSearchPrecisionScoreMet()).ToList();

                History.AddResults(filtered, _updateToken);
            }
            else
            {
                History.AddResults(results, _updateToken);
            }
        }

        private void QueryResults()
        {
            QueryResults(null);
        }

        private void QueryResults(bool? delayedExecution)
        {
            var queryTuning = GetQueryTuningOptions();
            var doFinalSort = queryTuning.SearchQueryTuningEnabled && queryTuning.SearchWaitForSlowResults;

            if (!string.IsNullOrEmpty(QueryText))
            {
                var queryTimer = new System.Diagnostics.Stopwatch();
                queryTimer.Start();
                var queryText = QueryText.Trim();
                QuerySession previousQuerySession;
                long queryGeneration;
                lock (_addResultsLock)
                {
                    previousQuerySession = _currentQuerySession;
                    _currentQuerySession = null;
                    _updateToken = CancellationToken.None;
                    _currentPluginQueries = new Dictionary<PluginPair, Query>();
                    queryGeneration = ++_queryGeneration;
                }

                if (previousQuerySession != null)
                {
                    previousQuerySession.Cancel();
                    _ = previousQuerySession.DisposeWhenComplete();
                }

                var pluginQueryPairs = QueryBuilder.Build(queryText);
                if (pluginQueryPairs != null && pluginQueryPairs.Count > 0)
                {
                    queryText = pluginQueryPairs.Values.First().RawQuery;
                    foreach (var query in pluginQueryPairs.Values)
                    {
                        query.QueryGeneration = queryGeneration;
                    }

                    var currentQuerySession = QuerySession.StartSuspended(async updateToken =>
                    {
                        // Preserve the existing 20 ms coalescing window while allowing superseding keystrokes to cancel it.
                        await Task.Delay(QueryDebounceDelayMilliseconds, updateToken).ConfigureAwait(false);

                        using var queryConcurrencyGate = _settings.PTRunNonDelayedSearchInParallel ? null : new SemaphoreSlim(1, 1);
                        try
                        {
                            lock (_addResultsLock)
                            {
                                updateToken.ThrowIfCancellationRequested();

                                // A superseding query updates the generation before it cancels this session.
                                if (queryGeneration != _queryGeneration)
                                {
                                    return;
                                }
                            }

                            var queryItems = pluginQueryPairs.ToArray();
                            var noInitialResults = false;
                            await RunQueryPhasesAsync(
                                queryItems,
                                async pluginQueryItem =>
                                {
                                    pluginQueryItem.Value.SelectedItems = _userSelectedRecord.GetGenericHistory();
                                    return await QueryPluginAsync(
                                        pluginQueryItem.Key,
                                        pluginQueryItem.Value,
                                        delayedExecution: false,
                                        queryConcurrencyGate,
                                        updateToken).ConfigureAwait(false);
                                },
                                initialResults =>
                                {
                                    lock (_addResultsLock)
                                    {
                                        updateToken.ThrowIfCancellationRequested();
                                        if (queryGeneration != _queryGeneration ||
                                            !queryText.Equals(_currentQuery, StringComparison.CurrentCultureIgnoreCase))
                                        {
                                            return false;
                                        }

                                        Results.Clear();
                                        foreach (var results in initialResults)
                                        {
                                            UpdateResultView(results, queryText, updateToken);
                                        }

                                        noInitialResults = Results.Results.Count == 0;
                                        if (!doFinalSort)
                                        {
                                            Results.Sort(queryTuning);
                                            Results.SelectedItem = Results.Results.FirstOrDefault();
                                            UpdateResultsListViewAfterQuery(queryText, queryGeneration);
                                        }

                                        return !delayedExecution.HasValue || delayedExecution.Value;
                                    }
                                },
                                pluginQueryItem => RunPluginDelayedQueryAsync(
                                    pluginQueryItem.Key,
                                    pluginQueryItem.Value,
                                    queryText,
                                    queryGeneration,
                                    doFinalSort,
                                    queryTuning,
                                    noInitialResults,
                                    updateToken)).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            return;
                        }

                        int numResults;
                        lock (_addResultsLock)
                        {
                            updateToken.ThrowIfCancellationRequested();
                            if (queryGeneration != _queryGeneration)
                            {
                                return;
                            }

                            if (doFinalSort)
                            {
                                Results.Sort(queryTuning);
                                Results.SelectedItem = Results.Results.FirstOrDefault();
                                UpdateResultsListViewAfterQuery(queryText, queryGeneration);
                            }

                            numResults = Results.Results.Count;
                        }

                        queryTimer.Stop();
                        var queryEvent = new LauncherQueryEvent()
                        {
                            QueryTimeMs = queryTimer.ElapsedMilliseconds,
                            NumResults = numResults,
                            QueryLength = queryText.Length,
                        };
                        PowerToysTelemetry.Log.WriteEvent(queryEvent);
                    });

                    lock (_addResultsLock)
                    {
                        _currentQuery = queryText;
                        _currentQuerySession = currentQuerySession;
                        _updateToken = currentQuerySession.Token;
                        _currentPluginQueries = new Dictionary<PluginPair, Query>(pluginQueryPairs);
                    }

                    currentQuerySession.Resume();
                }
                else
                {
                    lock (_addResultsLock)
                    {
                        _currentQuerySession = null;
                        _updateToken = CancellationToken.None;
                        _currentPluginQueries = new Dictionary<PluginPair, Query>();
                    }
                }
            }
            else
            {
                QuerySession previousQuerySession;
                lock (_addResultsLock)
                {
                    previousQuerySession = _currentQuerySession;
                    _currentQuerySession = null;
                    _updateToken = CancellationToken.None;
                    _currentPluginQueries = new Dictionary<PluginPair, Query>();
                    _queryGeneration++;
                    _currentQuery = _emptyQuery;
                }

                if (previousQuerySession != null)
                {
                    previousQuerySession.Cancel();
                    _ = previousQuerySession.DisposeWhenComplete();
                }

                Results.SelectedItem = null;
                Results.Visibility = Visibility.Collapsed;
                Task.Run(() =>
                {
                    lock (_addResultsLock)
                    {
                        Results.Clear();
                    }
                });
            }
        }

        private async Task RunPluginDelayedQueryAsync(
            PluginPair plugin,
            Query query,
            string queryText,
            long queryGeneration,
            bool doFinalSort,
            QueryTuningOptions queryTuning,
            bool noInitialResults,
            CancellationToken cancellationToken)
        {
            // Only non-delayed searches honor PTRunNonDelayedSearchInParallel. The per-plugin
            // gate still prevents overlapping calls to the same plugin during the delayed phase.
            var results = await QueryPluginAsync(
                plugin,
                query,
                delayedExecution: true,
                queryConcurrencyGate: null,
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if ((results?.Count ?? 0) != 0)
            {
                lock (_addResultsLock)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (queryGeneration != _queryGeneration ||
                        !queryText.Equals(_currentQuery, StringComparison.CurrentCultureIgnoreCase))
                    {
                        return;
                    }

                    Results.Results.RemoveAll(r => r.Result.PluginID == plugin.Metadata.ID);
                    UpdateResultView(results, queryText, cancellationToken);
                    if (!doFinalSort)
                    {
                        Results.Sort(queryTuning);
                        UpdateResultsListViewAfterQuery(queryText, queryGeneration, noInitialResults, true);
                    }
                }
            }
        }

        internal static async Task<List<Result>> ExecutePluginQueryAsync(
            PluginQueryExecutionGate pluginQueryExecutionGate,
            PluginPair plugin,
            bool delayedExecution,
            SemaphoreSlim queryConcurrencyGate,
            Func<List<Result>> executePluginQuery,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(pluginQueryExecutionGate);
            ArgumentNullException.ThrowIfNull(executePluginQuery);

            using var pluginLease = await pluginQueryExecutionGate.EnterAsync(plugin, delayedExecution, cancellationToken).ConfigureAwait(false);
            var enteredQueryGate = false;
            try
            {
                if (queryConcurrencyGate != null)
                {
                    await queryConcurrencyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    enteredQueryGate = true;
                }

                cancellationToken.ThrowIfCancellationRequested();
                return executePluginQuery();
            }
            finally
            {
                if (enteredQueryGate)
                {
                    queryConcurrencyGate.Release();
                }
            }
        }

        private Task<List<Result>> QueryPluginAsync(
            PluginPair plugin,
            Query query,
            bool delayedExecution,
            SemaphoreSlim queryConcurrencyGate,
            CancellationToken cancellationToken)
        {
            return ExecutePluginQueryAsync(
                _pluginQueryExecutionGate,
                plugin,
                delayedExecution,
                queryConcurrencyGate,
                () => PluginManager.QueryForPlugin(plugin, query, delayedExecution),
                cancellationToken);
        }

        private void UpdateResultsListViewAfterQuery(string queryText, long queryGeneration, bool noInitialResults = false, bool isDelayedInvoke = false)
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                lock (_addResultsLock)
                {
                    if (queryGeneration != _queryGeneration)
                    {
                        return;
                    }

                    // Using CurrentCultureIgnoreCase since this is user facing
                    if (queryText.Equals(_currentQuery, StringComparison.CurrentCultureIgnoreCase))
                    {
                        Results.Results.NotifyChanges();
                    }

                    if (Results.Results.Count > 0)
                    {
                        Results.Visibility = Visibility.Visible;
                        if (!isDelayedInvoke || noInitialResults)
                        {
                            Results.SelectedIndex = 0;
                            if (noInitialResults)
                            {
                                Results.SelectedItem = Results.Results.FirstOrDefault();
                            }
                        }
                    }
                    else
                    {
                        Results.Visibility = Visibility.Collapsed;
                    }
                }
            }));
        }

        private bool SelectedIsFromQueryResults()
        {
            var selected = SelectedResults == Results;
            return selected;
        }

        private bool HistorySelected()
        {
            var selected = SelectedResults == History;
            return selected;
        }

        internal bool ProcessHotKeyMessages(IntPtr wparam, IntPtr lparam)
        {
            if (wparam.ToInt32() == _globalHotKeyId)
            {
                OnHotkey();
                return true;
            }

            return false;
        }

        private static uint VKModifiersFromHotKey(Hotkey hotkey)
        {
            return (uint)(HOTKEY_MODIFIERS.NOREPEAT | (hotkey.Alt ? HOTKEY_MODIFIERS.ALT : 0) | (hotkey.Ctrl ? HOTKEY_MODIFIERS.CONTROL : 0) | (hotkey.Shift ? HOTKEY_MODIFIERS.SHIFT : 0) | (hotkey.Win ? HOTKEY_MODIFIERS.WIN : 0));
        }

        private void SetHotkey(IntPtr hwnd, string hotkeyStr, HotkeyCallback action)
        {
            var hotkey = new HotkeyModel(hotkeyStr);
            SetHotkey(hwnd, hotkey, action);
        }

        private void SetHotkey(IntPtr hwnd, HotkeyModel hotkeyModel, HotkeyCallback action)
        {
            Log.Info("Set HotKey()", GetType());
            string hotkeyStr = hotkeyModel.ToString();

            try
            {
                Hotkey hotkey = new Hotkey
                {
                    Alt = hotkeyModel.Alt,
                    Shift = hotkeyModel.Shift,
                    Ctrl = hotkeyModel.Ctrl,
                    Win = hotkeyModel.Win,
                    Key = (byte)KeyInterop.VirtualKeyFromKey(hotkeyModel.CharKey),
                };

                if (_usingGlobalHotKey)
                {
                    NativeMethods.UnregisterHotKey(_globalHotKeyHwnd, _globalHotKeyId);
                    _usingGlobalHotKey = false;
                    Log.Info("Unregistering previous global hotkey", GetType());
                }

                if (_hotkeyHandle != 0)
                {
                    HotkeyManager?.UnregisterHotkey(_hotkeyHandle);
                    _hotkeyHandle = 0;
                    Log.Info("Unregistering previous low level key handler", GetType());
                }

                if (_settings.StartedFromPowerToysRunner && _settings.UseCentralizedKeyboardHook)
                {
                    Log.Info("Using the Centralized Keyboard Hook for the HotKey.", GetType());
                }
                else
                {
                    _globalHotKeyVK = hotkey.Key;
                    _globalHotKeyFSModifiers = VKModifiersFromHotKey(hotkey);
                    if (NativeMethods.RegisterHotKey(hwnd, _globalHotKeyId, _globalHotKeyFSModifiers, _globalHotKeyVK))
                    {
                        // Using global hotkey registered through the native RegisterHotKey method.
                        _globalHotKeyHwnd = hwnd;
                        _usingGlobalHotKey = true;
                        Log.Info("Registered global hotkey", GetType());
                        return;
                    }

                    Log.Warn("Registering global shortcut failed. Will use low-level keyboard hook instead.", GetType());

                    // Using fallback low-level keyboard hook through HotkeyManager.
                    if (HotkeyManager == null)
                    {
                        HotkeyManager = new HotkeyManager();
                    }

                    _hotkeyHandle = HotkeyManager.RegisterHotkey(hotkey, action);
                }
            }
            catch (Exception)
            {
                string errorMsg = string.Format(CultureInfo.InvariantCulture, RegisterHotkeyFailed, hotkeyStr);
                MessageBox.Show(errorMsg, Properties.Resources.RegisterHotkeyFailedTitle);
            }
        }

        /// <summary>
        /// Checks if Wox should ignore any hotkeys
        /// </summary>
        /// <returns>if any hotkeys should be ignored</returns>
        private bool ShouldIgnoreHotkeys()
        {
            // double if to omit calling win32 function
            if (_settings.IgnoreHotkeysOnFullscreen)
            {
                if (WindowsInteropHelper.IsWindowFullscreen())
                {
                    return true;
                }
            }

            return false;
        }

        /* TODO: Custom Hotkeys for Plugins. Commented since this is an incomplete feature.
         * This needs:
         *  - Support for use with global shortcut.
         *  - Support for use with the fallback Shortcut Manager.
         *  - Support for use through the runner centralized keyboard hooks.
        private void SetCustomPluginHotkey()
        {
            if (_settings.CustomPluginHotkeys == null)
            {
                return;
            }

            foreach (CustomPluginHotkey hotkey in _settings.CustomPluginHotkeys)
            {
                SetHotkey(hotkey.Hotkey, () =>
                {
                    if (ShouldIgnoreHotkeys())
                    {
                        return;
                    }

                    MainWindowVisibility = Visibility.Visible;
                    ChangeQueryText(hotkey.ActionKeyword);
                });
            }
        }
        */

        private void OnCentralizedKeyboardHookHotKey()
        {
            if (_settings.StartedFromPowerToysRunner && _settings.UseCentralizedKeyboardHook)
            {
                OnHotkey();
            }
        }

        private void OnHotkey()
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                Log.Info("OnHotkey", MethodBase.GetCurrentMethod().DeclaringType);
                if (!ShouldIgnoreHotkeys())
                {
                    // If launcher window was hidden and the hotkey was pressed, start telemetry event
                    if (MainWindowVisibility != Visibility.Visible)
                    {
                        StartHotkeyTimer();
                    }

                    if (_settings.LastQueryMode == LastQueryMode.Empty)
                    {
                        ChangeQueryText(string.Empty);
                    }
                    else if (_settings.LastQueryMode == LastQueryMode.Preserved)
                    {
                        LastQuerySelected = true;
                    }
                    else if (_settings.LastQueryMode == LastQueryMode.Selected)
                    {
                        LastQuerySelected = false;
                    }
                    else
                    {
                        throw new ArgumentException($"wrong LastQueryMode: <{_settings.LastQueryMode}>");
                    }

                    ToggleWox();
                }
            });
        }

        public void ToggleWox()
        {
            if (MainWindowVisibility != Visibility.Visible)
            {
                MainWindowVisibility = Visibility.Visible;
            }
            else
            {
                if (_settings.ClearInputOnLaunch)
                {
                    ClearQueryCommand.Execute(null);
                    Task.Run(() =>
                    {
                        Thread.Sleep(100);
                        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                        {
                            MainWindowVisibility = Visibility.Collapsed;
                        }));
                    });
                }
                else
                {
                    MainWindowVisibility = Visibility.Collapsed;
                }
            }
        }

        public void Hide()
        {
            if (MainWindowVisibility != Visibility.Collapsed)
            {
                ToggleWox();
            }
        }

        public void Save()
        {
            if (!_saved)
            {
                if (_historyItemsStorage.CheckVersionMismatch())
                {
                    if (!_historyItemsStorage.TryLoadData())
                    {
                        _history.Update();
                    }
                }

                _historyItemsStorage.Save();

                if (_userSelectedRecordStorage.CheckVersionMismatch())
                {
                    if (!_userSelectedRecordStorage.TryLoadData())
                    {
                        _userSelectedRecord.Update();
                    }
                }

                _userSelectedRecordStorage.Save();

                _saved = true;
            }
        }

        /// <summary>
        /// To avoid deadlock, this method should not called from main thread
        /// </summary>
        public void UpdateResultView(List<Result> list, string originQuery, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(list);

            ArgumentNullException.ThrowIfNull(originQuery);

            foreach (var result in list)
            {
                var selectedData = _userSelectedRecord.GetSelectedData(result);
                result.SelectedCount = selectedData.SelectedCount;
                result.LastSelected = selectedData.LastSelected;
            }

            // Using CurrentCultureIgnoreCase since this is user facing
            if (originQuery.Equals(_currentQuery, StringComparison.CurrentCultureIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                Results.AddResults(list, ct);
            }
        }

        public void HandleContextMenu(Key acceleratorKey, ModifierKeys acceleratorModifiers)
        {
            var results = SelectedResults;
            if (results.SelectedItem != null)
            {
                foreach (ContextMenuItemViewModel contextMenuItems in results.SelectedItem.ContextMenuItems)
                {
                    if (contextMenuItems.AcceleratorKey == acceleratorKey && contextMenuItems.AcceleratorModifiers == acceleratorModifiers)
                    {
                        contextMenuItems.Command.Execute(null);
                    }
                }
            }
        }

        public static bool ShouldAutoCompleteTextBeEmpty(string queryText, string autoCompleteText)
        {
            if (string.IsNullOrEmpty(autoCompleteText))
            {
                return false;
            }
            else
            {
                // Using Ordinal this is internal
                return string.IsNullOrEmpty(queryText) || !autoCompleteText.StartsWith(queryText, StringComparison.Ordinal);
            }
        }

        public static string GetAutoCompleteText(int index, string input, string query)
        {
            if (!string.IsNullOrEmpty(input) && !string.IsNullOrEmpty(query))
            {
                if (index == 0)
                {
                    // Using OrdinalIgnoreCase because we want the characters to be exact in autocomplete text and the query
                    if (input.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                    {
                        // Use the same case as the input query for the matched portion of the string
                        return string.Concat(query, input.AsSpan(query.Length));
                    }
                }
            }

            return string.Empty;
        }

        public static string GetSearchText(int index, string input, string query)
        {
            if (!string.IsNullOrEmpty(input))
            {
                if (index == 0 && !string.IsNullOrEmpty(query))
                {
                    // Using OrdinalIgnoreCase since this is internal
                    if (input.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                    {
                        return string.Concat(query, input.AsSpan(query.Length));
                    }
                }

                return input;
            }

            return string.Empty;
        }

        public static FlowDirection GetLanguageFlowDirection()
        {
            try
            {
                bool isCurrentLanguageRightToLeft = System.Windows.Input.InputLanguageManager.Current.CurrentInputLanguage.TextInfo.IsRightToLeft;

                return isCurrentLanguageRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            }
            catch (CultureNotFoundException ex)
            {
                Log.Exception($"CultureNotFoundException: {ex.Message}", ex, MethodBase.GetCurrentMethod().DeclaringType);
                return FlowDirection.LeftToRight; // default FlowDirection.LeftToRight
            }
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    if (_usingGlobalHotKey)
                    {
                        NativeMethods.UnregisterHotKey(_globalHotKeyHwnd, _globalHotKeyId);
                        _usingGlobalHotKey = false;
                    }

                    if (_hotkeyHandle != 0)
                    {
                        HotkeyManager?.UnregisterHotkey(_hotkeyHandle);
                    }

                    HotkeyManager?.Dispose();

                    // Keep shutdown responsive; QuerySession defers CTS disposal if plugin code exceeds this budget.
                    _currentQuerySession?.CancelAndWait(QueryShutdownTimeout);
                    _disposed = true;
                }
            }
        }

        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        public void StartHotkeyTimer()
        {
            _hotkeyTimer.Start();
        }

        public long GetHotkeyEventTimeMs()
        {
            _hotkeyTimer.Stop();
            long recordedTime = _hotkeyTimer.ElapsedMilliseconds;

            // Reset the stopwatch and return the time elapsed
            _hotkeyTimer.Reset();
            return recordedTime;
        }

        public bool GetSearchQueryResultsWithDelaySetting()
        {
            return _settings.SearchQueryResultsWithDelay;
        }

        public int GetSearchInputDelayFastSetting()
        {
            return _settings.SearchInputDelayFast;
        }

        public int GetSearchInputDelaySetting()
        {
            return _settings.SearchInputDelay;
        }

        public QueryTuningOptions GetQueryTuningOptions()
        {
            return new MainViewModel.QueryTuningOptions
            {
                SearchClickedItemWeight = GetSearchClickedItemWeight(),
                SearchQueryTuningEnabled = GetSearchQueryTuningEnabled(),
                SearchWaitForSlowResults = GetSearchWaitForSlowResults(),
            };
        }

        public int GetSearchClickedItemWeight()
        {
            return _settings.SearchClickedItemWeight;
        }

        public bool GetSearchQueryTuningEnabled()
        {
            return _settings.SearchQueryTuningEnabled;
        }

        public bool GetSearchWaitForSlowResults()
        {
            return _settings.SearchWaitForSlowResults;
        }

        public static void PerformSafeAction(Action action)
        {
            lock (_addResultsLock)
            {
                action.Invoke();
            }
        }

        public ObservableCollection<PluginPair> Plugins { get; } = new();

        private PluginPair _selectedPlugin;

        public PluginPair SelectedPlugin
        {
            get => _selectedPlugin;

            set
            {
                if (_selectedPlugin != value)
                {
                    _selectedPlugin = value;
                    OnPropertyChanged(nameof(SelectedPlugin));
                }
            }
        }

        private Visibility _pluginsOverviewVisibility = Visibility.Visible;

        public Visibility PluginsOverviewVisibility
        {
            get => _pluginsOverviewVisibility;

            set
            {
                if (_pluginsOverviewVisibility != value)
                {
                    _pluginsOverviewVisibility = value;
                    OnPropertyChanged(nameof(PluginsOverviewVisibility));
                }
            }
        }

        public void RefreshPluginsOverview()
        {
            Log.Info("Refresh plugins overview", GetType());

            Application.Current.Dispatcher.Invoke(() =>
            {
                Plugins.Clear();

                foreach (var p in PluginManager.AllPlugins.Where(a => a.IsPluginInitialized && !a.Metadata.Disabled && a.Metadata.ActionKeyword != string.Empty))
                {
                    if (_settings.ShowPluginsOverview == PowerToysRunSettings.ShowPluginsOverviewMode.All || (_settings.ShowPluginsOverview == PowerToysRunSettings.ShowPluginsOverviewMode.NonGlobal && !p.Metadata.IsGlobal))
                    {
                        Plugins.Add(p);
                    }
                }
            });
        }

        private void SelectNextOverviewPlugin()
        {
            if (Plugins.Count == 0)
            {
                return;
            }

            var selectedIndex = Plugins.IndexOf(SelectedPlugin);
            if (selectedIndex == -1)
            {
                selectedIndex = 0;
            }
            else
            {
                if (++selectedIndex > Plugins.Count - 1)
                {
                    selectedIndex = 0;
                }
            }

            SelectedPlugin = Plugins[selectedIndex];
        }

        private void SelectPrevOverviewPlugin()
        {
            if (Plugins.Count == 0)
            {
                return;
            }

            var selectedIndex = Plugins.IndexOf(SelectedPlugin);
            if (selectedIndex == -1)
            {
                selectedIndex = Plugins.Count - 1;
            }
            else
            {
                if (--selectedIndex < 0)
                {
                    selectedIndex = Plugins.Count - 1;
                }
            }

            SelectedPlugin = Plugins[selectedIndex];
        }
    }
}
