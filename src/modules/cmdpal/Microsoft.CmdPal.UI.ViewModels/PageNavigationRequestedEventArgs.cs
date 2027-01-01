// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.ViewModels;

public sealed class PageNavigationRequestedEventArgs(
    PageViewModel page,
    bool withAnimation,
    bool transientPage,
    CancellationToken cancellationToken) : EventArgs
{
    public PageViewModel Page { get; } = page;

    public bool WithAnimation { get; } = withAnimation;

    public CancellationToken CancellationToken { get; } = cancellationToken;

    public bool TransientPage { get; } = transientPage;

    internal bool IsActivationDeferred { get; private set; }

    /// <summary>
    /// Keeps the outgoing page active while the frame waits for the destination.
    /// The frame must either activate the page or discard it.
    /// </summary>
    public void DeferActivation()
    {
        Page.SuspendForNavigation();
        IsActivationDeferred = true;
    }
}
