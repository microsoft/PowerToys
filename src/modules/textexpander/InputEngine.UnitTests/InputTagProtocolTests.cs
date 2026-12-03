// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.InputEngine.UnitTests;

[TestClass]
public sealed class InputTagProtocolTests
{
    private const long MouseButtonLockTag = 0x57494E4D;

    [TestMethod]
    public void CreateSignatureSetsPtinMagicNonZeroNonceAndSkipFlags()
    {
        for (int i = 0; i < 64; i++)
        {
            IntPtr sig = InputTagProtocol.CreateSignature();
            ulong raw = unchecked((ulong)sig.ToInt64());

            Assert.IsTrue(InputTagProtocol.IsPowerToysTag(sig));
            Assert.AreEqual(InputTagProtocol.Magic, raw & InputTagProtocol.MagicMask);
            Assert.AreNotEqual(0UL, raw & InputTagProtocol.NonceMask, "Signature nonce must be non-zero.");
            Assert.AreEqual(0UL, raw & InputTagProtocol.SubtypeMask, "Base signature must have zero subtype.");

            Assert.IsTrue(InputTagProtocol.HasFlag(sig, InputTagProtocol.SkipKbmSingleKey));
            Assert.IsTrue(InputTagProtocol.HasFlag(sig, InputTagProtocol.SkipKbmShortcut));
            Assert.IsTrue(InputTagProtocol.HasFlag(sig, InputTagProtocol.SkipCentralizedHook));
            Assert.IsFalse(InputTagProtocol.HasFlag(sig, InputTagProtocol.NotUserTyping));
            Assert.AreEqual(InputTagProtocol.KeyboardManagerInjected, sig.ToInt64() & InputTagProtocol.KeyboardManagerInjected);
        }
    }

    [TestMethod]
    public void MouseButtonLockTagDoesNotCollideWithPtinProtocol()
    {
        IntPtr own = InputTagProtocol.CreateSignature();
        IntPtr mouseButtonLock = new(MouseButtonLockTag);

        Assert.IsFalse(InputTagProtocol.IsPowerToysTag(mouseButtonLock));
        Assert.IsFalse(InputTagProtocol.HasFlag(mouseButtonLock, InputTagProtocol.SkipKbmSingleKey));
        Assert.IsFalse(InputTagProtocol.HasFlag(mouseButtonLock, InputTagProtocol.SkipKbmShortcut));
        Assert.IsFalse(InputTagProtocol.HasFlag(mouseButtonLock, InputTagProtocol.SkipCentralizedHook));
        Assert.IsFalse(InputTagProtocol.HasFlag(mouseButtonLock, InputTagProtocol.NotUserTyping));
        Assert.IsFalse(InputTagProtocol.IsCleanupTag(mouseButtonLock));
        Assert.IsFalse(InputTagProtocol.IsExpiryMarkerTag(mouseButtonLock, own));

        // 0x57494E4D has bit 0 set, so it follows legacy remapped-input rules without ever being mistaken for PTIN.
        Assert.AreEqual(InputTagKind.Typing, InputTagProtocol.Classify(mouseButtonLock, own, acceptRemappedInput: true));
        Assert.AreEqual(InputTagKind.Unmatched, InputTagProtocol.Classify(mouseButtonLock, own, acceptRemappedInput: false));
    }

    [TestMethod]
    public void HasFlagRequiresPtinMagicAndNonZeroFlag()
    {
        IntPtr own = InputTagProtocol.CreateSignature();

        Assert.IsFalse(InputTagProtocol.HasFlag(own, 0UL));
        Assert.IsTrue(InputTagProtocol.HasFlag(own, InputTagProtocol.SkipKbmSingleKey | InputTagProtocol.SkipKbmShortcut | InputTagProtocol.SkipCentralizedHook));
        Assert.IsFalse(InputTagProtocol.HasFlag(own, InputTagProtocol.SkipKbmSingleKey | InputTagProtocol.NotUserTyping));

        Assert.IsFalse(InputTagProtocol.HasFlag(new IntPtr(InputTagProtocol.KeyboardManagerInjected), InputTagProtocol.SkipKbmSingleKey));
        Assert.IsFalse(InputTagProtocol.HasFlag(new IntPtr(0x11), InputTagProtocol.SkipKbmSingleKey));
        Assert.IsFalse(InputTagProtocol.HasFlag(new IntPtr(0x101), InputTagProtocol.SkipKbmSingleKey));
        Assert.IsFalse(InputTagProtocol.HasFlag(new IntPtr(InputTagProtocol.CentralizedHookDontTrigger), InputTagProtocol.SkipCentralizedHook));
        Assert.IsFalse(InputTagProtocol.HasFlag(new IntPtr(InputTagProtocol.KeyboardManagerSuppressed), InputTagProtocol.SkipKbmSingleKey));
        Assert.IsFalse(InputTagProtocol.HasFlag(IntPtr.Zero, InputTagProtocol.SkipKbmSingleKey));
    }

