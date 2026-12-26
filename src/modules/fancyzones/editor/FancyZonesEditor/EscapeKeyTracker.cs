// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace FancyZonesEditor
{
    internal sealed class EscapeKeyTracker
    {
        private EscapeKeyDownContext _keyDownContext;

        internal enum EscapeKeyAction
        {
            None,
            HideDialog,
            CloseWindow,
        }

        private enum EscapeKeyDownContext
        {
            None,
            DialogOpen,
            WindowOpen,
        }

        internal void Reset()
        {
            _keyDownContext = EscapeKeyDownContext.None;
        }

        internal void OnEscapeKeyDown(bool isDialogOpen, bool isRepeat, bool isHandled)
        {
            if (isRepeat)
            {
                return;
            }

            if (isHandled)
            {
                _keyDownContext = EscapeKeyDownContext.None;
                return;
            }

            _keyDownContext = isDialogOpen
                ? EscapeKeyDownContext.DialogOpen
                : EscapeKeyDownContext.WindowOpen;
        }

        internal EscapeKeyAction OnEscapeKeyUp(bool isDialogOpen)
        {
            EscapeKeyDownContext keyDownContext = _keyDownContext;
            _keyDownContext = EscapeKeyDownContext.None;

            if (keyDownContext == EscapeKeyDownContext.DialogOpen)
            {
                return isDialogOpen ? EscapeKeyAction.HideDialog : EscapeKeyAction.None;
            }

            if (keyDownContext == EscapeKeyDownContext.WindowOpen)
            {
                return isDialogOpen ? EscapeKeyAction.None : EscapeKeyAction.CloseWindow;
            }

            return EscapeKeyAction.None;
        }
    }
}
