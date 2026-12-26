// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.Common.Services;

public enum RunCommandSource
{
    Unspecified = 0,
    RunPage,
    Fallback,
    History,
    PathSuggestion,
}
