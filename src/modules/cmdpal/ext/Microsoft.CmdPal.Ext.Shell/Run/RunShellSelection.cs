// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.Ext.Run;

// Paths are hints for matching current discovery candidates, never launch instructions.
internal sealed record RunShellSelection(RunShell Shell, RunTerminal Host, string? ShellPath, string? HostPath);
