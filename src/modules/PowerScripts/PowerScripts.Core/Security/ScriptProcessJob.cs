// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PowerScripts.Core.Security;

internal sealed class ScriptProcessJob : IDisposable
{
    private readonly SafeFileHandle _handle = CreateJobObjectW(IntPtr.Zero, null);

    internal bool TryAttach(IntPtr process) => !_handle.IsInvalid && AssignProcessToJobObject(_handle, process);

    internal void Terminate()
    {
        if (!TerminateJobObject(_handle, 124))
        {
            throw new Win32Exception();
        }
    }

    // Successful launches retain their usual lifetime (including the reusable MXC daemon).
    public void Dispose() => _handle.Dispose();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);
}
