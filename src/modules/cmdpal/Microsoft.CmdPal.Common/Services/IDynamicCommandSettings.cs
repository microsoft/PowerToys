// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;

namespace Microsoft.CmdPal.Common.Services;

/// <summary>
/// Lets built-in providers refresh cached settings content when the user returns to the page.
/// </summary>
public interface IDynamicCommandSettings : ICommandSettings
{
    bool RefreshOnOpen { get; }
}
