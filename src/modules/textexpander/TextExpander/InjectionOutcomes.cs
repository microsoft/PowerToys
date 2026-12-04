// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.TextExpander;

/// <summary>How the clipboard was opened for a paste or restore.</summary>
internal enum ClipboardOpen
{
    /// <summary>Not opened at all.</summary>
    Failed,

    /// <summary>Opened against our own window, so it may be written to.</summary>
    Owned,
}

/// <summary>What became of an attempted paste, and what the caller still owes.</summary>
internal enum PasteOutcome
{
    /// <summary>The text is in the target. Nothing further to do.</summary>
    Pasted,

    /// <summary>Nothing was sent and the trigger is still on screen. Type it instead.</summary>
    RefusedBeforeErase,

    /// <summary>
    /// Focus left the window the trigger was typed into, the window can't be driven (an elevated window), or a key
    /// press or click may have moved the caret; nothing was or may be sent.
    /// </summary>
    TargetLost,

    /// <summary>
    /// The trigger was erased but the input sequence did not complete. Stop: retrying could
    /// compound a partial paste or a stuck key.
    /// </summary>
    FailedAfterErase,
}
