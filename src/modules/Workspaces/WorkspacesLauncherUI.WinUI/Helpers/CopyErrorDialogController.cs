// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading.Tasks;

namespace WorkspacesLauncherUI.Helpers
{
    internal sealed class CopyErrorDialogController
    {
        private Action _hideCurrent;

        internal bool IsOpen { get; private set; }

        internal async Task<bool> TryShowAsync(
            bool canShow,
            Func<(Func<Task> ShowAsync, Action Hide)> createDialog,
            Action<Exception> onError = null)
        {
            ArgumentNullException.ThrowIfNull(createDialog);

            if (!canShow || IsOpen)
            {
                return false;
            }

            IsOpen = true;
            Action hide = null;
            try
            {
                var dialog = createDialog();
                hide = dialog.Hide;
                _hideCurrent = hide;
                await dialog.ShowAsync();
                return true;
            }
            catch (Exception exception)
            {
                onError?.Invoke(exception);
                return false;
            }
            finally
            {
                if (hide != null && ReferenceEquals(_hideCurrent, hide))
                {
                    _hideCurrent = null;
                }

                IsOpen = false;
            }
        }

        internal void HideIfOpen(Action<Exception> onError = null)
        {
            var hide = _hideCurrent;
            _hideCurrent = null;
            if (hide == null)
            {
                return;
            }

            try
            {
                hide();
            }
            catch (Exception exception)
            {
                onError?.Invoke(exception);
            }
        }
    }
}
