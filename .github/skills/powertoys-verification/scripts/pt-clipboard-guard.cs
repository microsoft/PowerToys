// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PtClipboard
{
    internal static class NativeWindow
    {
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    }

    // Clipboard handles are copied eagerly while locked. No user clipboard data is written to disk.
    public sealed class ClipboardGuard : IDisposable
    {
        private sealed class Entry
        {
            public uint Format;
            public byte[] Bytes;
            public IntPtr Bitmap;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfo
        {
            public int Type, Width, Height, WidthBytes;
            public ushort Planes, BitsPixel;
            public IntPtr Bits;
        }

        [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
        [DllImport("user32.dll", SetLastError = true)] private static extern uint EnumClipboardFormats(uint format);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint format, IntPtr data);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] private static extern IntPtr GetOpenClipboardWindow();
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr CopyImage(IntPtr handle, uint type, int x, int y, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern UIntPtr GlobalSize(IntPtr memory);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
        [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(IntPtr handle, int size, out BitmapInfo bitmap);
        [DllImport("gdi32.dll")] private static extern int GetBitmapBits(IntPtr handle, int count, byte[] data);

        private readonly List<Entry> entries = new List<Entry>();
        private readonly IntPtr owner;
        private bool disposed;
        private bool hasConfirmedWrite;
        public uint ExpectedSequence { get; private set; }
        public bool Restored { get; private set; }
        public string Policy { get; private set; } = "Preserve";
        public string PolicyReason { get; private set; }
        public string Disposition { get; private set; } = "Pending";
        public string DiscardReason { get; private set; }
        public int FormatCount { get { return entries.Count; } }
        public bool BitmapFromPng { get; private set; }
        public int OriginalWriterProcessId { get; private set; }
        public bool RequireRestorationBeforeDispose { get; set; }
        public string PendingWriteState { get; private set; } = "None";
        public uint PendingSequence { get; private set; }
        private int pendingWriter;
        private long pendingWriterStartTicks;
        private string pendingExpectedFlushedTextSha256;
        private string pendingExpectedFlushedTextSubstring;

        private static long GetWriterStartTicks(int processId)
        {
            using (var process = Process.GetProcessById(processId))
                return process.StartTime.ToUniversalTime().Ticks;
        }

        private static Exception Failure(string operation)
        {
            return new Win32Exception(Marshal.GetLastWin32Error(), operation);
        }

        private void Lock()
        {
            if (disposed) throw new ObjectDisposedException(nameof(ClipboardGuard));
            if (Policy == "Preserve" && !NativeWindow.IsWindow(owner)) throw new InvalidOperationException("Clipboard owner window no longer exists.");
            var clock = Stopwatch.StartNew();
            while (!OpenClipboard(owner))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != 5 || clock.ElapsedMilliseconds >= 500)
                {
                    var failure = new Win32Exception(error, "OpenClipboard");
                    IntPtr holder = GetOpenClipboardWindow();
                    uint holderPid;
                    NativeWindow.GetWindowThreadProcessId(holder, out holderPid);
                    failure.Data["ClipboardLockHwnd"] = holder.ToInt64();
                    failure.Data["ClipboardLockProcessId"] = holderPid;
                    throw failure;
                }
                // Retry lock acquisition only. The action is never replayed, and Check still
                // rejects a changed sequence after acquiring the clipboard.
                Thread.Sleep(10);
                if (Policy == "Preserve" && !NativeWindow.IsWindow(owner)) throw new InvalidOperationException("Clipboard owner window no longer exists.");
            }
        }

        private static void Unlock()
        {
            if (!CloseClipboard()) throw Failure("CloseClipboard");
        }

        private static byte[] ReadMemory(IntPtr handle)
        {
            ulong size = GlobalSize(handle).ToUInt64();
            if (size == 0 || size > 64 * 1024 * 1024) throw new InvalidOperationException("Unsupported/oversized clipboard memory.");
            IntPtr pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero) throw Failure("GlobalLock");
            try
            {
                var bytes = new byte[(int)size];
                Marshal.Copy(pointer, bytes, 0, bytes.Length);
                return bytes;
            }
            finally { GlobalUnlock(handle); }
        }

        private static byte[] ReadBitmap(IntPtr handle)
        {
            BitmapInfo bitmap;
            if (GetObject(handle, Marshal.SizeOf<BitmapInfo>(), out bitmap) == 0) throw Failure("GetObject bitmap");
            int size = checked(Math.Abs(bitmap.Height) * bitmap.WidthBytes);
            if (size <= 0 || size > 64 * 1024 * 1024) throw new InvalidOperationException("Unsupported bitmap size.");
            var bytes = new byte[size];
            if (GetBitmapBits(handle, size, bytes) != size) throw Failure("GetBitmapBits");
            return bytes;
        }

        public ClipboardGuard(long ownerHwnd) : this(ownerHwnd, IntPtr.Zero, 0) { }

        private ClipboardGuard(string policy, string reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException(policy + " clipboard requires an explicit policy reason.", nameof(reason));
            Policy = policy;
            PolicyReason = reason;
            if (policy == "Disposable") Disposition = "NotPreserved";
            ExpectedSequence = GetClipboardSequenceNumber();
        }

        public static ClipboardGuard CreateDisposable(string reason) { return new ClipboardGuard("Disposable", reason); }
        public static ClipboardGuard CreateClearOnExit(string reason) { return new ClipboardGuard("ClearOnExit", reason); }

        public ClipboardGuard(long ownerHwnd, IntPtr pngBitmap, uint expectedSequence)
        {
            owner = new IntPtr(ownerHwnd);
            uint ownerPid;
            NativeWindow.GetWindowThreadProcessId(owner, out ownerPid);
            if (ownerPid != (uint)Process.GetCurrentProcess().Id) throw new InvalidOperationException("Use an owned window in this process.");
            Lock();
            try
            {
                uint writerPid;
                NativeWindow.GetWindowThreadProcessId(GetClipboardOwner(), out writerPid);
                OriginalWriterProcessId = (int)writerPid;
                if (pngBitmap != IntPtr.Zero && GetClipboardSequenceNumber() != expectedSequence)
                    throw new InvalidOperationException("Clipboard changed while materializing its PNG image.");
                uint format = 0;
                while ((format = EnumClipboardFormats(format)) != 0)
                {
                    if (format != 2 && format != 1 && format != 7 && format != 8 && format != 13 &&
                        format != 15 && format != 16 && format != 17 && format < 0xC000)
                        throw new InvalidOperationException("Unsupported clipboard format: " + format);
                    IntPtr handle = GetClipboardData(format);
                    if (handle == IntPtr.Zero) throw Failure("GetClipboardData " + format);
                    var entry = new Entry { Format = format };
                    if (format == 2)
                    {
                        try { entry.Bytes = ReadBitmap(handle); }
                        catch (Win32Exception) when (pngBitmap != IntPtr.Zero)
                        {
                            // Some remote clipboard providers expose an unusable CF_BITMAP but valid PNG.
                            handle = pngBitmap;
                            entry.Bytes = ReadBitmap(handle);
                            BitmapFromPng = true;
                        }
                        entry.Bitmap = CopyImage(handle, 0, 0, 0, 0x2000);
                        if (entry.Bitmap == IntPtr.Zero) throw Failure("CopyImage");
                    }
                    else entry.Bytes = ReadMemory(handle);
                    entries.Add(entry);
                }
                if (Marshal.GetLastWin32Error() != 0) throw Failure("EnumClipboardFormats");
                ExpectedSequence = GetClipboardSequenceNumber();
            }
            catch { Dispose(); throw; }
            finally { Unlock(); }
        }

        private void Check()
        {
            if (Restored) throw new InvalidOperationException("Clipboard guard already restored.");
            if (Disposition == "DiscardedByPolicy") throw new InvalidOperationException("Clipboard original was discarded by policy.");
            if (Policy == "ClearOnExit" && Disposition != "Pending") throw new InvalidOperationException("Clipboard cleanup already completed.");
            if (GetClipboardSequenceNumber() != ExpectedSequence) throw new InvalidOperationException("Clipboard conflict: unacknowledged write.");
        }

        public void AssertUnchanged()
        {
            Lock();
            try
            {
                Check();
                if (PendingWriteState != "None") throw new InvalidOperationException("A clipboard write is still pending.");
            }
            finally { Unlock(); }
        }

        public void BeginWrite(int writerPid, long writerStartTicks)
        {
            BeginWrite(writerPid, writerStartTicks, null, null);
        }

        public void BeginWrite(int writerPid, long writerStartTicks, string expectedFlushedTextSha256)
        {
            BeginWrite(writerPid, writerStartTicks, expectedFlushedTextSha256, null);
        }

        public void BeginWrite(int writerPid, long writerStartTicks, string expectedFlushedTextSha256, string expectedFlushedTextSubstring)
        {
            bool hasSha = !string.IsNullOrEmpty(expectedFlushedTextSha256);
            bool hasSub = !string.IsNullOrEmpty(expectedFlushedTextSubstring);
            if (hasSha && hasSub)
                throw new ArgumentException("Specify either expectedFlushedTextSha256 or expectedFlushedTextSubstring, not both.");
            if (hasSub && string.IsNullOrWhiteSpace(expectedFlushedTextSubstring))
                throw new ArgumentException("Expected flushed text substring must be non-empty and non-whitespace.", nameof(expectedFlushedTextSubstring));
            if (hasSha)
            {
                if (expectedFlushedTextSha256.Length != 64)
                    throw new ArgumentException("Expected flushed text SHA-256 must be a 64-character hex digest.", nameof(expectedFlushedTextSha256));
                for (int i = 0; i < expectedFlushedTextSha256.Length; i++)
                {
                    char c = expectedFlushedTextSha256[i];
                    bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                    if (!hex) throw new ArgumentException("Expected flushed text SHA-256 must be hexadecimal.", nameof(expectedFlushedTextSha256));
                }
            }
            Lock();
            try
            {
                Check();
                if (PendingWriteState != "None") throw new InvalidOperationException("A clipboard write is still pending; do not replay it.");
                if (writerPid <= 0 || GetWriterStartTicks(writerPid) != writerStartTicks)
                    throw new InvalidOperationException("Clipboard writer identity changed.");
                pendingWriter = writerPid;
                pendingWriterStartTicks = writerStartTicks;
                pendingExpectedFlushedTextSha256 = hasSha ? expectedFlushedTextSha256 : null;
                pendingExpectedFlushedTextSubstring = hasSub ? expectedFlushedTextSubstring : null;
                PendingSequence = 0;
                PendingWriteState = "Prepared";
            }
            finally { Unlock(); }
        }

        public void SealWrite(uint observedSequence)
        {
            if (disposed) throw new ObjectDisposedException(nameof(ClipboardGuard));
            if (Restored || PendingWriteState != "Prepared") throw new InvalidOperationException("No prepared clipboard action to seal.");
            // This observation is taken immediately after the action, before attempting another lock.
            // It is never replaced with a later sequence when confirmation is retried.
            PendingSequence = observedSequence;
            PendingWriteState = "ConfirmationPending";
        }

        public void FailWrite()
        {
            if (disposed) throw new ObjectDisposedException(nameof(ClipboardGuard));
            if (PendingWriteState != "Prepared") throw new InvalidOperationException("No prepared clipboard action to fail.");
            pendingExpectedFlushedTextSha256 = null;
            pendingExpectedFlushedTextSubstring = null;
            PendingWriteState = "ActionFailed";
        }

        private static bool TryReadUnicodeTextLocked(out string text)
        {
            text = null;
            const uint CF_UNICODETEXT = 13;
            IntPtr handle = GetClipboardData(CF_UNICODETEXT);
            if (handle == IntPtr.Zero) return false;
            ulong size = GlobalSize(handle).ToUInt64();
            if (size < 2 || size > 16UL * 1024UL * 1024UL) return false;
            int maxChars = (int)(size / 2);
            IntPtr ptr = GlobalLock(handle);
            if (ptr == IntPtr.Zero) return false;
            try
            {
                int nulIndex = -1;
                for (int i = 0; i < maxChars; i++)
                {
                    if (Marshal.ReadInt16(ptr, i * 2) == 0) { nulIndex = i; break; }
                }
                if (nulIndex < 0) return false;
                text = Marshal.PtrToStringUni(ptr, nulIndex);
                return text != null;
            }
            finally { GlobalUnlock(handle); }
        }

        private static bool MatchesExpectedFlushedTextLocked(string expectedSha256)
        {
            string text;
            if (!TryReadUnicodeTextLocked(out text)) return false;
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                string actualHex = BitConverter.ToString(hash).Replace("-", string.Empty);
                return string.Equals(actualHex, expectedSha256, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static bool ContainsExpectedFlushedTextLocked(string expectedSubstring)
        {
            string text;
            if (!TryReadUnicodeTextLocked(out text)) return false;
            return text.IndexOf(expectedSubstring, StringComparison.Ordinal) >= 0;
        }

        private void ConfirmWriteLocked()
        {
            if (Restored || PendingWriteState != "ConfirmationPending")
                throw new InvalidOperationException("No completed clipboard action awaiting confirmation.");
            uint actual = GetClipboardSequenceNumber();
            IntPtr ownerHwnd = GetClipboardOwner();
            uint writer = 0;
            if (ownerHwnd != IntPtr.Zero) NativeWindow.GetWindowThreadProcessId(ownerHwnd, out writer);
            bool ownerMatches = (ownerHwnd != IntPtr.Zero && writer == (uint)pendingWriter) ||
                (ownerHwnd == IntPtr.Zero && (
                    (!string.IsNullOrEmpty(pendingExpectedFlushedTextSha256) && MatchesExpectedFlushedTextLocked(pendingExpectedFlushedTextSha256)) ||
                    (!string.IsNullOrEmpty(pendingExpectedFlushedTextSubstring) && ContainsExpectedFlushedTextLocked(pendingExpectedFlushedTextSubstring))));
            if (PendingSequence == ExpectedSequence || actual != PendingSequence || !ownerMatches ||
                GetWriterStartTicks(pendingWriter) != pendingWriterStartTicks)
                throw new InvalidOperationException("Pending clipboard write no longer matches its sealed sequence/writer identity.");
            ExpectedSequence = actual;
            hasConfirmedWrite = true;
            pendingExpectedFlushedTextSha256 = null;
            pendingExpectedFlushedTextSubstring = null;
            PendingWriteState = "None";
        }

        public uint ConfirmWrite()
        {
            Lock();
            try { ConfirmWriteLocked(); return ExpectedSequence; }
            finally { Unlock(); }
        }

        public uint AcceptWrite(uint beforeSequence, int writerPid)
        {
            Lock();
            try
            {
                if (Restored || (Policy == "ClearOnExit" && Disposition != "Pending") ||
                    PendingWriteState != "None" || beforeSequence != ExpectedSequence)
                    throw new InvalidOperationException("Stale clipboard action receipt or pending transaction.");
                uint actual = GetClipboardSequenceNumber();
                uint pid;
                NativeWindow.GetWindowThreadProcessId(GetClipboardOwner(), out pid);
                if (actual == beforeSequence || pid != (uint)writerPid || writerPid <= 0)
                    throw new InvalidOperationException("Clipboard write not attributable to the declared writer.");
                ExpectedSequence = actual;
                hasConfirmedWrite = true;
                return actual;
            }
            finally { Unlock(); }
        }

        private static IntPtr Allocate(Entry entry)
        {
            if (entry.Format == 2)
            {
                IntPtr bitmap = CopyImage(entry.Bitmap, 0, 0, 0, 0x2000);
                if (bitmap == IntPtr.Zero) throw Failure("CopyImage restore");
                return bitmap;
            }
            IntPtr handle = GlobalAlloc(0x42, new UIntPtr((uint)entry.Bytes.Length));
            if (handle == IntPtr.Zero) throw Failure("GlobalAlloc");
            IntPtr pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero) { GlobalFree(handle); throw Failure("GlobalLock restore"); }
            try { Marshal.Copy(entry.Bytes, 0, pointer, entry.Bytes.Length); }
            finally { GlobalUnlock(handle); }
            return handle;
        }

        private static void Free(uint format, IntPtr handle)
        {
            if (format == 2) DeleteObject(handle);
            else GlobalFree(handle);
        }

        public void ClearOnExit()
        {
            if (Policy != "ClearOnExit") throw new InvalidOperationException("Clipboard clearing was not authorized.");
            if (Disposition != "Pending") return;
            if (!hasConfirmedWrite && PendingWriteState == "None")
            {
                Disposition = "NoWrite";
                return;
            }

            // Keep the sequence check, clear and empty-format readback under one lock.
            Lock();
            try
            {
                if (PendingWriteState == "ConfirmationPending") ConfirmWriteLocked();
                if (!hasConfirmedWrite || PendingWriteState != "None" || ExpectedSequence == 0)
                    throw new InvalidOperationException("Cannot clear an unconfirmed clipboard write.");
                Check();
                if (!EmptyClipboard()) throw Failure("EmptyClipboard");
                if (EnumClipboardFormats(0) != 0) throw new InvalidOperationException("Clipboard still contains formats after clearing.");
                if (Marshal.GetLastWin32Error() != 0) throw Failure("EnumClipboardFormats");
            }
            finally { Unlock(); }
            Disposition = "Cleared";
        }

        public void Restore()
        {
            if (Policy != "Preserve") throw new InvalidOperationException(Policy + " clipboard has no original to restore; complete the declared policy instead.");
            Lock();
            var allocated = new List<IntPtr>();
            bool emptied = false;
            Exception failure = null;
            try
            {
                if (PendingWriteState == "ConfirmationPending" && PendingSequence != ExpectedSequence) ConfirmWriteLocked();
                // An action that threw or never sealed can only be restored if no write occurred.
                // Check refuses its changed sequence, even when the current owner is our writer.
                Check();
                foreach (var entry in entries) allocated.Add(Allocate(entry));
                if (!EmptyClipboard()) throw Failure("EmptyClipboard");
                emptied = true;
                for (int i = 0; i < entries.Count; i++)
                {
                    if (SetClipboardData(entries[i].Format, allocated[i]) == IntPtr.Zero) throw Failure("SetClipboardData restore");
                    allocated[i] = IntPtr.Zero; // Ownership transfers to Windows.
                }
                foreach (var entry in entries)
                {
                    IntPtr handle = GetClipboardData(entry.Format);
                    if (handle == IntPtr.Zero) throw Failure("Read restored clipboard");
                    byte[] actual = entry.Format == 2 ? ReadBitmap(handle) : ReadMemory(handle);
                    if (actual.Length != entry.Bytes.Length) throw new InvalidOperationException("Clipboard restoration length differs.");
                    for (int i = 0; i < actual.Length; i++)
                        if (actual[i] != entry.Bytes[i]) throw new InvalidOperationException("Clipboard restoration content differs.");
                }
            }
            catch (Exception error) { failure = error; throw; }
            finally
            {
                for (int i = 0; i < allocated.Count; i++)
                    if (allocated[i] != IntPtr.Zero) Free(entries[i].Format, allocated[i]);
                if (emptied) ExpectedSequence = GetClipboardSequenceNumber();
                try { Unlock(); }
                catch (Exception error)
                {
                    if (failure == null) throw;
                    failure.Data["ClipboardUnlockFailure"] = error.Message;
                }
            }
            PendingWriteState = "None";
            Restored = true;
            Disposition = "Restored";
        }

        public void Discard(string reason)
        {
            if (disposed) throw new ObjectDisposedException(nameof(ClipboardGuard));
            if (Policy == "ClearOnExit") throw new InvalidOperationException("ClearOnExit has no saved original to discard.");
            if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Discard requires an explicit policy reason.", nameof(reason));
            if (Restored || Disposition == "DiscardedByPolicy") return;
            ReleaseSnapshot();
            DiscardReason = reason;
            Disposition = "DiscardedByPolicy";
        }

        private void ReleaseSnapshot()
        {
            foreach (var entry in entries) if (entry.Bitmap != IntPtr.Zero) DeleteObject(entry.Bitmap);
            entries.Clear();
        }

        public void Dispose()
        {
            if (disposed) return;
            if (Policy == "ClearOnExit" && Disposition == "Pending")
                throw new InvalidOperationException("Complete ClearOnExit before disposing the clipboard guard.");
            if (RequireRestorationBeforeDispose && !Restored && Policy == "Preserve" && Disposition != "DiscardedByPolicy")
                throw new InvalidOperationException("Restore the registered clipboard guard before disposal.");
            ReleaseSnapshot();
            disposed = true;
        }

        public static void ReleaseBitmap(IntPtr bitmap)
        {
            if (bitmap != IntPtr.Zero && !DeleteObject(bitmap)) throw Failure("DeleteObject temporary bitmap");
        }
    }
}
