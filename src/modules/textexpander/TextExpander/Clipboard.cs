// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Minimal clipboard access for the paste-based injection path. Every operation retries briefly, and the
/// user's clipboard is borrowed and given back exactly: snapshot capture and text publication happen inside
/// one owned <c>OpenClipboard</c> critical section, and anything that cannot be reproduced makes the borrow refuse.
/// </summary>
internal static class Clipboard
{
    private const int OpenAttempts = 10;
    private const int OpenRetryDelayMs = 20;

    /// <summary>How many times <see cref="Restore(ClipboardSnapshot, uint)"/> tries to open the clipboard (~600 ms budget).</summary>
    internal const int RestoreAttempts = 30;

    /// <summary>Pause between restore open attempts, to let whoever holds the clipboard let go.</summary>
    internal const int RestoreRetryDelayMs = 20;

    /// <summary>
    /// Refuse to take over a clipboard larger than this rather than destroy contents we cannot
    /// put back. The expansion still happens, just by typing instead of pasting.
    /// </summary>
    private const long MaxSnapshotBytes = 32L * 1024 * 1024;

    private static readonly Dictionary<string, uint> RegisteredFormats = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets the window that owns the clipboard while we hold it: Program's hidden message window on the
    /// message-pump thread, because the owner receives WM_DESTROYCLIPBOARD and a non-pumping window would stall
    /// the next app that copies. Write and restore paths require a valid owner window and never fall back to an
    /// unowned open.
    /// </summary>
    public static IntPtr OwnerWindow { get; set; } = IntPtr.Zero;

    /// <summary>
    /// Gets the clipboard's change counter. Incremented by any process writing to the clipboard, so a
    /// difference across a borrow means somebody else owns what is there now.
    /// </summary>
    public static uint SequenceNumber => Native.GetClipboardSequenceNumber();

    /// <summary>
    /// Gets a value indicating whether our window still owns the clipboard, as it does after our own write: only someone
    /// emptying the clipboard to write to it changes its owner. Readable without opening the clipboard.
    /// </summary>
    public static bool IsOurs => OwnerWindow != IntPtr.Zero && Native.GetClipboardOwner() == OwnerWindow;

    /// <summary>Reads the clipboard's Unicode text, or null when it holds something else.</summary>
    public static string? GetText()
    {
        if (!Native.IsClipboardFormatAvailable(ClipboardFormats.CF_UNICODETEXT))
        {
            return null;
        }

        if (!TryOpenForRead())
        {
            return null;
        }

        try
        {
            IntPtr handle = Native.GetClipboardData(ClipboardFormats.CF_UNICODETEXT);
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            IntPtr pointer = Native.GlobalLock(handle);
            if (pointer == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                // No further than the block: an app can leave out the terminator.
                return ClipboardFormats.ReadUnicodeText(pointer, (nuint)Native.GlobalSize(handle));
            }
            finally
            {
                Native.GlobalUnlock(handle);
            }
        }
        finally
        {
            Native.CloseClipboard();
        }
    }

    /// <summary>
    /// Captures the user's clipboard and publishes <paramref name="text"/> inside one owned <c>OpenClipboard</c>
    /// critical section, together with the history/cloud exclusion formats (see <see cref="ClipboardPrivacy"/>).
    /// Returns <see langword="false"/> without modifying the clipboard when it cannot be opened with
    /// <see cref="OwnerWindow"/> or cannot be fully captured; if <c>SetClipboardData</c> fails after emptying,
    /// the captured snapshot is rolled back in-place before closing the clipboard.
    /// </summary>
    public static bool BorrowForText(string text, out ClipboardSnapshot? snapshot)
    {
        ArgumentNullException.ThrowIfNull(text);

        snapshot = null;
        if (text.Contains('\0'))
        {
            return false;
        }

        if (OwnerWindow == IntPtr.Zero)
        {
            InjectionDiagnostics.RecordClipboardOpen(ClipboardOpen.Failed);
            return false;
        }

        IntPtr textHandle = AllocateUnicodeText(text);
        if (textHandle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return BorrowForTextCore(
                text,
                TryOpenOwned,
                () => PlanCapture() is { } plan ? Capture(plan, ReadFormat) : null,
                Native.EmptyClipboard,
                () =>
                {
                    // Published before the text, so there is no window in which the content is on the
                    // clipboard without the markings that say not to keep it.
                    PublishPrivacyExclusions();
                    if (Native.SetClipboardData(ClipboardFormats.CF_UNICODETEXT, textHandle) == IntPtr.Zero)
                    {
                        return false;
                    }

                    // The clipboard now owns textHandle.
                    textHandle = IntPtr.Zero;
                    return true;
                },
                static captured => _ = RestoreOpened(captured),
                static () => _ = Native.CloseClipboard(),
                out snapshot);
        }
        finally
        {
            if (textHandle != IntPtr.Zero)
            {
                _ = Native.GlobalFree(textHandle);
            }
        }
    }