    [TestMethod]
    public void ReturnedTriggerTagPreservesNonceClearsNotUserTypingAndSetsSubtype()
    {
        IntPtr own = InputTagProtocol.CreateSignature();
        IntPtr returned = InputTagProtocol.ReturnedTriggerTag(own);
        ulong ownRaw = unchecked((ulong)own.ToInt64());
        ulong returnedRaw = unchecked((ulong)returned.ToInt64());

        Assert.AreNotEqual(own, returned);
        Assert.IsTrue(InputTagProtocol.IsPowerToysTag(returned));
        Assert.AreEqual(ownRaw & InputTagProtocol.NonceMask, returnedRaw & InputTagProtocol.NonceMask);
        Assert.AreEqual(InputTagProtocol.ReturnedTriggerSubtype, returnedRaw & InputTagProtocol.SubtypeMask);
        Assert.IsTrue(InputTagProtocol.HasFlag(returned, InputTagProtocol.SkipKbmSingleKey));
        Assert.IsTrue(InputTagProtocol.HasFlag(returned, InputTagProtocol.SkipKbmShortcut));
        Assert.IsTrue(InputTagProtocol.HasFlag(returned, InputTagProtocol.SkipCentralizedHook));
        Assert.IsFalse(InputTagProtocol.HasFlag(returned, InputTagProtocol.NotUserTyping));
        Assert.IsFalse(InputTagProtocol.IsCleanupTag(returned));
        Assert.IsFalse(InputTagProtocol.IsExpiryMarkerTag(returned, own));
    }

    [TestMethod]
    public void CreateCleanupTagSetsSubtypeNotUserTypingAndUniqueNonZeroNonces()
    {
        IntPtr own = InputTagProtocol.CreateSignature();
        uint[] sequences = [0U, 1U, 2U, 3U, 0xFFFFEU];
        var seen = new HashSet<IntPtr>();

        foreach (uint seq in sequences)
        {
            IntPtr tag = InputTagProtocol.CreateCleanupTag(own, seq);
            ulong raw = unchecked((ulong)tag.ToInt64());

            Assert.IsTrue(InputTagProtocol.IsPowerToysTag(tag));
            Assert.IsTrue(InputTagProtocol.IsCleanupTag(tag));
            Assert.AreEqual(InputTagProtocol.CleanupSubtype, raw & InputTagProtocol.SubtypeMask);
            Assert.AreNotEqual(0UL, raw & InputTagProtocol.NonceMask, $"Sequence {seq} must produce a non-zero nonce.");
            Assert.IsTrue(InputTagProtocol.HasFlag(tag, InputTagProtocol.SkipKbmSingleKey));
            Assert.IsTrue(InputTagProtocol.HasFlag(tag, InputTagProtocol.SkipKbmShortcut));
            Assert.IsTrue(InputTagProtocol.HasFlag(tag, InputTagProtocol.SkipCentralizedHook));
            Assert.IsTrue(InputTagProtocol.HasFlag(tag, InputTagProtocol.NotUserTyping));
            Assert.IsFalse(InputTagProtocol.IsExpiryMarkerTag(tag, own));
            Assert.IsTrue(seen.Add(tag), $"Sequence {seq} produced a duplicate cleanup tag.");
        }

        // Sequence wrap-around past the 20-bit nonce range still produces a valid non-zero cleanup tag.
        IntPtr wrapped = InputTagProtocol.CreateCleanupTag(own, 0x100000U);
        Assert.IsTrue(InputTagProtocol.IsCleanupTag(wrapped));
        Assert.AreNotEqual(0UL, unchecked((ulong)wrapped.ToInt64()) & InputTagProtocol.NonceMask);

        // Non-PTIN tags carrying the cleanup subtype bits must not be treated as cleanup tags.
        Assert.IsFalse(InputTagProtocol.IsCleanupTag(new IntPtr((long)InputTagProtocol.CleanupSubtype)));
        Assert.IsFalse(InputTagProtocol.IsCleanupTag(IntPtr.Zero));
        Assert.IsFalse(InputTagProtocol.IsCleanupTag(own));
    }

