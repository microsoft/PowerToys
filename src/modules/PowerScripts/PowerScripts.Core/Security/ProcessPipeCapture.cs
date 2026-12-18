// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;

namespace PowerScripts.Core.Security;

internal static class ProcessPipeCapture
{
    internal static ProcessRunResult Collect(Process process, string? standardInput, int timeoutMs)
    {
        using var output = process.StandardOutput;
        using var error = process.StandardError;
        return Collect(
            output,
            error,
            standardInput is not null ? process.StandardInput : null,
            standardInput,
            timeoutMs,
            process.WaitForExit,
            () => process.ExitCode,
            () => process.Kill(entireProcessTree: true));
    }

    internal static ProcessRunResult Collect(
        StreamReader output,
        StreamReader error,
        StreamWriter? input,
        string? text,
        int timeoutMs,
        Func<int, bool> waitForExit,
        Func<int> getExitCode,
        Action terminate)
    {
        var elapsed = Stopwatch.StartNew();
        using var cancellation = new CancellationTokenSource();
        if (timeoutMs > 0)
        {
            cancellation.CancelAfter(timeoutMs);
        }

        var token = cancellation.Token;

        // Capture the handle before writing: fetching FileStream.SafeFileHandle flushes its buffer.
        var inputHandle = (input?.BaseStream as FileStream)?.SafeFileHandle;
        var stdout = output.ReadToEndAsync(token);
        var stderr = error.ReadToEndAsync(token);
        var stdin = input is null ? Task.CompletedTask : WriteInputAsync(input, text, token);
        var pipes = Task.WhenAll(stdout, stderr, stdin);
        var completed = false;
        try
        {
            stdin.WaitAsync(token).GetAwaiter().GetResult();
            var remaining = timeoutMs > 0 ? (int)Math.Max(0, timeoutMs - elapsed.ElapsedMilliseconds) : Timeout.Infinite;
            if (waitForExit(remaining))
            {
                // Exit alone does not guarantee EOF: another process can still own a pipe end.
                pipes.WaitAsync(token).GetAwaiter().GetResult();
                var result = new ProcessRunResult(getExitCode(), stdout.Result, stderr.Result);
                completed = true;
                return result;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Return the same timeout result during stdin, process execution, or output capture.
        }
        finally
        {
            if (!completed)
            {
                cancellation.Cancel();
                try
                {
                    terminate();
                }
                catch (Exception)
                {
                    // Best effort, including when the child already exited.
                }

                // Abort stdin without retrying a synchronous flush of data the child didn't read.
                inputHandle?.Dispose();
                input?.BaseStream.Dispose();
                _ = pipes.ContinueWith(
                    t => { _ = t.Exception; },
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }

        return new ProcessRunResult(124, stdout.IsCompletedSuccessfully ? stdout.Result : string.Empty, "Script timed out.");
    }

    private static async Task WriteInputAsync(StreamWriter writer, string? text, CancellationToken token)
    {
        if (text is not null)
        {
            await writer.WriteAsync(text.AsMemory(), token).ConfigureAwait(false);
        }

        await writer.FlushAsync(token).ConfigureAwait(false);
        writer.Close();
    }
}
