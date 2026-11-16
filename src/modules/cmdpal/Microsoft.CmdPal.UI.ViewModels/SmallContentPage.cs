// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;

namespace Microsoft.CmdPal.UI.ViewModels;

internal sealed partial class SmallContentPage(IContent content) : Microsoft.CommandPalette.Extensions.Toolkit.ContentPage
{
    public override IContent[] GetContent() => [content];
}