    [TestMethod]
    public void ExpiryMarkerTagPreservesNonceSetsNotUserTypingAndMatchesOnlyOwnSignature()
    {
        IntPtr own = InputTagProtocol.CreateSignature();
        IntPtr other = InputTagProtocol.CreateSignature();
        while (other == own)
        {
            other = InputTagProtocol.CreateSignature();
        }

        IntPtr ownExpiry = InputTagProtocol.ExpiryMarkerTag(own);
        IntPtr otherExpiry = InputTagProtocol.ExpiryMarkerTag(other);
        ulong ownRaw = unchecked((ulong)own.ToInt64());
        ulong expiryRaw = unchecked((ulong)ownExpiry.ToInt64());

        Assert.IsTrue(InputTagProtocol.IsPowerToysTag(ownExpiry));
        Assert.AreEqual(ownRaw & InputTagProtocol.NonceMask, expiryRaw & InputTagProtocol.NonceMask);
        Assert.AreEqual(InputTagProtocol.ExpiryMarkerSubtype, expiryRaw & InputTagProtocol.SubtypeMask);
        Assert.IsTrue(InputTagProtocol.HasFlag(ownExpiry, InputTagProtocol.SkipKbmSingleKey));
        Assert.IsTrue(InputTagProtocol.HasFlag(ownExpiry, InputTagProtocol.SkipKbmShortcut));
        Assert.IsTrue(InputTagProtocol.HasFlag(ownExpiry, InputTagProtocol.SkipCentralizedHook));
        Assert.IsTrue(InputTagProtocol.HasFlag(ownExpiry, InputTagProtocol.NotUserTyping));
        Assert.IsFalse(InputTagProtocol.IsCleanupTag(ownExpiry));

        Assert.IsTrue(InputTagProtocol.IsExpiryMarkerTag(ownExpiry, own));
        Assert.IsFalse(InputTagProtocol.IsExpiryMarkerTag(otherExpiry, own));
        Assert.IsFalse(InputTagProtocol.IsExpiryMarkerTag(own, own));
        Assert.IsFalse(InputTagProtocol.IsExpiryMarkerTag(IntPtr.Zero, own));
        Assert.IsFalse(InputTagProtocol.IsExpiryMarkerTag(ownExpiry, IntPtr.Zero));
    }

    [TestMethod]
    public void ClassifyCoversFullTagMatrix()
    {
        IntPtr own = InputTagProtocol.CreateSignature();
        IntPtr other = InputTagProtocol.CreateSignature();
        while (other == own)
        {
            other = InputTagProtocol.CreateSignature();
        }

        IntPtr genericNotUserTyping = new(unchecked((long)(InputTagProtocol.Magic | (0x42UL << InputTagProtocol.NonceShift) | InputTagProtocol.NotUserTyping)));

        (IntPtr Tag, InputTagKind AcceptRemaps, InputTagKind RejectRemaps, string Label)[] cases =
        [
            (IntPtr.Zero, InputTagKind.Typing, InputTagKind.Typing, "Zero"),
            (own, InputTagKind.Ignored, InputTagKind.Ignored, "OwnSignature"),
            (InputTagProtocol.ExpiryMarkerTag(own), InputTagKind.Ignored, InputTagKind.Ignored, "OwnExpiryMarker"),
            (new IntPtr(InputTagProtocol.KeyboardManagerSuppressed), InputTagKind.Ignored, InputTagKind.Ignored, "KbmSuppressed"),
            (InputTagProtocol.ReturnedTriggerTag(own), InputTagKind.Unmatched, InputTagKind.Unmatched, "OwnReturnedTrigger"),
            (InputTagProtocol.CreateCleanupTag(own, 1), InputTagKind.Unmatched, InputTagKind.Unmatched, "OwnCleanupTag"),
            (InputTagProtocol.ExpiryMarkerTag(other), InputTagKind.Unmatched, InputTagKind.Unmatched, "OtherProcessExpiryMarker"),
            (genericNotUserTyping, InputTagKind.Unmatched, InputTagKind.Unmatched, "GenericPtinNotUserTyping"),
            (new IntPtr(InputTagProtocol.CentralizedHookDontTrigger), InputTagKind.Typing, InputTagKind.Typing, "CentralizedHookDontTrigger"),
            (new IntPtr(InputTagProtocol.KeyboardManagerInjected), InputTagKind.Typing, InputTagKind.Unmatched, "KbmInjectedBit"),
            (new IntPtr(0x11), InputTagKind.Typing, InputTagKind.Unmatched, "KbmSingleKeyRemap"),
            (new IntPtr(0x101), InputTagKind.Typing, InputTagKind.Unmatched, "KbmShortcutRemap"),
            (new IntPtr(MouseButtonLockTag), InputTagKind.Typing, InputTagKind.Unmatched, "MouseButtonLock"),
            (new IntPtr(0x42), InputTagKind.Typing, InputTagKind.Typing, "EvenThirdPartyTag"),
        ];

        foreach ((IntPtr tag, InputTagKind acceptRemaps, InputTagKind rejectRemaps, string label) in cases)
        {
            Assert.AreEqual(acceptRemaps, InputTagProtocol.Classify(tag, own, acceptRemappedInput: true), $"{label} (acceptRemappedInput=true)");
            Assert.AreEqual(rejectRemaps, InputTagProtocol.Classify(tag, own, acceptRemappedInput: false), $"{label} (acceptRemappedInput=false)");
        }
    }
}
