// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.CmdPal.Common;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Shell;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Foundation.Collections;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;

namespace Microsoft.CmdPal.Ext.Run;

/// <summary>
/// Shows a Run command for the current input, matching history entries and
/// file system suggestions. Selecting a suggestion updates the input text.
///
/// This class uses the AsyncDynamicListPage base class to handle all the
/// cancellation and task management for async searches. We're just building
/// items in BuildListItemsForSearchAsync.
///
/// Integration with the OS-internal APIs happens via the IRunHistoryService,
/// which provides access to the run history, as well as command line parsing
/// functionality.
/// </summary>
public sealed partial class RunListPage : AsyncDynamicListPage
{
    private static readonly Tag HistoryTag = new() { Icon = Icons.HistoryIcon };
    private readonly Dictionary<string, ListItem> _historyItems = [];
    private readonly List<ListItem> _currentHistoryItems = [];

    private readonly IRunHistoryService _historyService;
    private readonly ITelemetryService? _telemetryService;
    private readonly Func<string, string[]> _getSuggestionsForPath;

    private Dictionary<string, RunExeItem> _currentPathItems = [];
    private bool _currentPathUsesTilde;
    private List<ListItem> _pathItems = [];
    private ListItem? _exeItem;

    private bool _loadedInitialHistory;

    private string _currentSubdir = string.Empty;

    public RunListPage(
        IRunHistoryService runHistoryService,
        ITelemetryService? telemetryService,
        bool suppressUriFallback = false)
        : this(runHistoryService, telemetryService, GetSuggestionsForPath)
    {
    }

    internal RunListPage(
        IRunHistoryService runHistoryService,
        ITelemetryService? telemetryService,
        Func<string, string[]> getSuggestionsForPath)
    {
        Icon = Icons.RunV2Icon;
        Id = BuiltInCommandIds.Run;

        Name = ResourceLoaderInstance.GetString("Run_plugin_name");
        Title = ResourceLoaderInstance.GetString("Run_generic_run_command");
        PlaceholderText = ResourceLoaderInstance.GetString("Run_list_placeholder_text");

        _historyService = runHistoryService;
        _telemetryService = telemetryService;
        _getSuggestionsForPath = getSuggestionsForPath;
    }

    protected async override Task BuildListItemsForSearchAsync(string newSearch, CancellationToken cancellationToken)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();

        // Check for cancellation at the start
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var searchText = newSearch.Trim();

