// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace KeyboardManagerEditorUI.Helpers
{
    /// <summary>
    /// Coordinates page-level modal <c>ContentDialog</c> display so at most one dialog
    /// can be prepared and shown at a time, preventing WinUI re-entrancy crashes (0x80000019).
    /// </summary>
    internal sealed class ModalDialogCoordinator
    {
        /// <summary>
        /// WinRT <c>E_ASYNC_OPERATION_NOT_STARTED</c> (0x80000019), thrown by WinUI when
        /// <c>ContentDialog.ShowAsync()</c> is invoked while another <c>ContentDialog</c> is already open.
        /// </summary>
        internal const int EAsyncOperationNotStarted = unchecked((int)0x80000019);

        private int _isDialogOpen;
        private string? _activeDialogName;

        public bool IsDialogOpen => Volatile.Read(ref _isDialogOpen) != 0;

        public string? ActiveDialogName => Volatile.Read(ref _activeDialogName);

        public async Task<TResult?> TryShowAsync<TResult>(
            string dialogName,
            bool isLoaded,
            bool hasXamlRoot,
            bool isDisposed,
            Func<Task<TResult>> showDialogAsync,
            Action? prepareDialog = null,
            Action? onClosed = null,
            Action<string, Exception>? logError = null)
            where TResult : struct
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dialogName);
            ArgumentNullException.ThrowIfNull(showDialogAsync);

            if (isDisposed || !isLoaded || !hasXamlRoot)
            {
                return null;
            }

            if (Interlocked.CompareExchange(ref _isDialogOpen, 1, 0) != 0)
            {
                return null;
            }

            Volatile.Write(ref _activeDialogName, dialogName);
            try
            {
                prepareDialog?.Invoke();
                return await showDialogAsync();
            }
            catch (COMException ex) when (ex.HResult == EAsyncOperationNotStarted)
            {
                logError?.Invoke(
                    $"Skipped showing {dialogName} because another ContentDialog is already open (0x80000019).",
                    ex);
                return null;
            }
            catch (COMException ex)
            {
                logError?.Invoke(
                    $"Failed to show {dialogName} (0x{ex.HResult.ToString("X8", CultureInfo.InvariantCulture)}).",
                    ex);
                return null;
            }
            catch (Exception ex)
            {
                logError?.Invoke($"Failed to show {dialogName}.", ex);
                return null;
            }
            finally
            {
                try
                {
                    onClosed?.Invoke();
                }
                finally
                {
                    Volatile.Write(ref _activeDialogName, null);
                    Volatile.Write(ref _isDialogOpen, 0);
                }
            }
        }
    }
}
