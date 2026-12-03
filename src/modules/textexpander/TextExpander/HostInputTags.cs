// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.InputEngine;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>What the keyboard hook makes of a keystroke, going by its <c>dwExtraInfo</c> tag.</summary>
internal enum HostInputKind
{
    /// <summary>The user typing: matched against triggers.</summary>
    Typing,

    /// <summary>
    /// Input that reaches the app and can move the caret, but isn't matched: a cancelled trigger's returned key,
    /// or a remap while remaps don't count as typing.
    /// </summary>
    Unmatched,

    /// <summary>Not the user's input: our own or a key event Keyboard Manager swallows.</summary>
    Ignored,
}

/// <summary>
/// Adapts <see cref="InputTagProtocol"/> (64-bit PTIN v2 tags) for the Text Expander hook and tests.
/// </summary>
internal static class HostInputTags
{
    /// <summary>
    /// Legacy bit set by Keyboard Manager on the input it injects (<c>CommonSharedConstants::KEYBOARDMANAGER_INJECTED_FLAG</c>).
    /// </summary>
    public const int KeyboardManagerInjected = InputTagProtocol.KeyboardManagerInjected;

    /// <summary>
    /// Legacy tag for key events Keyboard Manager injects only to swallow them again in its own hook
    /// (<c>KeyboardManagerConstants::KEYBOARDMANAGER_SUPPRESS_FLAG</c>).
    /// </summary>
    public const int KeyboardManagerSuppressed = InputTagProtocol.KeyboardManagerSuppressed;

    /// <summary>
    /// Legacy tag bypassing the runner's hotkeys (<c>PowertoyModuleIface::CENTRALIZED_KEYBOARD_HOOK_DONT_TRIGGER_FLAG</c>).
    /// </summary>
    public const int CentralizedHookDontTrigger = InputTagProtocol.CentralizedHookDontTrigger;

    /// <summary>
    /// Gets or sets a value indicating whether a Keyboard Manager remap counts as typing.
    /// Backed by the atomic <see cref="EngineOptions"/> snapshot in <see cref="Program"/>.
    /// </summary>
    public static bool AcceptRemappedInput
    {
        get => Program.CurrentOptions.AcceptRemappedInput;
        set => Program.UpdateOptions(options => options with { AcceptRemappedInput = value });
    }

    internal static IntPtr CreateSignature() => InputTagProtocol.CreateSignature();

    /// <summary>
    /// Tags the original matching key when a cancelled expansion gives it back.
    /// </summary>
    internal static IntPtr ReturnedTriggerTag(IntPtr ownSignature) => InputTagProtocol.ReturnedTriggerTag(ownSignature);

    internal static IntPtr CreateCleanupTag(IntPtr ownSignature, uint sequence) => InputTagProtocol.CreateCleanupTag(ownSignature, sequence);

    internal static bool IsCleanupTag(IntPtr extraInfo) => InputTagProtocol.IsCleanupTag(extraInfo);

    internal static IntPtr ExpiryMarkerTag(IntPtr ownSignature) => InputTagProtocol.ExpiryMarkerTag(ownSignature);

    internal static bool IsExpiryMarkerTag(IntPtr extraInfo, IntPtr ownSignature) => InputTagProtocol.IsExpiryMarkerTag(extraInfo, ownSignature);

    /// <summary>Sorts a keystroke carrying <paramref name="extraInfo"/> into typing, input that isn't matched, and input to ignore.</summary>
    /// <param name="extraInfo">The hook event's <c>dwExtraInfo</c>.</param>
    /// <param name="ownSignature">This process's own injection tag.</param>
    public static HostInputKind Classify(IntPtr extraInfo, IntPtr ownSignature)
        => Classify(extraInfo, ownSignature, AcceptRemappedInput);

    internal static HostInputKind Classify(IntPtr extraInfo, IntPtr ownSignature, bool acceptRemappedInput)
        => InputTagProtocol.Classify(extraInfo, ownSignature, acceptRemappedInput) switch
        {
            InputTagKind.Typing => HostInputKind.Typing,
            InputTagKind.Ignored => HostInputKind.Ignored,
            _ => HostInputKind.Unmatched,
        };
}
