// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Security.Cryptography;

namespace Microsoft.PowerToys.InputEngine;

/// <summary>
/// Implements the 64-bit PowerToys PTIN v2 synthetic input tag protocol (<c>dwExtraInfo</c>)
/// shared with native hooks in <c>src/common/interop/shared_constants.h</c>.
/// </summary>
public static class InputTagProtocol
{
    /// <summary>
    /// Mask covering the upper 32-bit protocol magic field.
    /// </summary>
    public const ulong MagicMask = 0xFFFFFFFF00000000UL;

    /// <summary>
    /// Upper 32-bit ASCII magic value <c>"PTIN"</c> (<c>0x5054494E</c>) identifying PowerToys PTIN v2 tags.
    /// </summary>
    public const ulong Magic = 0x5054494E00000000UL;

    /// <summary>
    /// Flag indicating Keyboard Manager single-key remapping should ignore this event.
    /// Aligns with <see cref="KeyboardManagerInjected"/> in bit 0 for backward compatibility.
    /// </summary>
    public const ulong SkipKbmSingleKey = 0x1UL;

    /// <summary>
    /// Flag indicating Keyboard Manager shortcut remapping should ignore this event.
    /// </summary>
    public const ulong SkipKbmShortcut = 0x2UL;

    /// <summary>
    /// Flag indicating the runner's centralized keyboard hook should ignore this event.
    /// </summary>
    public const ulong SkipCentralizedHook = 0x4UL;

    /// <summary>
    /// Flag indicating this synthetic event is not user typing (for example, modifier cleanup or expiry markers).
    /// </summary>
    public const ulong NotUserTyping = 0x8UL;

    /// <summary>
    /// Mask covering the 4-bit tag subtype field (bits 11..8).
    /// </summary>
    public const ulong SubtypeMask = 0xF00UL;

    /// <summary>
    /// Subtype for a cancelled expansion's returned trigger keystroke.
    /// </summary>
    public const ulong ReturnedTriggerSubtype = 0x100UL;

    /// <summary>
    /// Subtype for a synthetic modifier cleanup keystroke.
    /// </summary>
    public const ulong CleanupSubtype = 0x200UL;

    /// <summary>
    /// Subtype for an insertion-guard expiry marker keystroke.
    /// </summary>
    public const ulong ExpiryMarkerSubtype = 0x300UL;

    /// <summary>
    /// Bit offset of the 20-bit per-instance nonce field (bits 31..12).
    /// </summary>
    public const int NonceShift = 12;

    /// <summary>
    /// Mask covering the 20-bit nonce field (bits 31..12).
    /// </summary>
    public const ulong NonceMask = 0x00000000FFFFF000UL;

    /// <summary>
    /// Legacy bit set by Keyboard Manager on injected keystrokes (<c>CommonSharedConstants::KEYBOARDMANAGER_INJECTED_FLAG</c>).
    /// </summary>
    public const int KeyboardManagerInjected = 0x1;

    /// <summary>
    /// Legacy tag for keystrokes Keyboard Manager injects only to swallow in its own hook (<c>KEYBOARDMANAGER_SUPPRESS_FLAG</c>).
    /// </summary>
    public const int KeyboardManagerSuppressed = 0x111;

    /// <summary>
    /// Legacy tag bypassing the runner's centralized keyboard hook (<c>CENTRALIZED_KEYBOARD_HOOK_DONT_TRIGGER_FLAG</c>).
    /// </summary>
    public const int CentralizedHookDontTrigger = 0x110;