    /// <summary>
    /// Single-lock borrow flow behind <see cref="BorrowForText"/>, with callbacks injected for unit tests.
    /// </summary>
    internal static bool BorrowForTextCore(
        string text,
        Func<bool> open,
        Func<ClipboardSnapshot?> capture,
        Func<bool> empty,
        Func<bool> writeText,
        Action<ClipboardSnapshot> rollback,
        Action close,
        out ClipboardSnapshot? snapshot)
    {
        snapshot = null;
        if (text.Contains('\0') || !open())
        {
            return false;
        }

        try
        {
            ClipboardSnapshot? captured = capture();
            if (captured is null)
            {
                return false;
            }

            if (!empty())
            {
                captured.Dispose();
                return false;
            }

            if (!writeText())
            {
                rollback(captured);
                captured.Dispose();
                return false;
            }

            snapshot = captured;
            return true;
        }
        finally
        {
            close();
        }
    }

    /// <summary>
    /// True while <paramref name="targetWindow"/>'s own process holds the clipboard open, as it does while
    /// reading a paste. Only the target's process counts: clipboard listeners also open the clipboard after
    /// our write, and mistaking one for the target would restore before the paste landed.
    /// </summary>
    public static bool IsOpenByTarget(IntPtr targetWindow)
    {
        if (targetWindow == IntPtr.Zero)
        {
            return false;
        }

        IntPtr open = Native.GetOpenClipboardWindow();

        // Zero means nobody has it open, or somebody opened it with a null owner — which cannot
        // be attributed to anyone, so it is treated as not-the-target and the full settle is paid.
        if (open == IntPtr.Zero || open == OwnerWindow)
        {
            return false;
        }

        _ = Native.GetWindowThreadProcessId(open, out uint openProcess);
        _ = Native.GetWindowThreadProcessId(targetWindow, out uint targetProcess);
        return openProcess != 0 && openProcess == targetProcess;
    }

    /// <summary>
    /// Copies each of <paramref name="plan"/>'s formats with <paramref name="read"/>, which is told how many bytes may
    /// still be copied, up to 32 MB in all. Null when one can't be, with what was copied before it zeroed, as when a
    /// snapshot is dropped: it's the user's clipboard.
    /// </summary>
    internal static ClipboardSnapshot? Capture(IReadOnlyList<uint> plan, Func<uint, long, byte[]?> read)
    {
        var entries = new List<ClipboardEntry>(plan.Count);
        long remaining = MaxSnapshotBytes;
        foreach (uint format in plan)
        {
            byte[]? bytes = read(format, remaining);
            if (bytes is null)
            {
                new ClipboardSnapshot(entries).Dispose();
                return null;
            }

            remaining -= bytes.Length;
            entries.Add(new ClipboardEntry(format, bytes));
        }

        return new ClipboardSnapshot(entries);
    }

    /// <summary>
    /// Puts a snapshot back, emptying the clipboard when the snapshot is empty. Every format goes back, including
    /// exclusion formats, so protected content stays protected; content without any is marked with them (see
    /// <see cref="ClipboardPrivacy.ShouldMarkRestore"/>). Verifies <see cref="SequenceNumber"/> still equals
    /// <paramref name="expectedSequence"/> before retrying and again after opening the clipboard, before emptying it,
    /// so a copy someone else made in the meantime is never overwritten.
    /// </summary>
    public static ClipboardRestore Restore(ClipboardSnapshot snapshot, uint expectedSequence)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (SequenceNumber != expectedSequence)
        {
            return ClipboardRestore.Superseded;
        }

