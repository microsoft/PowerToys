// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.TextExpander;

/// <summary>The outcome of handing the user's clipboard back after a paste.</summary>
internal enum ClipboardRestore
{
    /// <summary>Everything went back.</summary>
    Restored,

    /// <summary>Someone else wrote to the clipboard after our paste, so their copy stays and nothing was touched.</summary>
    Superseded,

    /// <summary>The clipboard couldn't be opened or not everything could be written back.</summary>
    Failed,
}
