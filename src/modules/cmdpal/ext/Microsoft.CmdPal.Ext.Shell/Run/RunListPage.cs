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
    private readonly Lock _historyLock = new();
    private readonly Lock _listingLock = new();
    private readonly IRunHistoryService _historyService;
    private readonly ITelemetryService? _telemetryService;
    private readonly Func<string, string[]> _getSuggestionsForPath;

    private Dictionary<string, ListItem> _historyItems = [];
    private int _historyVersion;
    private int _loadedHistoryVersion = -1;

    private PendingDirectoryListing? _pendingListing;
    private Dictionary<string, RunExeItem> _currentPathItems = [];
    private bool _currentPathUsesTilde;
    private SearchResults _results = new(string.Empty, null, []);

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

        var directoryPath = GetDirectoryPath(correctedSearchText);
        CancelListingUnlessCurrent(directoryPath);

        // GetItems can run before parsing completes, including on the first visit via a command link.
        var results = new SearchResults(newSearch, null, []);
        Volatile.Write(ref _results, results);
        if (searchText.Length == 0)
        {
            return;
        }

        var firstUpdate = Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        var publishedHistory = false;
        RunCommandLineItem? command = null;

        void SetResults(string? filePath, List<ListItem> suggestions)
        {
            // Resolution supplies the icon and context menu. Run always executes the original input.
            var target = string.IsNullOrEmpty(filePath) ? correctedSearchText : filePath;
            if (command?.FullPath != target)
            {
                command = new RunCommandLineItem(target, newSearch, RunCommand, _telemetryService);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            // Only replace this search's results, even if a newer query arrives after the cancellation check.
            var next = new SearchResults(newSearch, command, suggestions, publishedHistory);
            Interlocked.CompareExchange(ref _results, next, results);
            results = next;
        }

        async Task PublishIfSlowAsync(Task operation, string? filePath)
        {
            if (publishedHistory || operation.IsCompleted)
            {
                return;
            }

            // Give fast searches a single update. Parsing and listing share the first-update budget.
            await Task.WhenAny(operation, firstUpdate);
            if (operation.IsCompleted || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var cached = FilterCachedDirectory(correctedSearchText, directoryPath, withLeadingTilde, cacheOnly: true);
            if (!cancellationToken.IsCancellationRequested)
            {
                // Give history the same precedence before and after the folder finishes loading.
                publishedHistory = true;
                SetResults(filePath, cached);
                RaiseItemsChanged();
            }
        }

        var timer = Stopwatch.StartNew();
        var resolution = ResolvePathAsync(_historyService, expanded, cancellationToken);
        var resolutionOrTimeout = Task.WhenAny(resolution, Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken));
        await PublishIfSlowAsync(resolution, null);
        var timedOut = await resolutionOrTimeout != resolution;
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var (parseResult, isFile) = timedOut ? default : await resolution;
        var couldResolvePath = parseResult.HasValue;
        var hr = timedOut ? RunDialogHelpers.E_WAITTIMEOUT : parseResult?.Result ?? (int)HRESULT.E_UNEXPECTED;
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

        if (timedOut)
        {
            // A timeout records latency. A folder can still produce suggestions for the active search.
            if (directoryPath is null)
            {
                SetResults(null, []);
                return;
            }

            try
            {
                (parseResult, isFile) = await resolution.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var filePath = parseResult?.FilePath;
        if (parseResult is not { Success: true } parsed ||
            (parsed.IsUri && !correctedSearchText.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) &&
                             !correctedSearchText.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) ||
            (isFile && !string.IsNullOrEmpty(parsed.Arguments)))
        {
            SetResults(filePath, []);
            return;
        }

        // A resolved file can still be a prefix of a cached suggestion, e.g. "notepad.exe"
        // for "notepad". Never enumerate its parent folder just to run the file.
        var listing = CreatePathItemsAsync(correctedSearchText, directoryPath, withLeadingTilde, cacheOnly: isFile, cancellationToken);
        await PublishIfSlowAsync(listing, filePath);
        var suggestions = await listing;
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        SetResults(filePath, suggestions);
    }

    private static Task<(ParseCommandlineResult? Result, bool IsFile)> ResolvePathAsync(
        IRunHistoryService historyService,
        string expanded,
        CancellationToken cancellationToken)
    {
        // Keep synchronous work independent of the page. A canceled search can stop
        // waiting even when the Shell is still resolving a path.
        return Task.Run<(ParseCommandlineResult?, bool)>(
            () =>
            {
                try
                {
                    var parsed = historyService.ParseCommandline(expanded, string.Empty);
                    var isFile = parsed.Success && !parsed.IsUri && !cancellationToken.IsCancellationRequested && File.Exists(parsed.FilePath);
                    return (parsed, isFile);
                }
                catch (Exception)
                {
                    return default;
                }
            },
            cancellationToken);
    }

    private static string? GetDirectoryPath(string searchText)
    {
        // AutoComplete expands the part of the input up to the last slash.
        var lastSlash = searchText.LastIndexOfAny(['\\', '/']);

        // RunDlg does not enumerate a directory for a bare drive like "C:".
        if (lastSlash < 0)
        {
            return null;
        }

        var directoryPath = searchText[..lastSlash];

        // While typing "\\" or "\\server", there is no server to browse yet.
        // Expanding the network root would block the shared Shell worker.
        if (directoryPath.Length > 0 && !directoryPath.AsSpan().ContainsAnyExcept('\\', '/'))
        {
            return null;
        }

        // AutoComplete appends child names directly to the directory path.
        // Without a trailing slash it would return "C:\WindowsSystem32".
        if (!directoryPath.EndsWith(Path.DirectorySeparatorChar))
        {
            directoryPath += Path.DirectorySeparatorChar;
        }

        return directoryPath;
    }

    private async Task<List<ListItem>> CreatePathItemsAsync(
        string searchText,
        string? directoryPath,
        bool withLeadingTilde,
        bool cacheOnly,
        CancellationToken cancellationToken)
    {
        if (directoryPath is null)
        {
            return [];
        }

        var sameDirectory = _currentSubdir.Equals(directoryPath, StringComparison.OrdinalIgnoreCase);

        if (cancellationToken.IsCancellationRequested)
        {
            return [];
        }

        if (!sameDirectory && !await ChangeDirectory(directoryPath, withLeadingTilde, cacheOnly, cancellationToken))
        {
            return [];
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return [];
        }

        return FilterCachedDirectory(searchText, directoryPath, withLeadingTilde, cacheOnly);
    }

    private List<ListItem> FilterCachedDirectory(string searchText, string? directoryPath, bool withLeadingTilde, bool cacheOnly)
    {
        if (directoryPath is null || !_currentSubdir.Equals(directoryPath, StringComparison.OrdinalIgnoreCase))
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
            cacheOnly ? null : _telemetryService,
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

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            CancelListingUnlessCurrent(null);
        }
    }

    private void CancelListingUnlessCurrent(string? directoryPath)
    {
        lock (_listingLock)
        {
            if (_pendingListing is not null && !_pendingListing.DirectoryPath.Equals(directoryPath, StringComparison.OrdinalIgnoreCase))
            {
                _pendingListing.Dispose();
                _pendingListing = null;
            }
        }
    }

    private async Task<bool> ChangeDirectory(string directoryPath, bool withLeadingTilde, bool cacheOnly, CancellationToken cancellationToken)
    {
        PendingDirectoryListing listing;
        lock (_listingLock)
        {
            if (cancellationToken.IsCancellationRequested || (cacheOnly && _pendingListing is null))
            {
                return false;
            }

            // The folder owns the Shell call. Each keystroke cancels only its own wait.
            listing = _pendingListing ??= new PendingDirectoryListing(directoryPath, _getSuggestionsForPath);
        }

        string[]? files;
        try
        {
            files = await listing.Files.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        var items = files is null ? null : CreateDirectoryItems(files, withLeadingTilde, _telemetryService);
        lock (_listingLock)
        {
            // A newer query can take over while the items are being constructed.
            if (cancellationToken.IsCancellationRequested || listing != _pendingListing)
            {
                return false;
            }

            _pendingListing = null;
            listing.Dispose();
            if (files is null || items is null)
            {
                return false;
            }

            _currentSubdir = directoryPath;
            _currentPathUsesTilde = withLeadingTilde;
            _currentPathItems = items;
        }

        _telemetryService?.LogEvent("BuildItemsForDirectory", new PropertySet()
        {
            { "fileCount", files.Length },
        });

        return true;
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

    public override IListItem[] GetItems()
    {
        var history = GetHistoryItems();
        var results = Volatile.Read(ref _results);
        var query = results.Query.Trim();
        if (query.Length == 0)
        {
            return [.. history.Values];
        }

        var matches = history
            .Where(pair => pair.Key.StartsWith(query, StringComparison.CurrentCultureIgnoreCase) &&
                           !pair.Key.Equals(results.Query, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .ToList();

        if (results.Command is null)
        {
            return [.. matches];
        }

        if (matches.Count == 0 || results.Suggestions.Count == 0)
        {
            return [results.Command, .. matches, .. results.Suggestions];
        }

        if (results.PreserveHistory)
        {
            // Keep visible history items in place so a late suggestion cannot replace the selection.
            var visiblePaths = matches.Select(GetHistoryPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return [results.Command, .. matches, .. results.Suggestions.Where(item => !visiblePaths.Contains(GetHistoryPath(item)))];
        }

        var suggestedPaths = results.Suggestions.Select(GetHistoryPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        matches.RemoveAll(item => suggestedPaths.Contains(GetHistoryPath(item)));
        return [results.Command, .. matches, .. results.Suggestions];
    }

    private Dictionary<string, ListItem> GetHistoryItems()
    {
        lock (_historyLock)
        {
            // A command can finish while history is loading. Keep its invalidation for the next read.
            var version = Volatile.Read(ref _historyVersion);
            if (_loadedHistoryVersion != version)
            {
                _historyItems = LoadHistoryItems();
                _loadedHistoryVersion = version;
            }

            return _historyItems;
        }
    }

    private Dictionary<string, ListItem> LoadHistoryItems()
    {
        var timer = Stopwatch.StartNew();
        var history = _historyService.GetRunHistory();
        var items = new Dictionary<string, ListItem>(history.Count);
        foreach (var command in history)
        {
            if (!_historyItems.TryGetValue(command, out var item))
            {
                item = RunDialogHelpers.CreateListItemForCommandString(command, _historyService, _telemetryService);
                if (item is null)
                {
                    continue;
                }

                item.Title = command;
                item.Tags = [HistoryTag];
            }

            items[command] = item;
        }

        _telemetryService?.LogEvent("LoadHistory", new PropertySet()
        {
            { "itemsToLoad", history.Count },
            { "itemsLoaded", items.Count },
            { "durationMs", timer.ElapsedMilliseconds },
        });

        return items;
    }

    private bool RunCommand(string command, bool asAdmin)
    {
        var success = _historyService.RunCommand(command, string.Empty, asAdmin, hwnd: 0) == 0;
        if (success)
        {
            AddToHistory(command);
        }

        return success;
    }

    public void AddToHistory(string commandString)
    {
        if (string.IsNullOrWhiteSpace(commandString))
        {
            return; // Do not add empty or whitespace items
        }

        _historyService.AddRunHistoryItem(commandString);
        Interlocked.Increment(ref _historyVersion);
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

    private sealed record SearchResults(string Query, ListItem? Command, List<ListItem> Suggestions, bool PreserveHistory = false);

    private sealed partial class PendingDirectoryListing : IDisposable
    {
        private readonly CancellationTokenSource _cancellation = new();

        public string DirectoryPath { get; }

        public Task<string[]?> Files { get; }

        public PendingDirectoryListing(string directoryPath, Func<string, string[]> getSuggestionsForPath)
        {
            DirectoryPath = directoryPath;
            Files = GetFilesAsync(directoryPath, getSuggestionsForPath, _cancellation.Token);
        }

        public void Dispose()
        {
            _cancellation.Cancel();
            _cancellation.Dispose();
        }

        private static async Task<string[]?> GetFilesAsync(string directoryPath, Func<string, string[]> getSuggestionsForPath, CancellationToken cancellationToken)
        {
            try
            {
                // The Shell autocomplete API requires an OLE-initialized STA thread.
                return await StaHelperService.RunOnStaAsync(() => getSuggestionsForPath(directoryPath), cancellationToken);
            }
            catch (Exception)
            {
                // A failed listing can be retried. A successful empty listing is cached.
                return null;
            }
        }
    }
}
