// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.Helpers;

/// <summary>
/// Coordinates non-reentrant fatal handling for unhandled main-thread exceptions.
/// </summary>
internal sealed class MainThreadExceptionCoordinator
{
    internal const string DefaultCrashMessage = "Command Palette has encountered a fatal error and must close.";
    internal const string DefaultCrashCaption = "Command Palette - Fatal error";
    internal const string CrashMessageResourceKey = "GlobalErrorHandler_CrashMessageBox_Message";
    internal const string CrashCaptionResourceKey = "GlobalErrorHandler_CrashMessageBox_Caption";

    private readonly Action<string, Exception> _logError;
    private readonly Action<Exception> _persistReport;
    private readonly Func<string, string?> _getLocalizedString;
    private readonly Func<Action, bool>? _tryEnqueue;
    private readonly Action<string, string> _showMessageBox;
    private readonly Action<int> _exitProcess;
    private int _fatalHandlingStarted;

    /// <summary>
    /// Initializes a new instance of the <see cref="MainThreadExceptionCoordinator"/> class.
    /// </summary>
    /// <param name="logError">Logs an exception and contextual message.</param>
    /// <param name="persistReport">Generates and persists an error report synchronously.</param>
    /// <param name="getLocalizedString">Resolves localized UI strings by resource key.</param>
    /// <param name="tryEnqueue">Enqueues an action onto the UI dispatcher queue, or <see langword="null"/> if unavailable.</param>
    /// <param name="showMessageBox">Displays the fatal error message box with message and caption.</param>
    /// <param name="exitProcess">Terminates the process with the specified exit code.</param>
    internal MainThreadExceptionCoordinator(
        Action<string, Exception> logError,
        Action<Exception> persistReport,
        Func<string, string?> getLocalizedString,
        Func<Action, bool>? tryEnqueue,
        Action<string, string> showMessageBox,
        Action<int> exitProcess)
    {
        ArgumentNullException.ThrowIfNull(logError);
        ArgumentNullException.ThrowIfNull(persistReport);
        ArgumentNullException.ThrowIfNull(getLocalizedString);
        ArgumentNullException.ThrowIfNull(showMessageBox);
        ArgumentNullException.ThrowIfNull(exitProcess);

        _logError = logError;
        _persistReport = persistReport;
        _getLocalizedString = getLocalizedString;
        _tryEnqueue = tryEnqueue;
        _showMessageBox = showMessageBox;
        _exitProcess = exitProcess;
    }

    /// <summary>
    /// Handles an unhandled main-thread exception without pumping modal UI inside the exception callback.
    /// </summary>
    /// <param name="exception">The unhandled main-thread exception.</param>
    /// <returns>
    /// <see langword="true"/> if the exception was handled by deferred crash reporting or deduplicated
    /// as a subsequent crash-storm exception; <see langword="false"/> if no dispatcher queue was available
    /// or enqueueing failed.
    /// </returns>
    internal bool Handle(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        _logError("Unhandled exception detected (MainThreadException)", exception);

        if (Interlocked.Exchange(ref _fatalHandlingStarted, 1) != 0)
        {
            return true;
        }

        try
        {
            _persistReport(exception);
        }
        catch (Exception reportEx)
        {
            _logError("Failed to build or store exception report", reportEx);
        }

        var (message, caption) = ResolveCrashMessageAndCaption();

        if (_tryEnqueue is null)
        {
            return false;
        }

        try
        {
            return _tryEnqueue(() =>
            {
                try
                {
                    _showMessageBox(message, caption);
                }
                finally
                {
                    _exitProcess(1);
                }
            });
        }
        catch (Exception enqueueEx)
        {
            _logError("Failed to enqueue fatal error dialog on dispatcher queue.", enqueueEx);
            return false;
        }
    }

    private (string Message, string Caption) ResolveCrashMessageAndCaption()
    {
        try
        {
            var message = _getLocalizedString(CrashMessageResourceKey);
            var caption = _getLocalizedString(CrashCaptionResourceKey);

            return IsInvalidLocalizedValue(message) || IsInvalidLocalizedValue(caption)
                ? (DefaultCrashMessage, DefaultCrashCaption)
                : (message!, caption!);
        }
        catch
        {
            // The resource loader may not be available if the exception occurred during startup.
            // Fall back to hardcoded strings in that case.
            return (DefaultCrashMessage, DefaultCrashCaption);
        }
    }

    private static bool IsInvalidLocalizedValue(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.StartsWith("!!", StringComparison.Ordinal);
}
