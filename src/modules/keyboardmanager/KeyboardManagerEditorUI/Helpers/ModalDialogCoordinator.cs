// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;

namespace KeyboardManagerEditorUI.Helpers
{
    /// <summary>
    /// Coordinates page-level modal <c>ContentDialog</c> display so at most one dialog
    /// can be prepared and shown at a time, preventing WinUI re-entrancy crashes (0x80000019).
    /// </summary>
    internal sealed class ModalDialogCoordinator
    {
        public bool IsDialogOpen { get; private set; }

        public async Task<ContentDialogResult?> TryShowAsync(
            string dialogName,
            bool canShow,
            Func<Task<ContentDialogResult>> showDialogAsync,
            Action? prepareDialog = null,
            Action? onClosed = null,
            Action<string, Exception>? logError = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dialogName);
            ArgumentNullException.ThrowIfNull(showDialogAsync);

            if (!canShow || IsDialogOpen)
            {
                return null;
            }

            IsDialogOpen = true;
            try
            {
                prepareDialog?.Invoke();
                return await showDialogAsync();
            }
            catch (Exception ex)
            {
                logError?.Invoke(
                    $"Failed to show {dialogName} (0x{ex.HResult.ToString("X8", CultureInfo.InvariantCulture)}).",
                    ex);
                return null;
            }
            finally
            {
                try
                {
                    onClosed?.Invoke();
                }
                catch (Exception ex)
                {
                    logError?.Invoke($"Failed to clean up {dialogName}.", ex);
                }
                finally
                {
                    IsDialogOpen = false;
                }
            }
        }
    }
}
