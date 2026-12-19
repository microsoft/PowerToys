// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using ManagedCommon;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Peek.Common.Extensions;
using Peek.Common.Helpers;
using Peek.Common.Models;
using Peek.UI.Helpers;
using Peek.UI.Models;
using Windows.Win32.Foundation;
using static Peek.UI.Native.NativeMethods;

namespace Peek.UI
{
    public partial class MainWindowViewModel : ObservableObject, IDisposable
    {
        /// <summary>
        /// The time in milliseconds to wait before showing a loading indicator while resolving an item.
        /// </summary>
        internal const int LoadingIndicationDelayMs = 250;

        /// <summary>
        /// The minimum time in milliseconds between navigation events.
        /// </summary>
        private const int NavigationThrottleDelayMs = 100;

        /// <summary>
        /// The delay in milliseconds before a delete operation begins, to allow for navigation
        /// away from the current item to occur.
        /// </summary>
        private const int DeleteDelayMs = 200;

        /// <summary>
        /// Holds the indexes of each <see cref="IFileSystemItem"/> the user has deleted.
        /// </summary>
        private readonly HashSet<int> _deletedItemIndexes = [];

        private static readonly string _defaultWindowTitle = ResourceLoaderInstance.ResourceLoader.GetString("AppTitle/Title");

