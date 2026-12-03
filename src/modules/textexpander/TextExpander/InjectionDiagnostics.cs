// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>What the injection path is actually doing, as opposed to what it is meant to do.</summary>
internal enum InjectionHealth
{
    /// <summary>No expansion has run yet, so there is nothing to judge.</summary>
    Unknown,

    /// <summary>Replacements are being pasted, which is what this path exists for.</summary>
    Pasting,

    /// <summary>
    /// Only short replacements have been expanded, so the paste path has never been exercised.
    /// </summary>
    Untested,

    /// <summary>The typing backend was asked for, so not pasting is correct.</summary>
    TypingByChoice,

    /// <summary>
    /// The clipboard has only ever opened unowned, so every expansion silently fell back to typing.
    /// </summary>
    ClipboardOwnershipDeclined,

    /// <summary>Pastes are being attempted and refused for some other reason.</summary>
    PasteUnavailable,
}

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

    private static int _notAttempted;
    private static int _refusedBeforeErase;
    private static int _failedAfterErase;

    private static int _opensOwned;
    private static int _opensUnowned;
    private static int _opensFailed;

    private static int _clipboardRestoreFailures;
    private static int _clipboardRestoreSkipped;
    private static int _typingAbandoned;
    private static int _sendInputFailures;

    private static int _lastOutcome = -1;
    private static int _lastOpen = -1;
    private static int _lastPasteAttemptOutcome = -1;

    public static int Pasted => Volatile.Read(ref _pasted);

    public static int Typed => Volatile.Read(ref _typed);

    public static int Abandoned => Volatile.Read(ref _abandoned);

    public static int OpensOwned => Volatile.Read(ref _opensOwned);

    public static int OpensUnowned => Volatile.Read(ref _opensUnowned);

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

    /// <summary>Gets the last expansion's outcome, or null before the first expansion.</summary>
    public static PasteOutcome? LastOutcome
    {
        get
        {
            int value = Volatile.Read(ref _lastOutcome);
            return value < 0 ? null : (PasteOutcome)value;
        }
    }

    /// <summary>Gets how the clipboard last opened, or null if it has never been opened.</summary>
    public static ClipboardOpen? LastOpen
    {
        get
        {
            int value = Volatile.Read(ref _lastOpen);
            return value < 0 ? null : (ClipboardOpen)value;
        }
    }

    /// <summary>Records how an expansion ended.</summary>
    public static void RecordOutcome(PasteOutcome outcome)
    {
        Volatile.Write(ref _lastOutcome, (int)outcome);

        switch (outcome)
        {
            case PasteOutcome.Pasted:
                Volatile.Write(ref _lastPasteAttemptOutcome, (int)outcome);
                Interlocked.Increment(ref _pasted);
                break;

            case PasteOutcome.TargetLost:
                Interlocked.Increment(ref _abandoned);
                break;

            case PasteOutcome.NotAttempted:
                Interlocked.Increment(ref _notAttempted);
                break;

            case PasteOutcome.RefusedBeforeErase:
                Volatile.Write(ref _lastPasteAttemptOutcome, (int)outcome);
                Interlocked.Increment(ref _refusedBeforeErase);
                break;

            case PasteOutcome.FailedAfterErase:
                Volatile.Write(ref _lastPasteAttemptOutcome, (int)outcome);
                Interlocked.Increment(ref _failedAfterErase);
                Interlocked.Increment(ref _abandoned);
                break;
        }
    }

    /// <summary>Records how the clipboard opened, which is the signal that matters most.</summary>
    public static void RecordClipboardOpen(ClipboardOpen open)
    {
        Volatile.Write(ref _lastOpen, (int)open);

        switch (open)
        {
            case ClipboardOpen.Owned:
                Interlocked.Increment(ref _opensOwned);
                break;
            case ClipboardOpen.Unowned:
                Interlocked.Increment(ref _opensUnowned);
                break;
            default:
                Interlocked.Increment(ref _opensFailed);
                break;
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

    /// <summary>Reads the overall verdict, which is the one line most people need.</summary>
    public static InjectionHealth Assess(InjectionBackend backend)
    {
        if (backend == InjectionBackend.Typing)
        {
            return InjectionHealth.TypingByChoice;
        }

        int lastPaste = Volatile.Read(ref _lastPasteAttemptOutcome);
        if (lastPaste == (int)PasteOutcome.Pasted)
        {
            return InjectionHealth.Pasting;
        }

        // Recent paste failure or refusal reports degradation even when earlier pastes succeeded.
        if (lastPaste is (int)PasteOutcome.RefusedBeforeErase or (int)PasteOutcome.FailedAfterErase)
        {
            if (LastOpen == ClipboardOpen.Unowned && (OpensOwned == 0 || lastPaste == (int)PasteOutcome.RefusedBeforeErase))
            {
                return InjectionHealth.ClipboardOwnershipDeclined;
            }

            if (OpensUnowned > 0 && OpensOwned == 0)
            {
                return InjectionHealth.ClipboardOwnershipDeclined;
            }

            return InjectionHealth.PasteUnavailable;
        }

        if (Typed == 0
            && Abandoned == 0
            && Volatile.Read(ref _notAttempted) == 0
            && Volatile.Read(ref _refusedBeforeErase) == 0
            && SendInputFailures == 0)
        {
            return InjectionHealth.Unknown;
        }

        // Every expansion so far was short enough to type, so nothing has exercised the paste
        // path yet. Not a fault - just not evidence of anything either.
        return InjectionHealth.Untested;
    }

    /// <summary>Describes <see cref="Assess"/>'s verdict for the report, in the user's language.</summary>
    [SuppressMessage("Performance", "CA1863:Cache a 'CompositeFormat' for repeated use in this formatting operation", Justification = "Built only when someone asks for diagnostics.")]
    public static string DescribeHealth(InjectionBackend backend, int thresholdChars = InjectionPolicy.DefaultClipboardThresholdChars) => Assess(backend) switch
    {
        InjectionHealth.Pasting => EngineText.Get("Diagnostics_Health_Pasting", "OK — replacements are being pasted."),
        InjectionHealth.Untested => string.Format(
            CultureInfo.CurrentCulture,
            EngineText.Get("Diagnostics_Health_Untested", "Not yet exercised — every expansion so far was short enough to type. Expand a snippet of {0} or more characters and look again."),
            thresholdChars),
        InjectionHealth.TypingByChoice => EngineText.Get("Diagnostics_Health_TypingByChoice", "Typing, as configured — Insertion method is set to Always type."),
        InjectionHealth.ClipboardOwnershipDeclined => EngineText.Get("Diagnostics_Health_ClipboardOwnershipDeclined", "PASTE PATH INACTIVE — Windows did not allow Text Expander to take ownership of the clipboard, so snippets are being typed instead of pasted. Restart PowerToys to try again."),
        InjectionHealth.PasteUnavailable => EngineText.Get("Diagnostics_Health_PasteUnavailable", "PASTE UNAVAILABLE — pastes are being attempted and refused. Check whether the target window is elevated, or whether the clipboard holds something that cannot be restored (an image from an app that publishes only a bitmap handle)."),
        _ => EngineText.Get("Diagnostics_Health_Unknown", "Unknown — no expansion has run yet."),
    };

    /// <summary>
    /// Builds the human-readable report, which <c>--diagnostics</c> shows in a message box, so each line is a resource.
    /// Only numbers and the stable names of the backend, outcome and clipboard open are filled in. Allocates freely: this
    /// runs when a user opens the dialog, never during an expansion.
    /// </summary>
    [SuppressMessage("Performance", "CA1863:Cache a 'CompositeFormat' for repeated use in this formatting operation", Justification = "Built only when someone asks for diagnostics.")]
    public static string BuildReport(InjectionBackend backend, int thresholdChars)
    {
        var report = new StringBuilder(512);
        CultureInfo culture = CultureInfo.CurrentCulture;

        report.AppendFormat(culture, EngineText.Get("Diagnostics_Status", "Status   : {0}"), DescribeHealth(backend, thresholdChars)).AppendLine();
        report.AppendFormat(culture, EngineText.Get("Diagnostics_Backend", "Backend  : {0} (paste at {1} chars or more)"), backend, thresholdChars).AppendLine();
        report.AppendFormat(
            culture,
            EngineText.Get("Diagnostics_Last", "Last     : {0}, clipboard {1}"),
            LastOutcome?.ToString() ?? EngineText.Get("Diagnostics_Last_NoExpansion", "no expansion yet"),
            LastOpen?.ToString() ?? EngineText.Get("Diagnostics_Last_NeverOpened", "never opened")).AppendLine();

        report.AppendLine();
        report.AppendFormat(culture, EngineText.Get("Diagnostics_Pasted", "Pasted   : {0}"), Pasted).AppendLine();
        report.AppendFormat(culture, EngineText.Get("Diagnostics_Typed", "Typed    : {0}  (completed)"), Typed).AppendLine();
        report.AppendFormat(culture, EngineText.Get("Diagnostics_TypingRoutes", "Typing routes: too short {0}, paste refused {1}"), Volatile.Read(ref _notAttempted), Volatile.Read(ref _refusedBeforeErase)).AppendLine();
        report.AppendFormat(culture, EngineText.Get("Diagnostics_Abandoned", "Abandoned: {0}  (focus moved or failed after erase; failed after erase {1})"), Abandoned, Volatile.Read(ref _failedAfterErase)).AppendLine();
        report.AppendFormat(culture, EngineText.Get("Diagnostics_CutShort", "Cut short: {0}  (focus moved, or a key or click, mid-typing)"), TypingAbandoned).AppendLine();
        report.AppendFormat(culture, EngineText.Get("Diagnostics_SendInputFailures", "SendInput failures: {0}"), SendInputFailures).AppendLine();

        report.AppendLine();
        report.AppendFormat(culture, EngineText.Get("Diagnostics_ClipboardOpens", "Clipboard opens: {0} owned, {1} unowned, {2} failed"), OpensOwned, OpensUnowned, OpensFailed).AppendLine();
        report.AppendFormat(culture, EngineText.Get("Diagnostics_ClipboardRestoresLost", "Clipboard restores lost: {0}"), ClipboardRestoreFailures).AppendLine();
        report.AppendFormat(culture, EngineText.Get("Diagnostics_ClipboardRestoresSkipped", "Clipboard restores skipped: {0}  (a newer copy was kept)"), ClipboardRestoresSkipped).AppendLine();

        return report.ToString();
    }

    /// <summary>
    /// Builds a machine-readable form of the same counters, for the end-to-end harness. Written
    /// to a file rather than stdout because the engine is a WinExe and has no console.
    /// </summary>
    public static string BuildMachineReport(InjectionBackend backend, int thresholdChars)
    {
        var report = new StringBuilder(384);

        report.Append("health=").Append(Assess(backend)).Append('\n');
        report.Append("backend=").Append(backend).Append('\n');
        report.Append("threshold=").Append(thresholdChars).Append('\n');
        report.Append("last_outcome=").Append(LastOutcome?.ToString() ?? "none").Append('\n');
        report.Append("last_open=").Append(LastOpen?.ToString() ?? "none").Append('\n');
        report.Append("pasted=").Append(Pasted).Append('\n');
        report.Append("typed=").Append(Typed).Append('\n');
        report.Append("abandoned=").Append(Abandoned).Append('\n');
        report.Append("typed_too_short=").Append(Volatile.Read(ref _notAttempted)).Append('\n');
        report.Append("typed_refused=").Append(Volatile.Read(ref _refusedBeforeErase)).Append('\n');
        report.Append("failed_after_erase=").Append(Volatile.Read(ref _failedAfterErase))
              .Append('\n');
        report.Append("opens_owned=").Append(OpensOwned).Append('\n');
        report.Append("opens_unowned=").Append(OpensUnowned).Append('\n');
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
        Volatile.Write(ref _notAttempted, 0);
        Volatile.Write(ref _refusedBeforeErase, 0);
        Volatile.Write(ref _failedAfterErase, 0);
        Volatile.Write(ref _opensOwned, 0);
        Volatile.Write(ref _opensUnowned, 0);
        Volatile.Write(ref _opensFailed, 0);
        Volatile.Write(ref _clipboardRestoreFailures, 0);
        Volatile.Write(ref _clipboardRestoreSkipped, 0);
        Volatile.Write(ref _typingAbandoned, 0);
        Volatile.Write(ref _sendInputFailures, 0);
        Volatile.Write(ref _lastOutcome, -1);
        Volatile.Write(ref _lastOpen, -1);
        Volatile.Write(ref _lastPasteAttemptOutcome, -1);
    }
}