        var withLeadingTilde = searchText.StartsWith("~", StringComparison.InvariantCultureIgnoreCase);
        var correctedSearchText = searchText;
        if (withLeadingTilde)
        {
            // Replace ~ with the user profile path via simple string
            // substitution.  We intentionally avoid Path.GetFullPath here
            // because it resolves "." as "current directory", which would
            // destroy a trailing "." filter — e.g. "~\." should list
            // dot-files in the user profile, not resolve to the profile
            // directory itself.
            correctedSearchText = string.Concat(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), searchText.AsSpan(1));
        }

        // Previously, we were expanding environment variables before searching
        // the filesystem. Now that we're using the IACListISF, we don't need to
        // do that ourselves - it will handle it for us.
        var expanded = correctedSearchText;

        // Check for cancellation after environment expansion
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        _exeItem = null;

        if (string.IsNullOrEmpty(searchText) || string.IsNullOrWhiteSpace(searchText))
        {
            _pathItems.Clear();
            _currentHistoryItems.Clear();
            _currentHistoryItems.AddRange(_historyItems.Values);
            return;
        }

        var couldResolvePath = false;
        var isFile = false;
        var canBrowse = false;
        ParseCommandlineResult? parseResult = null;
        int hr;

        // Both operations share one deadline. Only the awaiting search can
        // publish a result, even if a synchronous operation finishes late.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(200));
        var token = deadline.Token;
        try
        {
            var parsed = await Task.Run(() => _historyService.ParseCommandline(expanded, string.Empty), token).WaitAsync(token);
            parseResult = parsed;
            if (parsed.Success && parsed.IsUri)
            {
                canBrowse = correctedSearchText.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ||
                            correctedSearchText.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
            }
            else if (parsed.Success)
            {
                isFile = await Task.Run(() => File.Exists(parsed.FilePath), token).WaitAsync(token);

                // Only trust the argument split for a resolved file. A folder name can also contain spaces.
                canBrowse = !isFile || string.IsNullOrEmpty(parsed.Arguments);
            }

            couldResolvePath = true;
            hr = parsed.Result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            hr = RunDialogHelpers.E_WAITTIMEOUT;
        }
        catch (Exception)
        {
            hr = HRESULT.E_UNEXPECTED;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var pathResolutionTime = timer.ElapsedMilliseconds;
        _telemetryService?.LogEvent("BuildListItems_PathResolution", new PropertySet()
        {
            { "withLeadingTilde", withLeadingTilde },
            { "couldResolvePath", couldResolvePath },
            { "isFile", isFile },
            { "durationMs", pathResolutionTime },
            { "result", hr },
        });

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        // Resolution supplies the icon and context menu. Run always executes the original input.
        var filePath = parseResult?.FilePath;
        var command = new RunCommandLineItem(
            string.IsNullOrEmpty(filePath) ? correctedSearchText : filePath,
            newSearch,
            _historyService.AddRunHistoryItem,
            _telemetryService);

        void SetResults(List<ListItem> suggestions)
        {
            _exeItem = command;
            _pathItems = suggestions;
            FilterHistoryItems(newSearch, searchText);
        }

        var timedOut = hr == RunDialogHelpers.E_WAITTIMEOUT;
        if (!timedOut && !canBrowse)
        {
            SetResults([]);
            return;
        }

        // A resolved file can still be a prefix of a cached suggestion, e.g. "notepad.exe"
        // for "notepad". Never delay the Run command to enumerate its parent folder.
        var listing = CreatePathItemsAsync(correctedSearchText, withLeadingTilde, cacheOnly: timedOut || isFile, cancellationToken);
        var publishedHistory = false;
        if (!listing.IsCompleted)
        {
            // A slow share can block the shared Shell worker. Give fast listings time
            // to finish in a single update, then show the command and history first.
            await Task.WhenAny(listing, Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken));
            if (!listing.IsCompleted && !cancellationToken.IsCancellationRequested)
            {
                SetResults([]);
                if (!cancellationToken.IsCancellationRequested)
                {
                    publishedHistory = true;
                    RaiseItemsChanged();
                }
            }
        }

        var suggestions = await listing;
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (publishedHistory && _currentHistoryItems.Count > 0)
        {
            // Keep visible history items in place so a late suggestion cannot replace the selection.
            var visiblePaths = _currentHistoryItems.Select(GetHistoryPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            suggestions.RemoveAll(item => item is IFileItem file && visiblePaths.Contains(file.FullPath));
        }

        SetResults(suggestions);
    }

    private async Task<List<ListItem>> CreatePathItemsAsync(
        string searchText,
        bool withLeadingTilde,
        bool cacheOnly,
        CancellationToken cancellationToken)
    {
        // AutoComplete expands the part of the input up to the last slash.
        var lastSlash = searchText.LastIndexOfAny(['\\', '/']);

        // RunDlg does not enumerate a directory for a bare drive like "C:".
        if (lastSlash < 0)
        {
            return [];
        }

        var directoryPath = searchText[..lastSlash];

        // While typing "\\" or "\\server", there is no server to browse yet.
        // Expanding the network root would block the shared Shell worker.
        if (directoryPath.Length > 0 && !directoryPath.AsSpan().ContainsAnyExcept('\\', '/'))
        {
            return [];
        }

        // AutoComplete appends child names directly to the directory path.
        // Without a trailing slash it would return "C:\WindowsSystem32".
        if (!directoryPath.EndsWith(Path.DirectorySeparatorChar))
        {
            directoryPath += Path.DirectorySeparatorChar;
        }

        var sameDirectory = _currentSubdir.Equals(directoryPath, StringComparison.OrdinalIgnoreCase);
        if (cacheOnly && !sameDirectory)
        {
            return [];
        }

        var pathTelemetry = cacheOnly ? null : _telemetryService;
        if (cancellationToken.IsCancellationRequested)
        {
            return [];
        }

        if (!sameDirectory && !await ChangeDirectory(directoryPath, withLeadingTilde, cancellationToken))
        {
            return [];
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return [];
        }

        if (_currentPathUsesTilde != withLeadingTilde)
        {
            // The folder is unchanged. Reformat the cached paths without asking the Shell again.
            _currentPathItems = CreateDirectoryItems(_currentPathItems.Values.Select(item => item.FullPath).ToArray(), withLeadingTilde, _telemetryService);
            _currentPathUsesTilde = withLeadingTilde;
        }

        // Filter by the typed text. ParseCommandline can resolve "." and ".."
        // or complete a filename, losing the prefix the user is still typing.
        return FilterCurrentDirectoryFiles(
            searchText,
            directoryPath,
            _currentPathItems.AsReadOnly(),
            pathTelemetry,
            cacheOnly);
    }

    internal static List<ListItem> FilterCurrentDirectoryFiles(
        string fullFilePath,
        string directoryPath,
        IReadOnlyDictionary<string, RunExeItem> currentPathItems,
        ITelemetryService? telemetryService,
        bool cacheOnly = false)
    {
        // Filter the items from this directory
        // Add one to the length of directoryPath - if there's no trailing
        // slash, we don't want the search for "c:\windows\s" to search "\s"
        var endsInSlash = directoryPath.EndsWith("\\", StringComparison.InvariantCultureIgnoreCase);
        var expectedSlice = directoryPath.Length + (endsInSlash ? 0 : 1);
        var isAnythingAfterSlash = expectedSlice < fullFilePath.Length;

        // fuzzyString is everything that's after the last slash. We're
        // going to use that as the text to search through the results in
        // the _currentSubdir
        var fuzzyString = isAnythingAfterSlash ? fullFilePath.Substring(expectedSlice) : string.Empty;
        var newMatchedPathItems = new List<ListItem>();
        var searchIsEmpty = string.IsNullOrEmpty(fuzzyString);

        // fast pass: if the search is empty, return everything
        if (searchIsEmpty)
        {
            foreach (var kv in currentPathItems)
            {
                newMatchedPathItems.Add(kv.Value);
            }
        }
        else
        {
            foreach (var kv in currentPathItems)
            {
                if (MatchesFilter(fuzzyString, kv.Key, kv.Value.FullPath, cacheOnly))
                {
                    newMatchedPathItems.Add(kv.Value);
                }
            }
        }

        telemetryService?.LogEvent("CreatePathItems_Filtered", new PropertySet()
        {
            { "filteredCount", newMatchedPathItems.Count },
        });

        return newMatchedPathItems;
    }

    /// <summary>
    /// Returns true if we should include this result (as specified in
    /// `haystack`) in the results for a given search `needle`. This attempts to
    /// mimic the behavior of CACLIShellFolder, which is what RunDlg uses to
    /// build its suggestions list.
    ///
    /// If the needle is an exact match for the haystack, then we only want to
    /// include this result if the file path is a directory, not a file.
    /// </summary>
    private static bool MatchesFilter(string needle, string haystack, string fullPath, bool cacheOnly)
    {
        if (haystack.Equals(needle, StringComparison.OrdinalIgnoreCase))
        {
            // Filtering cached entries must not start another file system check.
            return !cacheOnly && Directory.Exists(fullPath);
        }

        return haystack.StartsWith(needle, StringComparison.InvariantCultureIgnoreCase);
    }

    /// <summary>
    /// Change the current directory that we are browsing to the specified
    /// directory. This will rebuild the cache of items in _currentPathItems,
    /// and set it to all the ListItems corresponding to the files in that path.
    /// It will also update _currentSubdir to the new path.
    ///
    /// Returns true when the listing is cached, including an empty result.
    /// Returns false if the search is canceled or the listing provider throws.
    /// </summary>
    private async Task<bool> ChangeDirectory(string directoryPath, bool withLeadingTilde, CancellationToken cancellationToken)
    {
        var newPathItems = await BuildItemsForDirectory(
            directoryPath,
            withLeadingTilde,
            _getSuggestionsForPath,
            _telemetryService,
            cancellationToken);

        if (newPathItems is null)
        {
            return false;
        }

        // Final cancellation check before updating results
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        _currentSubdir = directoryPath;
        _currentPathUsesTilde = withLeadingTilde;
        _currentPathItems = newPathItems;

        return true;
    }

    /// <summary>
    /// Returns null on cancellation or if the listing provider throws.
    /// GetSuggestionsForPath returns an empty listing for Shell expansion errors, which is cached.
    /// </summary>
    internal static async Task<Dictionary<string, RunExeItem>?> BuildItemsForDirectory(
        string directoryPath,
        bool withLeadingTilde,
        Func<string, string[]> getSuggestionsForPath,
        ITelemetryService? telemetryService,
        CancellationToken cancellationToken)
    {
        string[]? files;
        try
        {
            // The Shell autocomplete API requires an OLE-initialized STA thread.
            files = await StaHelperService.RunOnStaAsync(() => getSuggestionsForPath(directoryPath), cancellationToken);
        }
        catch (Exception)
        {
            // A Shell provider failure must not prevent the user from running the command.
            return null;
        }

        if (files is null || cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        telemetryService?.LogEvent("BuildItemsForDirectory", new PropertySet()
        {
            { "fileCount", files.Length },
        });

        return CreateDirectoryItems(files, withLeadingTilde, telemetryService);
    }

    private static Dictionary<string, RunExeItem> CreateDirectoryItems(string[] files, bool withLeadingTilde, ITelemetryService? telemetryService)
    {
        var userProfile = withLeadingTilde ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : null;
        var items = new Dictionary<string, RunExeItem>(files.Length);
        foreach (var file in files)
        {
            if (string.IsNullOrWhiteSpace(file))
            {
                continue;
            }

            var textToSuggest = file;
            if (!string.IsNullOrEmpty(userProfile) && file.StartsWith(userProfile, StringComparison.OrdinalIgnoreCase))
            {
                textToSuggest = string.Concat("~", file.AsSpan(userProfile.Length));
            }

            var name = Path.GetFileName(file);
            if (string.IsNullOrEmpty(name))
            {
                // Path.GetFileName treats a UNC share as a root. Filter by the share name
                // while leaving drive roots such as C:\ intact.
                var path = file.AsSpan().TrimEnd(['\\', '/']);
                var lastSlash = path.LastIndexOfAny('\\', '/');
                name = lastSlash < 0 ? file : path[(lastSlash + 1)..].ToString();
            }

            var item = new RunExeItem(file, string.Empty, file, null, telemetryService)
            {
                Source = RunCommandSource.PathSuggestion,
                Title = name,
                TextToSuggest = textToSuggest,
            };

            // Merged Shell folders can return the same name from several locations.
            items.TryAdd(item.Title, item);
        }

        return items;
    }

    private static string? GetHistoryPath(ListItem item)
    {
        // A file suggestion cannot replace a command that passes arguments to the same executable.
        if (item is RunExeItem { HasArguments: true })
        {
            return null;
        }

        return item is IFileItem file ? file.FullPath : item.Title;
    }

    private void FilterHistoryItems(string newSearch, string searchText)
    {
        var histItemsNotInSearchList = new List<KeyValuePair<string, ListItem>>(_historyItems.Count);
        var itemsToRemove = new List<string>(_pathItems.Count);
        foreach (var item in _pathItems)
        {
            if (item is IFileItem f)
            {
                itemsToRemove.Add(f.FullPath);
            }
        }

        foreach (var kv in _historyItems)
        {
            // Skip if the key exactly matches the new search text
            if (kv.Key.Equals(newSearch, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var historyPath = GetHistoryPath(kv.Value);
            var found = false;
            foreach (var item in itemsToRemove)
            {
                if (string.Equals(historyPath, item, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                histItemsNotInSearchList.Add(kv);
            }
        }

        // Filter the history items based on the search text. Do this with a
        // full substring match on the start, not a fuzzy match
        var filterStartsWith = (string query, KeyValuePair<string, ListItem> pair) =>
        {
            return pair.Key.StartsWith(query, StringComparison.CurrentCultureIgnoreCase) ? 1 : 0;
        };

        var filteredHistoryPairs = ListHelpers.FilterList<KeyValuePair<string, ListItem>>(
            histItemsNotInSearchList,
            searchText,
            filterStartsWith);

        _currentHistoryItems.Clear();
        foreach (var pair in filteredHistoryPairs)
        {
            _currentHistoryItems.Add(pair.Value);
        }
    }

    public override IListItem[] GetItems()
    {
        if (!_loadedInitialHistory)
        {
            LoadInitialHistory();
        }

        var totalCount =
            (_exeItem is not null ? 1 : 0) +
            _currentHistoryItems.Count +
            _pathItems.Count
            ;

        var combined = new IListItem[totalCount];
        var index = 0;

        if (_exeItem is not null)
        {
            combined[index++] = _exeItem;
        }

        for (var i = 0; i < _currentHistoryItems.Count; i++)
        {
            combined[index++] = _currentHistoryItems[i];
        }

        for (var i = 0; i < _pathItems.Count; i++)
        {
            combined[index++] = _pathItems[i];
        }

        return combined;
    }

    private void LoadInitialHistory()
    {
        var timer = new Stopwatch();
        timer.Start();

        var hist = _historyService.GetRunHistory();
        var histItems = new List<(string, ListItem)>(hist.Count);
        for (var i = 0; i < hist.Count; i++)
        {
            var h = hist[i];

            var item = RunDialogHelpers.CreateListItemForCommandString(h, _historyService, _telemetryService);

            if (item is not null)
            {
                item.Title = h;
                item.Tags = [HistoryTag];

                histItems.Add((h, item));
            }
        }

        _historyItems.Clear();

        // Add all the history items to the _historyItems dictionary
        foreach (var (h, item) in histItems)
        {
            _historyItems[h] = item;
        }

        _currentHistoryItems.Clear();
        for (var i = 0; i < histItems.Count; i++)
        {
            _currentHistoryItems.Add(histItems[i].Item2);
        }

        timer.Stop();
        var itemsToLoad = hist.Count;
        var itemsLoaded = histItems.Count;

        _telemetryService?.LogEvent("LoadHistory", new PropertySet()
        {
            { "itemsToLoad", itemsToLoad },
            { "itemsLoaded", itemsLoaded },
            { "durationMs", timer.ElapsedMilliseconds },
        });

        _loadedInitialHistory = true;
    }

    public void AddToHistory(string commandString)
    {
        if (string.IsNullOrWhiteSpace(commandString))
        {
            return; // Do not add empty or whitespace items
        }

        _historyService.AddRunHistoryItem(commandString);
        LoadInitialHistory();
        DoUpdateSearchText(SearchText);
    }

    /// <summary>
    /// Gets file system suggestions for a path using the Shell's ACListISF API.
    /// This method is called on the persistent STA thread where OLE is already initialized.
    /// </summary>
    internal static string[] GetSuggestionsForPath(string query)
    {
        // OLE is already initialized on the STA thread, so we can directly
        // call the shell APIs here.
        const uint ACLO_FILESYSONLY = 16;
        PInvoke.CoCreateInstance(
            PInvoke.CLSID_ACListISF,
            null,
            CLSCTX.CLSCTX_INPROC_SERVER,
            IUnknown.IID_Guid,
            out var iUnk);
        if (iUnk is not IACList2 list ||
            iUnk is not IEnumString enumString)
        {
            return [];
        }

        list.SetOptions(ACLO_FILESYSONLY);
        try
        {
            list.Expand(query);
        }
        catch (FileNotFoundException)
        {
            // Totally fine if we can't find the file they typed.
            // Just return an empty array
            return [];
        }

        // catch (Exception ex) when (ex.IsInterop())
        catch (Exception)
        {
            return [];
        }

        List<string> results = new();
        PWSTR[] enumResult = [null];
        var hr = enumString.Next(enumResult);
        while (hr == HRESULT.S_OK)
        {
            var s = enumResult[0];
            results.Add(new(s.AsSpan()));
            unsafe
            {
                Marshal.FreeCoTaskMem((IntPtr)(char*)s);
            }

            hr = enumString.Next(enumResult);
        }

        return results.ToArray();
    }
}
