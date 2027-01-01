// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.Ext.TimeDate.Pages;

internal abstract partial class TimeDateSearchPage : DynamicListPage, IPresentationLifecycle
{
    // Even the first visible visit may follow an earlier, hidden fetch.
    public void OnPresentationStarted(Guid presentationId, IPresentationContext? context)
    {
        RaiseItemsChanged(-2);
    }

    public void OnPresentationEnded(Guid presentationId)
    {
    }

    public override void UpdateSearchText(string oldSearch, string newSearch)
    {
        SetSearchNoUpdate(newSearch);
        RaiseItemsChanged(-2);
    }
}
