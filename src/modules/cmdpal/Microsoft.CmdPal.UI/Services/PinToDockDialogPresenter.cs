// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.UI.ViewModels.Messages;

namespace Microsoft.CmdPal.UI.Services;

internal static class PinToDockDialogPresenter
{
    internal static async Task ShowAsync(IHostWindow? host, IMessenger messenger, Func<Task<PinToDockMessage?>> requestPinAsync)
    {
        if (host is null)
        {
            return;
        }

        // A Dock or tray flyout can request the dialog while the palette is cloaked.
        if (!host.IsVisibleToUser)
        {
            messenger.Send(new ShowWindowMessage(IntPtr.Zero));
        }

        if (host.IsVisibleToUser && await requestPinAsync() is { } pin)
        {
            messenger.Send(pin);
        }
    }
}
