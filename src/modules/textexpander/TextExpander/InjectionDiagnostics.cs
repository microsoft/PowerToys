// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Records what the injector actually did, so a paste path that silently degrades to typing can be seen
/// without a debugger. Interlocked counters only: no allocation on the expansion path, nothing written to
/// disk or sent off the machine.
/// </summary>
internal static class InjectionDiagnostics
{
    private static int _pasted;
    private static int _typed;
    private static int _abandoned;

    private static int _refusedBeforeErase;
    private static int _failedAfterErase;

    private static int _opensOwned;
    private static int _opensFailed;

    private static int _clipboardRestoreFailures;
    private static int _clipboardRestoreSkipped;
    private static int _typingAbandoned;
    private static int _sendInputFailures;

    private static int _lastOutcome = -1;
    private static int _lastOpen = -1;

    public static int Pasted => Volatile.Read(ref _pasted);

    public static int Typed => Volatile.Read(ref _typed);

    public static int Abandoned => Volatile.Read(ref _abandoned);

    public static int OpensOwned => Volatile.Read(ref _opensOwned);

    public static int OpensFailed => Volatile.Read(ref _opensFailed);

    public static int ClipboardRestoreFailures => Volatile.Read(ref _clipboardRestoreFailures);

    /// <summary>
    /// Gets how often the user's clipboard was deliberately left alone because somebody else wrote to it after us.
    /// </summary>
    public static int ClipboardRestoresSkipped => Volatile.Read(ref _clipboardRestoreSkipped);

    /// <summary>
    /// Gets how often a typed replacement was cut short: focus moved, or a key or click reached the app, before it was
    /// all typed. Counted apart from <see cref="Abandoned"/>, which covers expansions abandoned before anything was
    /// delivered.
    /// </summary>
    public static int TypingAbandoned => Volatile.Read(ref _typingAbandoned);

    /// <summary>Gets how often SendInput accepted fewer events than were requested.</summary>
    public static int SendInputFailures => Volatile.Read(ref _sendInputFailures);

    /// <summary>Gets the last paste attempt's outcome, or null before the first paste attempt.</summary>
    public static PasteOutcome? LastOutcome
    {
        get
        {
            int value = Volatile.Read(ref _lastOutcome);
            return value < 0 ? null : (PasteOutcome)value;
        }
    }

    /// <summary>Gets whether the clipboard last opened owned (true), failed (false), or has never been opened (null).</summary>
    public static bool? LastOpenOwned
    {
        get
        {
            int value = Volatile.Read(ref _lastOpen);
            return value < 0 ? null : value != 0;
        }
    }

    /// <summary>Records how a paste attempt ended.</summary>
    public static void RecordOutcome(PasteOutcome outcome)
    {
        Volatile.Write(ref _lastOutcome, (int)outcome);

        switch (outcome)
        {
            case PasteOutcome.Pasted:
                Interlocked.Increment(ref _pasted);
                break;

            case PasteOutcome.TargetLost:
                Interlocked.Increment(ref _abandoned);
                break;

            case PasteOutcome.RefusedBeforeErase:
                Interlocked.Increment(ref _refusedBeforeErase);
                break;

            case PasteOutcome.FailedAfterErase:
                Interlocked.Increment(ref _failedAfterErase);
                Interlocked.Increment(ref _abandoned);
                break;
        }
    }

    /// <summary>Records an expansion abandoned before anything was delivered.</summary>
    public static void RecordAbandoned()
        => Interlocked.Increment(ref _abandoned);

    /// <summary>Records how the clipboard opened on the write/restore path.</summary>
    public static void RecordClipboardOpen(bool owned)
    {
        Volatile.Write(ref _lastOpen, owned ? 1 : 0);

        if (owned)
        {
            Interlocked.Increment(ref _opensOwned);
        }
        else
        {
            Interlocked.Increment(ref _opensFailed);
        }
    }

    /// <summary>Records that the user's clipboard could not be handed back.</summary>
    public static void RecordClipboardRestoreFailure()
        => Interlocked.Increment(ref _clipboardRestoreFailures);

    /// <summary>Records that the clipboard was left alone because a newer owner had written to it.</summary>
    public static void RecordClipboardRestoreSkipped()
        => Interlocked.Increment(ref _clipboardRestoreSkipped);

    /// <summary>Records that a typed replacement was cut short by focus moving, or a key or click, mid-delivery.</summary>
    public static void RecordTypingAbandoned()
        => Interlocked.Increment(ref _typingAbandoned);

    /// <summary>Records a typing fallback only after erase, text and cursor movement all succeeded.</summary>
    public static void RecordTypingSucceeded()
        => Interlocked.Increment(ref _typed);

    /// <summary>Records a zero or partial SendInput result.</summary>
    public static void RecordSendInputFailure()
        => Interlocked.Increment(ref _sendInputFailures);

    /// <summary>
    /// Builds a machine-readable form of the counters, for diagnostics.txt and the end-to-end harness. Written
    /// to a file rather than stdout because the engine is a WinExe and has no console.
    /// </summary>
    public static string BuildMachineReport(InjectionBackend backend, int thresholdChars)
    {
        var report = new StringBuilder(384);

        report.Append("backend=").Append(backend).Append('\n');
        report.Append("threshold=").Append(thresholdChars).Append('\n');
        report.Append("last_outcome=").Append(LastOutcome?.ToString() ?? "none").Append('\n');
        report.Append("last_open=").Append(LastOpenOwned switch { true => "Owned", false => "Failed", null => "none" }).Append('\n');
        report.Append("pasted=").Append(Pasted).Append('\n');
        report.Append("typed=").Append(Typed).Append('\n');
        report.Append("abandoned=").Append(Abandoned).Append('\n');
        report.Append("typed_refused=").Append(Volatile.Read(ref _refusedBeforeErase)).Append('\n');
        report.Append("failed_after_erase=").Append(Volatile.Read(ref _failedAfterErase)).Append('\n');
        report.Append("opens_owned=").Append(OpensOwned).Append('\n');
        report.Append("opens_failed=").Append(OpensFailed).Append('\n');
        report.Append("restore_failures=").Append(ClipboardRestoreFailures).Append('\n');
        report.Append("restores_skipped=").Append(ClipboardRestoresSkipped).Append('\n');
        report.Append("typing_abandoned=").Append(TypingAbandoned).Append('\n');
        report.Append("send_input_failures=").Append(SendInputFailures).Append('\n');

        return report.ToString();
    }

    /// <summary>Clears every counter. For tests; the app never calls this.</summary>
    internal static void Reset()
    {
        Volatile.Write(ref _pasted, 0);
        Volatile.Write(ref _typed, 0);
        Volatile.Write(ref _abandoned, 0);
        Volatile.Write(ref _refusedBeforeErase, 0);
        Volatile.Write(ref _failedAfterErase, 0);
        Volatile.Write(ref _opensOwned, 0);
        Volatile.Write(ref _opensFailed, 0);
        Volatile.Write(ref _clipboardRestoreFailures, 0);
        Volatile.Write(ref _clipboardRestoreSkipped, 0);
        Volatile.Write(ref _typingAbandoned, 0);
        Volatile.Write(ref _sendInputFailures, 0);
        Volatile.Write(ref _lastOutcome, -1);
        Volatile.Write(ref _lastOpen, -1);
    }
}