        if (OwnerWindow == IntPtr.Zero)
        {
            InjectionDiagnostics.RecordClipboardOpen(ClipboardOpen.Failed);
            return ClipboardRestore.Failed;
        }

        bool opened = false;
        ClipboardRestore result = RestoreCore(
            expectedSequence,
            () => SequenceNumber,
            () =>
            {
                if (!Native.OpenClipboard(OwnerWindow))
                {
                    return false;
                }

                opened = true;
                InjectionDiagnostics.RecordClipboardOpen(ClipboardOpen.Owned);
                return true;
            },
            () => RestoreOpened(snapshot),
            static () => _ = Native.CloseClipboard(),
            Thread.Sleep,
            RestoreAttempts,
            RestoreRetryDelayMs);

        if (!opened && result == ClipboardRestore.Failed)
        {
            InjectionDiagnostics.RecordClipboardOpen(ClipboardOpen.Failed);
        }

        return result;
    }

    /// <summary>
    /// Single-layer retry loop behind <see cref="Restore(ClipboardSnapshot, uint)"/>, with callbacks injected for unit tests.
    /// </summary>
    internal static ClipboardRestore RestoreCore(
        uint expectedSequence,
        Func<uint> sequence,
        Func<bool> open,
        Func<bool> write,
        Action close,
        Action<int> sleep,
        int attempts,
        int retryDelayMs)
    {
        if (sequence() != expectedSequence)
        {
            return ClipboardRestore.Superseded;
        }

        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (attempt > 0)
            {
                if (retryDelayMs > 0)
                {
                    sleep(retryDelayMs);
                }

                if (sequence() != expectedSequence)
                {
                    return ClipboardRestore.Superseded;
                }
            }

            if (!open())
            {
                continue;
            }

            try
            {
                if (sequence() != expectedSequence)
                {
                    return ClipboardRestore.Superseded;
                }

                return write() ? ClipboardRestore.Restored : ClipboardRestore.Failed;
            }
            finally
            {
                close();
            }
        }

        return ClipboardRestore.Failed;
    }

    private static bool TryOpenOwned()
    {
        if (OwnerWindow == IntPtr.Zero)
        {
            InjectionDiagnostics.RecordClipboardOpen(ClipboardOpen.Failed);
            return false;
        }

        for (int attempt = 0; attempt < OpenAttempts; attempt++)
        {
            if (Native.OpenClipboard(OwnerWindow))
            {
                InjectionDiagnostics.RecordClipboardOpen(ClipboardOpen.Owned);
                return true;
            }

            if (attempt + 1 < OpenAttempts)
            {
                Thread.Sleep(OpenRetryDelayMs);
            }
        }

        InjectionDiagnostics.RecordClipboardOpen(ClipboardOpen.Failed);
        return false;
    }

    private static bool TryOpenForRead()
    {
        for (int attempt = 0; attempt < OpenAttempts; attempt++)
        {
            if (Native.OpenClipboard(OwnerWindow) || (OwnerWindow != IntPtr.Zero && Native.OpenClipboard(IntPtr.Zero)))
            {
                return true;
            }

            if (attempt + 1 < OpenAttempts)
            {
                Thread.Sleep(OpenRetryDelayMs);
            }
        }

        return false;
    }

    private static unsafe IntPtr AllocateUnicodeText(string text)
    {
        ulong byteCount = ((ulong)text.Length + 1UL) * sizeof(char);
        if (byteCount > int.MaxValue)
        {
            return IntPtr.Zero;
        }

        IntPtr handle = Native.GlobalAlloc(Native.GMEM_MOVEABLE, checked((UIntPtr)byteCount));
        if (handle == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        IntPtr pointer = Native.GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            _ = Native.GlobalFree(handle);
            return IntPtr.Zero;
        }

        try
        {
            var destination = new Span<char>((void*)pointer, text.Length + 1);
            text.AsSpan().CopyTo(destination);
            destination[text.Length] = '\0';
        }
        finally
        {
            _ = Native.GlobalUnlock(handle);
        }

        return handle;
    }

    private static bool RestoreOpened(ClipboardSnapshot snapshot)
    {
        if (!Native.EmptyClipboard())
        {
            return false;
        }

        if (ClipboardPrivacy.ShouldMarkRestore(snapshot.Entries, RegisteredFormat))
        {
            PublishPrivacyExclusions();
        }

        bool allPublished = true;
        foreach (ClipboardEntry entry in snapshot.Entries)
        {
            // One format failing must not abandon the rest: restoring an image without its
            // accompanying metadata beats restoring nothing at all.
            if (!Publish(entry.Format, entry.Data))
            {
                allPublished = false;
            }
        }

        return allPublished;
    }

    /// <summary>
    /// Marks the already-open clipboard as content that history and cloud sync should skip. Best-effort:
    /// a format that won't register or publish doesn't abandon the expansion.
    /// </summary>
    private static void PublishPrivacyExclusions()
    {
        foreach (string name in ClipboardPrivacy.FormatNames)
        {
            uint format = RegisteredFormat(name);
            if (format != 0)
            {
                _ = Publish(format, ClipboardPrivacy.DenyPayload());
            }
        }
    }

    /// <summary>The numeric id of a named clipboard format, registered once and cached.</summary>
    private static uint RegisteredFormat(string name)
    {
        if (RegisteredFormats.TryGetValue(name, out uint cached))
        {
            return cached;
        }

        uint id = Native.RegisterClipboardFormatW(name);
        RegisteredFormats[name] = id;
        return id;
    }

    /// <summary>
    /// Copies <paramref name="format"/> off the open clipboard, or null: an advertised format that produces no data
    /// (delay-rendered, OLE stream or storage) can't be put back, and neither can more than <paramref name="budget"/> bytes.
    /// </summary>
    private static byte[]? ReadFormat(uint format, long budget)
    {
        IntPtr handle = Native.GetClipboardData(format);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        ulong size = Native.GlobalSize(handle).ToUInt64();
        if (size == 0 || size > int.MaxValue || (long)size > budget)
        {
            return null;
        }

        IntPtr pointer = Native.GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var bytes = new byte[size];
            Marshal.Copy(pointer, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            Native.GlobalUnlock(handle);
        }
    }

    /// <summary>
    /// Lists what to copy off an already-open clipboard, or null when it cannot be reproduced.
    /// </summary>
    private static IReadOnlyList<uint>? PlanCapture()
    {
        // Listed first and read second, because fetching a format can run its owner's rendering code.
        // Nothing in this loop may call into Win32: the last error says whether the list is complete.
        var formats = new List<uint>();
        uint format = 0;
        while ((format = Native.EnumClipboardFormats(format)) != 0)
        {
            formats.Add(format);
        }

        // Zero means end-of-list or failure; a failure would otherwise pass for a complete, shorter list.
        if (Marshal.GetLastWin32Error() != Native.ERROR_SUCCESS)
        {
            return null;
        }

        return ClipboardFormats.PlanCapture(formats);
    }

    /// <summary>
    /// Hands a copy of <paramref name="data"/> to the already-open clipboard. The clipboard takes
    /// ownership of the block on success, so it must only be freed on the failure path.
    /// </summary>
    private static bool Publish(uint format, byte[] data)
    {
        IntPtr handle = Native.GlobalAlloc(Native.GMEM_MOVEABLE, (UIntPtr)(uint)data.Length);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        IntPtr pointer = Native.GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            Native.GlobalFree(handle);
            return false;
        }

        try
        {
            Marshal.Copy(data, 0, pointer, data.Length);
        }
        finally
        {
            Native.GlobalUnlock(handle);
        }

        if (Native.SetClipboardData(format, handle) == IntPtr.Zero)
        {
            Native.GlobalFree(handle);
            return false;
        }

        return true;
    }
}