    private const ulong BaseSkipFlags = SkipKbmSingleKey | SkipKbmShortcut | SkipCentralizedHook;
    private const ulong NonceRange = 0xFFFFFUL;

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="extraInfo"/> carries the 64-bit PTIN v2 magic.
    /// </summary>
    /// <param name="extraInfo">The hook event's <c>dwExtraInfo</c> value.</param>
    /// <returns><see langword="true"/> if the upper 32 bits match <see cref="Magic"/>; otherwise <see langword="false"/>.</returns>
    public static bool IsPowerToysTag(IntPtr extraInfo)
    {
        return (ToRaw(extraInfo) & MagicMask) == Magic;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="extraInfo"/> is a PTIN v2 tag and has all bits in <paramref name="flag"/> set.
    /// </summary>
    /// <param name="extraInfo">The hook event's <c>dwExtraInfo</c> value.</param>
    /// <param name="flag">One or more PTIN v2 flag bits to test.</param>
    /// <returns><see langword="true"/> if <paramref name="flag"/> is non-zero, <paramref name="extraInfo"/> carries <see cref="Magic"/>, and all requested flag bits are set.</returns>
    public static bool HasFlag(IntPtr extraInfo, ulong flag)
    {
        return flag != 0 && IsPowerToysTag(extraInfo) && (ToRaw(extraInfo) & flag) == flag;
    }

    /// <summary>
    /// Generates a new per-instance 64-bit PTIN v2 injection signature with a cryptographically random non-zero 20-bit nonce
    /// and all standard skip flags set.
    /// </summary>
    /// <returns>A unique PTIN v2 signature for the calling process instance.</returns>
    public static IntPtr CreateSignature()
    {
        ulong nonce = (ulong)RandomNumberGenerator.GetInt32(1, 0x100000);
        ulong raw = Magic | (nonce << NonceShift) | BaseSkipFlags;
        return FromRaw(raw);
    }

    /// <summary>
    /// Builds the returned-trigger tag derived from <paramref name="ownSignature"/>, setting
    /// <see cref="ReturnedTriggerSubtype"/>, clearing <see cref="NotUserTyping"/>, and preserving the PTIN magic, nonce, and skip flags.
    /// </summary>
    /// <param name="ownSignature">This instance's base injection signature.</param>
    /// <returns>The derived returned-trigger tag.</returns>
    public static IntPtr ReturnedTriggerTag(IntPtr ownSignature)
    {
        ulong nonce = ToRaw(ownSignature) & NonceMask;
        ulong raw = Magic | nonce | ReturnedTriggerSubtype | BaseSkipFlags;
        return FromRaw(raw);
    }

    /// <summary>
    /// Builds a modifier-cleanup tag carrying <see cref="CleanupSubtype"/> and <see cref="NotUserTyping"/>,
    /// with a unique non-zero 20-bit sequence value encoded in the nonce bits.
    /// </summary>
    /// <param name="ownSignature">This instance's base injection signature.</param>
    /// <param name="sequence">An incrementing cleanup sequence number.</param>
    /// <returns>A PTIN v2 cleanup tag distinct for up to <c>0xFFFFF</c> consecutive sequence values.</returns>
    public static IntPtr CreateCleanupTag(IntPtr ownSignature, uint sequence)
    {
        ulong ownNonce = (ToRaw(ownSignature) & NonceMask) >> NonceShift;
        ulong uniqueNonce = ((ownNonce + sequence) % NonceRange) + 1UL;
        ulong raw = Magic | (uniqueNonce << NonceShift) | CleanupSubtype | BaseSkipFlags | NotUserTyping;
        return FromRaw(raw);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="extraInfo"/> carries the PTIN v2 magic and <see cref="CleanupSubtype"/>.
    /// </summary>
    /// <param name="extraInfo">The hook event's <c>dwExtraInfo</c> value.</param>
    /// <returns><see langword="true"/> if <paramref name="extraInfo"/> is a PTIN v2 cleanup tag; otherwise <see langword="false"/>.</returns>
    public static bool IsCleanupTag(IntPtr extraInfo)
    {
        ulong raw = ToRaw(extraInfo);
        return (raw & MagicMask) == Magic && (raw & SubtypeMask) == CleanupSubtype;
    }

    /// <summary>
    /// Builds the expiry-marker tag derived from <paramref name="ownSignature"/>, setting
    /// <see cref="ExpiryMarkerSubtype"/> and <see cref="NotUserTyping"/> while preserving the PTIN magic, nonce, and skip flags.
    /// </summary>
    /// <param name="ownSignature">This instance's base injection signature.</param>
    /// <returns>The derived expiry-marker tag.</returns>
    public static IntPtr ExpiryMarkerTag(IntPtr ownSignature)
    {
        ulong nonce = ToRaw(ownSignature) & NonceMask;
        ulong raw = Magic | nonce | ExpiryMarkerSubtype | BaseSkipFlags | NotUserTyping;
        return FromRaw(raw);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="extraInfo"/> matches the expiry-marker tag derived from <paramref name="ownSignature"/>.
    /// </summary>
    /// <param name="extraInfo">The hook event's <c>dwExtraInfo</c> value.</param>
    /// <param name="ownSignature">This instance's base injection signature.</param>
    /// <returns><see langword="true"/> if <paramref name="extraInfo"/> is this instance's expiry-marker tag; otherwise <see langword="false"/>.</returns>
    public static bool IsExpiryMarkerTag(IntPtr extraInfo, IntPtr ownSignature)
    {
        return IsPowerToysTag(extraInfo) && IsPowerToysTag(ownSignature) && extraInfo == ExpiryMarkerTag(ownSignature);
    }

    /// <summary>
    /// Classifies a keyboard hook event's <paramref name="extraInfo"/> into <see cref="InputTagKind.Typing"/>,
    /// <see cref="InputTagKind.Ignored"/>, or <see cref="InputTagKind.Unmatched"/>.
    /// </summary>
    /// <param name="extraInfo">The hook event's <c>dwExtraInfo</c> value.</param>
    /// <param name="ownSignature">This instance's base injection signature.</param>
    /// <param name="acceptRemappedInput">Whether Keyboard Manager remapped keystrokes should be treated as user typing.</param>
    /// <returns>The classification of the keystroke.</returns>
    public static InputTagKind Classify(IntPtr extraInfo, IntPtr ownSignature, bool acceptRemappedInput)
    {
        if (extraInfo == IntPtr.Zero)
        {
            return InputTagKind.Typing;
        }

        if (extraInfo == ownSignature || IsExpiryMarkerTag(extraInfo, ownSignature))
        {
            return InputTagKind.Ignored;
        }

        if (extraInfo == new IntPtr(KeyboardManagerSuppressed))
        {
            return InputTagKind.Ignored;
        }

        if (extraInfo == ReturnedTriggerTag(ownSignature))
        {
            return InputTagKind.Unmatched;
        }

        if (IsPowerToysTag(extraInfo) && HasFlag(extraInfo, NotUserTyping))
        {
            return InputTagKind.Unmatched;
        }

        if (extraInfo == new IntPtr(CentralizedHookDontTrigger))
        {
            return InputTagKind.Typing;
        }

        if (!acceptRemappedInput && (extraInfo.ToInt64() & KeyboardManagerInjected) != 0)
        {
            return InputTagKind.Unmatched;
        }

        return InputTagKind.Typing;
    }

    private static ulong ToRaw(IntPtr value)
    {
        return unchecked((ulong)value.ToInt64());
    }

    private static IntPtr FromRaw(ulong value)
    {
        return new IntPtr(unchecked((long)value));
    }
}