        /// <summary>
        /// Whether the current item is taking noticeably long to load (e.g. extracting from an archive).
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsShowingLoadingIndicator))]
        private bool _isLoadingItem;

        /// <summary>
        /// Whether the window has been shown early while waiting for the first preview size to arrive.
        /// Keeps the loading indicator continuous across the prep-to-preview handoff without collapsing FilePreview.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsShowingLoadingIndicator))]
        private bool _isAwaitingInitialPreview;

        public bool IsShowingLoadingIndicator => IsLoadingItem || IsAwaitingInitialPreview;

        private DispatcherTimer? _loadingIndicationDelayTimer;
        private CancellationTokenSource? _currentItemLoadingCts;
        private bool _disposed;

        /// <summary>
        /// The actual index of the current item in the items array. Does not necessarily
        /// correspond to <see cref="_displayIndex"/> if one or more files have been deleted.
        /// </summary>
        private int _currentIndex;

        /// <summary>
        /// The item index to display in the titlebar.
        /// </summary>
        [ObservableProperty]
        private int _displayIndex;

        /// <summary>
        /// The item to be displayed by a matching previewer. May be null if the user has deleted
        /// all items.
        /// </summary>
        [ObservableProperty]
        private IFileSystemItem? _currentItem;

        /// <summary>
        /// Checks whether <paramref name="shellItem"/> refers to the same shell item as the
        /// currently displayed item without triggering re-extraction.
        /// </summary>
        public bool MatchesCurrentShellItem(IShellItem shellItem) =>
            Items != null && Items.MatchesShellItemAt(_currentIndex, shellItem);

        partial void OnCurrentItemChanged(IFileSystemItem? value)
        {
            WindowTitle = value != null
                ? ReadableStringHelper.FormatResourceString("WindowTitle", value.Name)
                : _defaultWindowTitle;
        }

        [ObservableProperty]
        private string _windowTitle;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DisplayItemCount))]
        [NotifyPropertyChangedFor(nameof(HasMultipleItems))]
        private IPreviewItemSource? _items;

        /// <summary>
        /// The number of items selected and available to preview. Decreases as the user deletes
        /// items. Displayed on the title bar.
        /// </summary>
        private int _displayItemCount;

        public int DisplayItemCount
        {
            get => Items?.Count - _deletedItemIndexes.Count ?? 0;
            set
            {
                if (_displayItemCount != value)
                {
                    _displayItemCount = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether more than one item is available for
        /// navigation, from either Explorer or CLI.
        /// Controls the visibility of the index/total counter in the title bar.
        /// </summary>
        public bool HasMultipleItems => (Items?.Count ?? 0) > 1;

        [ObservableProperty]
        private double _scalingFactor = 1.0;

        [ObservableProperty]
        private string _errorMessage = string.Empty;

        [ObservableProperty]
        private bool _isErrorVisible = false;

        private enum NavigationDirection
        {
            Forwards,
            Backwards,
        }

        /// <summary>
        /// The current direction in which the user is moving through the items collection.
        /// Determines how we act when a file is deleted.
        /// </summary>
        private NavigationDirection _navigationDirection = NavigationDirection.Forwards;

        public NeighboringItemsQuery NeighboringItemsQuery { get; }

        private DispatcherTimer NavigationThrottleTimer { get; set; } = new();

        public MainWindowViewModel(NeighboringItemsQuery query)
        {
            NeighboringItemsQuery = query;
            WindowTitle = _defaultWindowTitle;

            NavigationThrottleTimer.Tick += NavigationThrottleTimer_Tick;
            NavigationThrottleTimer.Interval = TimeSpan.FromMilliseconds(NavigationThrottleDelayMs);
        }

        public bool TryPrepareItems(SelectedItem selectedItem)
        {
            CancelAndDisposeLoadingCts();
            StopItemLoadingIndication();
            IsAwaitingInitialPreview = false;
            IsErrorVisible = false;
            _deletedItemIndexes.Clear();
            _currentIndex = DisplayIndex = 0;
            _navigationDirection = NavigationDirection.Forwards;

            switch (selectedItem)
            {
                case SelectedItemsByPaths selectedItemsByPaths:
                    PrepareCliPaths(selectedItemsByPaths.Paths);
                    break;

                case SelectedItemByPath selectedItemByPath:
                    PrepareCliPaths(new[] { selectedItemByPath.Path });
                    break;

                case SelectedItemByWindowHandle selectedItemByWindowHandle:
                    PrepareExplorerItems(selectedItemByWindowHandle.WindowHandle);
                    break;

                default:
                    throw new NotImplementedException($"Invalid type of selected item: '{selectedItem.GetType().FullName}'");
            }

            if (Items == null || Items.Count == 0)
            {
                CurrentItem = null;
                return false;
            }

            return true;
        }

        public Task LoadCurrentItemAsync() => LoadCurrentItemAtIndexAsync(_currentIndex);

        private void PrepareExplorerItems(HWND foregroundWindowHandle)
        {
            try
            {
                Items = NeighboringItemsQuery.GetNeighboringItems(foregroundWindowHandle);
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to get File Explorer Items.", ex);
                Items = null;
            }
        }

        private void PrepareCliPaths(IReadOnlyList<string> paths)
        {
            var items = new List<IFileSystemItem>(paths.Count);
            foreach (var path in paths)
            {
                string name = Path.GetFileName(path);
                items.Add(Directory.Exists(path)
                    ? new FolderItem(path, name, path)
                    : new FileItem(path, name));
            }

            Items = new StaticPreviewItemSource(items);
        }

        public void Uninitialize()
        {
            CancelAndDisposeLoadingCts();
            StopItemLoadingIndication();
            IsAwaitingInitialPreview = false;

            _currentIndex = DisplayIndex = 0;
            CurrentItem = null;
            _deletedItemIndexes.Clear();
            Items = null;
            _navigationDirection = NavigationDirection.Forwards;
            IsErrorVisible = false;
        }

        public void AttemptPreviousNavigation() => NavigateSafely(NavigationDirection.Backwards);

        public void AttemptNextNavigation() => NavigateSafely(NavigationDirection.Forwards);

        private async void NavigateSafely(NavigationDirection direction)
        {
            try
            {
                await NavigateAsync(direction);
            }
            catch (Exception ex)
            {
                Logger.LogError($"Unhandled error during navigation: {ex.Message}", ex);
            }
        }

        private async Task NavigateAsync(NavigationDirection direction, bool isAfterDelete = false)
        {
            if (NavigationThrottleTimer.IsEnabled)
            {
                return;
            }

            if (Items == null || Items.Count == _deletedItemIndexes.Count)
            {
                CancelAndDisposeLoadingCts();
                StopItemLoadingIndication();
                _currentIndex = DisplayIndex = 0;
                CurrentItem = null;
                return;
            }

            _navigationDirection = direction;

            int offset = direction == NavigationDirection.Forwards ? 1 : -1;

            do
            {
                _currentIndex = MathHelper.Modulo(_currentIndex + offset, Items.Count);
            }
            while (_deletedItemIndexes.Contains(_currentIndex));

            // If we're navigating forwards after a delete operation, the displayed index does not
            // change, e.g. "(2/3)" becomes "(2/2)".
            if (isAfterDelete && direction == NavigationDirection.Forwards)
            {
                offset = 0;
            }

            DisplayIndex = MathHelper.Modulo(DisplayIndex + offset, DisplayItemCount);
            NavigationThrottleTimer.Start();

            await LoadCurrentItemAtIndexAsync(_currentIndex);
        }

        private async Task LoadCurrentItemAtIndexAsync(int index)
        {
            CancellationToken token = StartItemLoadingIndication();

            try
            {
                if (Items == null || index < 0 || index >= Items.Count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index), "Index out of bounds for available items.");
                }

                IFileSystemItem? resolvedItem = await Items.GetItemAtAsync(index, token);

                token.ThrowIfCancellationRequested();

                StopItemLoadingIndication(token);

                if (resolvedItem != null)
                {
                    CurrentItem = resolvedItem;
                }
                else
                {
                    CurrentItem = null;
                    string errorMessage = ResourceLoaderInstance.ResourceLoader.GetString("CompressedItemExtractionError");
                    Logger.LogError($"Could not resolve preview item at index {index}.");
                    ShowError(errorMessage);
                }
            }
            catch (OperationCanceledException)
            {
                StopItemLoadingIndication(token);
            }
            catch (Exception ex)
            {
                Logger.LogError($"Error loading item at index {index}: {ex.Message}", ex);
                if (!token.IsCancellationRequested)
                {
                    StopItemLoadingIndication(token);
                    CurrentItem = null;
                    string errorMessage = ResourceLoaderInstance.ResourceLoader.GetString("CompressedItemExtractionError");
                    ShowError(errorMessage);
                }
            }
        }

        private CancellationToken StartItemLoadingIndication()
        {
            CancelAndDisposeLoadingCts();
            _currentItemLoadingCts = new CancellationTokenSource();
            CancellationToken token = _currentItemLoadingCts.Token;

            StartLoadingTimer(token);
            IsErrorVisible = false;

            return token;
        }

        private void StopItemLoadingIndication(CancellationToken? originatingToken = null)
        {
            if (originatingToken == null || (_currentItemLoadingCts != null && _currentItemLoadingCts.Token == originatingToken))
            {
                StopLoadingTimer();
                IsLoadingItem = false;
            }
        }

        private void StartLoadingTimer(CancellationToken token)
        {
            StopLoadingTimer();

            _loadingIndicationDelayTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(LoadingIndicationDelayMs),
            };

            _loadingIndicationDelayTimer.Tick += (_, _) =>
            {
                if (!token.IsCancellationRequested)
                {
                    IsLoadingItem = true;
                }

                StopLoadingTimer();
            };

            _loadingIndicationDelayTimer.Start();
        }

        private void StopLoadingTimer()
        {
            _loadingIndicationDelayTimer?.Stop();
            _loadingIndicationDelayTimer = null;
        }

        private void CancelAndDisposeLoadingCts()
        {
            if (_currentItemLoadingCts != null)
            {
                _currentItemLoadingCts.Cancel();
                _currentItemLoadingCts.Dispose();
                _currentItemLoadingCts = null;
            }
        }

        /// <summary>
        /// Sends the current item to the Recycle Bin.
        /// </summary>
        /// <param name="skipConfirmationChecked">The IsChecked property of the "Don't ask me
        /// again" checkbox on the delete confirmation dialog.</param>
        public async Task DeleteItemAsync(bool? skipConfirmationChecked, nint hwnd)
        {
            if (CurrentItem == null || CurrentItem.IsTemporary)
            {
                return;
            }

            bool skipConfirmation = skipConfirmationChecked ?? false;
            bool shouldShowConfirmation = !skipConfirmation;
            Application.Current.GetService<IUserSettings>().ConfirmFileDelete = shouldShowConfirmation;

            var item = CurrentItem;

            if (File.Exists(item.Path) && !IsFilePath(item.Path))
            {
                // The path is to a folder, not a file, or its attributes could not be retrieved.
                return;
            }

            // Update the file count and total files.
            int index = _currentIndex;
            _deletedItemIndexes.Add(index);
            OnPropertyChanged(nameof(DisplayItemCount));

            // Attempt the deletion then navigate to the next file.
            DispatcherQueue.GetForCurrentThread().TryEnqueue(async () =>
            {
                await Task.Delay(DeleteDelayMs);
                int result = DeleteFile(item, hwnd);

                if (result == 0)
                {
                    // Success.
                    return;
                }

                if (result == ERROR_CANCELLED)
                {
                    if (Path.GetPathRoot(item.Path) is string root)
                    {
                        var driveInfo = new DriveInfo(root);
                        Logger.LogInfo($"User cancelled item deletion on {driveInfo.DriveType} drive.");
                    }
                }
                else
                {
                    // For failures other than user cancellation, log the error and show a message
                    // in the UI.
                    DeleteErrorMessageHelper.LogError(result);
                    ShowDeleteError(item.Name, result);
                }

                // For all errors, reinstate the deleted file if it still exists.
                ReinstateDeletedFile(item, index);
            });

            await NavigateAsync(_navigationDirection, isAfterDelete: true);
        }

        /// <summary>
        /// Delete a file by moving it to the Recycle Bin. Refresh any shell listeners.
        /// </summary>
        /// <param name="item">The item to delete.</param>
        /// <param name="hwnd">The handle of the main window.</param>
        /// <returns>The result of the file operation call. A non-zero result indicates failure.
        /// </returns>
        private int DeleteFile(IFileSystemItem item, nint hwnd)
        {
            // Move to the Recycle Bin and warn about permanent deletes.
            var flags = (ushort)(FOF_ALLOWUNDO | FOF_WANTNUKEWARNING);

            SHFILEOPSTRUCT fileOp = new()
            {
                wFunc = FO_DELETE,
                pFrom = item.Path + "\0\0", // Path arguments must be double null-terminated.
                fFlags = flags,
                hwnd = hwnd,
            };

            int result = SHFileOperation(ref fileOp);
            if (result == 0)
            {
                SendDeleteChangeNotification(item.Path);
            }

            return result;
        }

        private void ReinstateDeletedFile(IFileSystemItem item, int index)
        {
            if (File.Exists(item.Path))
            {
                _deletedItemIndexes.Remove(index);
                OnPropertyChanged(nameof(DisplayItemCount));
            }
        }

        /// <summary>
        /// Informs shell listeners like Explorer windows that a delete operation has occurred.
        /// </summary>
        /// <param name="path">Full path to the file which was deleted.</param>
        private void SendDeleteChangeNotification(string path)
        {
            IntPtr pathPtr = Marshal.StringToHGlobalUni(path);
            try
            {
                if (pathPtr == IntPtr.Zero)
                {
                    Logger.LogError("Could not allocate memory for path string.");
                }
                else
                {
                    SHChangeNotify(SHCNE_DELETE, SHCNF_PATH, pathPtr, IntPtr.Zero);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(pathPtr);
            }
        }

        private static bool IsFilePath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            try
            {
                FileAttributes attributes = File.GetAttributes(path);
                return (attributes & FileAttributes.Directory) != FileAttributes.Directory;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void ShowDeleteError(string filename, int errorCode)
        {
            IsErrorVisible = false;
            ErrorMessage = DeleteErrorMessageHelper.GetUserErrorMessage(filename, errorCode);
            IsErrorVisible = true;
        }

        public void ShowError(string message)
        {
            IsErrorVisible = false;
            ErrorMessage = message;
            IsErrorVisible = true;
        }

        private void NavigationThrottleTimer_Tick(object? sender, object e)
        {
            if (sender == null)
            {
                return;
            }

            ((DispatcherTimer)sender).Stop();
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    CancelAndDisposeLoadingCts();
                    StopLoadingTimer();
                    NavigationThrottleTimer.Stop();
                }

                _disposed = true;
            }
        }

        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
    }
}
