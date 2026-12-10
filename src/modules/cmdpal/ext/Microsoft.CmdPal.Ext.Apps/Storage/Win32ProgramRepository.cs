// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading.Tasks;
using ManagedCommon;
using Win32Program = Microsoft.CmdPal.Ext.Apps.Programs.Win32Program;

namespace Microsoft.CmdPal.Ext.Apps.Storage;

[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
internal sealed partial class Win32ProgramRepository : ListRepository<Programs.Win32Program>, IProgramRepository
{
    private const string LnkExtension = ".lnk";
    private const string UrlExtension = ".url";

    private readonly Func<string, Win32Program?> _getAppFromPath;
    private readonly Func<string, bool> _fileExists;
    private readonly Func<string, string, IEnumerable<string>> _enumerateMatchingFiles;
    private readonly ConcurrentQueue<string> _eventHandlingQueue = new ConcurrentQueue<string>();

    private AllAppsSettings _settings;
    private IList<IFileSystemWatcherWrapper> _fileSystemWatcherHelpers;
    private string[] _pathsToWatch;
    private int _numberOfPathsToWatch;
    private Collection<string> extensionsToWatch = new Collection<string> { "*.exe", $"*{LnkExtension}", "*.appref-ms", $"*{UrlExtension}" };

    private volatile bool _isDirty;

    public Win32ProgramRepository(IList<IFileSystemWatcherWrapper> fileSystemWatcherHelpers, AllAppsSettings settings, string[] pathsToWatch)
        : this(fileSystemWatcherHelpers, settings, pathsToWatch, Win32Program.GetAppFromPath, File.Exists, EnumerateMatchingFiles, startQueueWorker: true)
    {
    }

    internal Win32ProgramRepository(
        IList<IFileSystemWatcherWrapper> fileSystemWatcherHelpers,
        AllAppsSettings settings,
        string[] pathsToWatch,
        Func<string, Win32Program?> getAppFromPath,
        Func<string, bool> fileExists,
        Func<string, string, IEnumerable<string>> enumerateMatchingFiles,
        bool startQueueWorker = false)
    {
        _fileSystemWatcherHelpers = fileSystemWatcherHelpers ?? throw new ArgumentNullException(nameof(fileSystemWatcherHelpers));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings), "Win32ProgramRepository requires an initialized settings object");
        _pathsToWatch = pathsToWatch ?? throw new ArgumentNullException(nameof(pathsToWatch));
        _getAppFromPath = getAppFromPath ?? throw new ArgumentNullException(nameof(getAppFromPath));
        _fileExists = fileExists ?? throw new ArgumentNullException(nameof(fileExists));
        _enumerateMatchingFiles = enumerateMatchingFiles ?? throw new ArgumentNullException(nameof(enumerateMatchingFiles));
        _numberOfPathsToWatch = Math.Min(pathsToWatch.Length, _fileSystemWatcherHelpers.Count);
        InitializeFileSystemWatchers();

        if (startQueueWorker)
        {
            // This task would always run in the background trying to dequeue file paths from the queue at regular intervals.
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    var dequeueDelay = 500;
                    var appPath = await EventHandler.GetAppPathFromQueueAsync(_eventHandlingQueue, dequeueDelay).ConfigureAwait(false);

                    // To allow for the installation process to finish.
                    await Task.Delay(5000).ConfigureAwait(false);

                    HandleAppChanged(appPath);
                }
            }).ConfigureAwait(false);
        }
    }

    public bool ShouldReload()
    {
        return _isDirty;
    }

    public void ResetReloadFlag()
    {
        _isDirty = false;
    }

    private void InitializeFileSystemWatchers()
    {
        for (var index = 0; index < _numberOfPathsToWatch; index++)
        {
            // To set the paths to monitor
            _fileSystemWatcherHelpers[index].Path = _pathsToWatch[index];

            // to be notified when there is a change to a file
            _fileSystemWatcherHelpers[index].NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite;

            // filtering the app types that we want to monitor
            foreach (var extension in extensionsToWatch)
            {
                _fileSystemWatcherHelpers[index].Filters.Add(extension);
            }

            // Registering the event handlers
            _fileSystemWatcherHelpers[index].Created += OnAppCreated;
            _fileSystemWatcherHelpers[index].Deleted += OnAppDeleted;
            _fileSystemWatcherHelpers[index].Renamed += OnAppRenamed;
            _fileSystemWatcherHelpers[index].Changed += OnAppChanged;

            // Enable the file system watcher
            _fileSystemWatcherHelpers[index].EnableRaisingEvents = true;

            // Enable it to search in sub folders as well
            _fileSystemWatcherHelpers[index].IncludeSubdirectories = true;
        }
    }

    private async Task OnAppRenamedAsync(object sender, RenamedEventArgs e)
    {
        // fix for https://github.com/microsoft/PowerToys/issues/34391
        // the msi installer creates a shortcut, which is detected by the PT Run and ends up in calling this OnAppRenamed method
        // the thread needs to be halted for a short time to avoid locking the new shortcut file as we read it; otherwise, the lock causes
        // in the issue scenario that a warning is popping up during the msi install process.
        await Task.Delay(1000).ConfigureAwait(false);

        HandleAppRenamed(e.OldFullPath, e.FullPath);
    }

    internal void HandleAppRenamed(string oldPath, string newPath)
    {
        HandleAppDeleted(oldPath);
        HandleAppChanged(newPath);
    }

    private void OnAppRenamed(object sender, RenamedEventArgs e)
    {
        Task.Run(async () =>
        {
            await OnAppRenamedAsync(sender, e).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    private void OnAppDeleted(object sender, FileSystemEventArgs e)
    {
        HandleAppDeleted(e.FullPath);
    }

    internal void HandleAppDeleted(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        var extension = Path.GetExtension(path);
        Win32Program? app = null;

        try
        {
            app = GetAppBySourcePath(path);
            if (app is null && (extension.Equals(LnkExtension, StringComparison.OrdinalIgnoreCase)
                || extension.Equals(UrlExtension, StringComparison.OrdinalIgnoreCase)))
            {
                // Cancelled or deduplicated links may not have their own source path in Items.
                // Only fall back to name+executable when the matched item's own source file is also absent.
                app = GetStaleAppWithSameNameAndExecutable(Path.GetFileNameWithoutExtension(path), Path.GetFileName(path));
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex.Message);
        }

        if (app is not null)
        {
            Remove(app);
            _isDirty = true;

            if (extension.Equals(LnkExtension, StringComparison.OrdinalIgnoreCase)
                || extension.Equals(UrlExtension, StringComparison.OrdinalIgnoreCase))
            {
                TryAddSurvivingProgram(path);
            }
        }
    }

    internal void HandleAppChanged(string appPath)
    {
        if (string.IsNullOrEmpty(appPath))
        {
            return;
        }

        var existing = GetAppBySourcePath(appPath);
        if (existing is not null)
        {
            Remove(existing);
            _isDirty = true;
        }

        Win32Program? app = null;
        try
        {
            app = _getAppFromPath(appPath);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex.Message);
        }

        if (app is not null)
        {
            Add(app);
            _isDirty = true;
        }
        else if (existing is not null)
        {
            var extension = Path.GetExtension(appPath);
            if (extension.Equals(LnkExtension, StringComparison.OrdinalIgnoreCase)
                || extension.Equals(UrlExtension, StringComparison.OrdinalIgnoreCase))
            {
                TryAddSurvivingProgram(appPath);
            }
        }
    }

    // When a URL application is deleted, we can no longer get the HashCode directly from the path because the FullPath a Url app is the URL obtained from reading the file
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1309:Use ordinal string comparison", Justification = "Using CurrentCultureIgnoreCase since application names could be dependent on current culture See: https://github.com/microsoft/PowerToys/pull/5847/files#r468245190")]
    private Win32Program? GetStaleAppWithSameNameAndExecutable(string name, string executableName)
    {
        foreach (Win32Program app in Items)
        {
            // Using CurrentCultureIgnoreCase since application names could be dependent on current culture See: https://github.com/microsoft/PowerToys/pull/5847/files#r468245190
            if (!name.Equals(app.Name, StringComparison.CurrentCultureIgnoreCase) || !executableName.Equals(app.ExecutableName, StringComparison.CurrentCultureIgnoreCase))
            {
                continue;
            }

            var sourcePath = !string.IsNullOrEmpty(app.LnkFilePath) ? app.LnkFilePath : app.UniqueIdentifier;
            if (string.IsNullOrEmpty(sourcePath) || !_fileExists(sourcePath))
            {
                return app;
            }
        }

        return null;
    }

    private Win32Program? GetAppBySourcePath(string sourcePath)
    {
        foreach (Win32Program app in Items)
        {
            if (string.Equals(sourcePath, app.LnkFilePath, StringComparison.OrdinalIgnoreCase)
                || string.Equals(sourcePath, app.UniqueIdentifier, StringComparison.OrdinalIgnoreCase))
            {
                return app;
            }
        }

        return null;
    }

    private void TryAddSurvivingProgram(string removedPath)
    {
        var fileName = Path.GetFileName(removedPath);
        if (string.IsNullOrEmpty(fileName) || _pathsToWatch is null)
        {
            return;
        }

        foreach (var watchRoot in _pathsToWatch)
        {
            if (string.IsNullOrEmpty(watchRoot))
            {
                continue;
            }

            foreach (var candidatePath in _enumerateMatchingFiles(watchRoot, fileName))
            {
                if (string.Equals(candidatePath, removedPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Win32Program? replacement = null;
                try
                {
                    replacement = _getAppFromPath(candidatePath);
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex.Message);
                }

                if (replacement is not null && !Contains(replacement))
                {
                    Add(replacement);
                    _isDirty = true;
                }
            }
        }
    }

    private static IEnumerable<string> EnumerateMatchingFiles(string rootDirectory, string fileName)
    {
        if (!Directory.Exists(rootDirectory))
        {
            return Array.Empty<string>();
        }

        var results = new List<string>();
        var queue = new Queue<string>();
        queue.Enqueue(rootDirectory);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            try
            {
                results.AddRange(Directory.EnumerateFiles(current, fileName, SearchOption.TopDirectoryOnly));
            }
            catch (Exception ex)
            {
                Logger.LogError(ex.Message);
            }

            try
            {
                foreach (var dir in Directory.EnumerateDirectories(current, "*", new EnumerationOptions
                {
                    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
                    RecurseSubdirectories = false,
                }))
                {
                    queue.Enqueue(dir);
                }
            }
            catch (Exception ex)
            {
                Logger.LogError(ex.Message);
            }
        }

        return results;
    }

    private void OnAppCreated(object sender, FileSystemEventArgs e)
    {
        var path = e.FullPath;

        // Using OrdinalIgnoreCase since we're comparing extensions
        if (!Path.GetExtension(path).Equals(UrlExtension, StringComparison.OrdinalIgnoreCase) && !Path.GetExtension(path).Equals(LnkExtension, StringComparison.OrdinalIgnoreCase))
        {
            Programs.Win32Program? app = _getAppFromPath(path);
            if (app is not null)
            {
                Add(app);
                _isDirty = true;
            }
        }
    }

    private void OnAppChanged(object sender, FileSystemEventArgs e)
    {
        var path = e.FullPath;

        // Using OrdinalIgnoreCase since we're comparing extensions
        if (Path.GetExtension(path).Equals(UrlExtension, StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(LnkExtension, StringComparison.OrdinalIgnoreCase))
        {
            // When a url or lnk app is installed, multiple created and changed events are triggered.
            // To prevent the code from acting on the first such event (which may still be during app installation), the events are added a common queue and dequeued by a background task at regular intervals - https://github.com/microsoft/PowerToys/issues/6429.
            _eventHandlingQueue.Enqueue(path);
        }
    }

    public void IndexPrograms()
    {
        var applications = Win32Program.All(_settings);
        SetList(applications);
    }
}
