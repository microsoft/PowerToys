// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace FileExplorerScripts.Core;

public sealed class ScriptExecutionException(int exitCode, string diagnostics)
    : InvalidOperationException($"PowerScripts failed (exit {exitCode}). Review the script's trust, policy and runtime in PowerScripts.")
{
    public int ExitCode { get; } = exitCode;

    // User-facing details only. Do not include script output in Message, InnerException or logs.
    public string Diagnostics { get; } = diagnostics[..Math.Min(diagnostics.Length, 2048)];
}
