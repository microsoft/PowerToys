// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;

namespace PowerScripts.Core.Security;

/// <summary>
/// Launches a child process under the <b>interactive user's</b> token instead of the current
/// process' token. When PowerToys runs elevated, this drops a PowerScript back down to the ordinary
/// (non-administrator) user by borrowing the token of the shell (<c>explorer.exe</c>) — the standard
/// Windows technique for de-elevation. Standard output / error / input are redirected through
/// anonymous pipes so the caller keeps the same capture behavior it has for a normal launch.
///
/// Every failure path returns <c>null</c>: the caller must then <em>refuse to run</em> (fail closed)
/// rather than fall back to an elevated launch. Ordinary launches reuse the suspended launch and
/// job ownership below without opening a shell token.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class ShellTokenProcessLauncher
{
    /// <summary>
    /// Runs <paramref name="startInfo"/> under the shell user's token. Returns the exit code and
    /// captured streams, or <c>null</c> when the process could not be de-elevated and launched (in
    /// which case the caller must not run the script at all).
    /// </summary>
    public static ProcessRunResult? TryRun(ProcessStartInfo startInfo, string? standardInput, int timeoutMs, bool ownsDescendants) =>
        Run(startInfo, standardInput, timeoutMs, useShellToken: true, ownsDescendants);

    internal static ProcessRunResult RunAsCurrentUser(ProcessStartInfo startInfo, string? standardInput, int timeoutMs, bool ownsDescendants) =>
        Run(startInfo, standardInput, timeoutMs, useShellToken: false, ownsDescendants) ?? throw new Win32Exception();

    private static ProcessRunResult? Run(ProcessStartInfo startInfo, string? standardInput, int timeoutMs, bool useShellToken, bool ownsDescendants)
    {
        IntPtr shellToken = IntPtr.Zero;
        IntPtr primaryToken = IntPtr.Zero;
        AnonymousPipeServerStream? outPipe = null;
        AnonymousPipeServerStream? errPipe = null;
        AnonymousPipeServerStream? inPipe = null;

        try
        {
            if (useShellToken)
            {
                shellToken = OpenShellToken();
                if (shellToken == IntPtr.Zero)
                {
                    return null;
                }

                if (!DuplicateTokenEx(shellToken, TOKENQUERY | TOKENDUPLICATE | TOKENASSIGNPRIMARY, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out primaryToken) ||
                    !IsExpectedShellToken(primaryToken))
                {
                    return null;
                }
            }

            outPipe = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            errPipe = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            inPipe = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);

            var si = new STARTUPINFO
            {
                Cb = Marshal.SizeOf<STARTUPINFO>(),
                DwFlags = STARTFUSESTDHANDLES | STARTFUSESHOWWINDOW,
                WShowWindow = SWHIDE,
                HStdInput = inPipe.ClientSafePipeHandle.DangerousGetHandle(),
                HStdOutput = outPipe.ClientSafePipeHandle.DangerousGetHandle(),
                HStdError = errPipe.ClientSafePipeHandle.DangerousGetHandle(),
            };

            var commandLine = new StringBuilder(BuildCommandLine(startInfo));
            var environment = BuildEnvironmentBlock(startInfo);
            var workingDirectory = string.IsNullOrEmpty(startInfo.WorkingDirectory) ? null : startInfo.WorkingDirectory;

            using var job = new ScriptProcessJob();
            if (ownsDescendants)
            {
                job.SetKillOnClose(true);
            }

            IntPtr environmentPtr = IntPtr.Zero;
            try
            {
                environmentPtr = Marshal.StringToHGlobalUni(environment);

                const uint flags = CREATEUNICODEENVIRONMENT | CREATENOWINDOW | CREATESUSPENDED;
                var created = useShellToken ? CreateProcessWithTokenW(
                    primaryToken,
                    0,
                    null,
                    commandLine,
                    flags,
                    environmentPtr,
                    workingDirectory,
                    ref si,
                    out var pi) : CreateWithRedirectedHandles(commandLine, flags, environmentPtr, workingDirectory, si, out pi);

                if (!created)
                {
                    throw new Win32Exception();
                }

                try
                {
                    // Attach before any script code runs, including code that starts a child and exits.
                    if (!job.TryAttach(pi.HProcess) || ResumeThread(pi.HThread) == uint.MaxValue)
                    {
                        var failure = new Win32Exception();
                        TerminateProcess(pi.HProcess, 124);
                        throw failure;
                    }

                    // Release our inheritable copies of the child ends so the pipes can report EOF.
                    outPipe.DisposeLocalCopyOfClientHandle();
                    errPipe.DisposeLocalCopyOfClientHandle();
                    inPipe.DisposeLocalCopyOfClientHandle();

                    using var output = new StreamReader(outPipe, startInfo.StandardOutputEncoding ?? Encoding.UTF8);
                    using var error = new StreamReader(errPipe, startInfo.StandardErrorEncoding ?? Encoding.UTF8);
                    var input = new StreamWriter(inPipe, startInfo.StandardInputEncoding ?? new UTF8Encoding(false));
                    var result = ProcessPipeCapture.Collect(
                        output,
                        error,
                        input,
                        standardInput,
                        timeoutMs,
                        remaining => WaitForSingleObject(pi.HProcess, unchecked((uint)remaining)) == WAITOBJECT0,
                        () => GetExitCodeProcess(pi.HProcess, out var code) ? code : throw new Win32Exception(),
                        () =>
                        {
                            if (ownsDescendants)
                            {
                                job.Terminate();
                            }
                            else
                            {
                                // A failed control request must not force-detach the daemon's VHD.
                                TerminateProcess(pi.HProcess, 124);
                            }
                        });
                    if (ownsDescendants && result.ExitCode == 0)
                    {
                        job.SetKillOnClose(false);
                    }

                    return result;
                }
                finally
                {
                    CloseHandle(pi.HThread);
                    CloseHandle(pi.HProcess);
                }
            }
            finally
            {
                if (environmentPtr != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(environmentPtr);
                }
            }
        }
        catch (Exception) when (useShellToken)
        {
            return null;
        }
        finally
        {
            outPipe?.Dispose();
            errPipe?.Dispose();
            inPipe?.Dispose();
            if (primaryToken != IntPtr.Zero)
            {
                CloseHandle(primaryToken);
            }

            if (shellToken != IntPtr.Zero)
            {
                CloseHandle(shellToken);
            }
        }
    }

    private static bool CreateWithRedirectedHandles(StringBuilder command, uint flags, IntPtr environment, string? directory, STARTUPINFO info, out PROCESS_INFORMATION process)
    {
        // bInheritHandles is required for redirection; do not inherit unrelated handles from this Host.
        nuint size = 0;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
        var attributes = Marshal.AllocHGlobal(checked((int)size));
        try
        {
            if (!InitializeProcThreadAttributeList(attributes, 1, 0, ref size))
            {
                throw new Win32Exception();
            }

            var handles = Marshal.AllocHGlobal(3 * IntPtr.Size);
            try
            {
                Marshal.Copy(new[] { info.HStdInput, info.HStdOutput, info.HStdError }, 0, handles, 3);
                const int handleList = 0x20002;
                if (!UpdateProcThreadAttribute(attributes, 0, handleList, handles, (nuint)(3 * IntPtr.Size), IntPtr.Zero, IntPtr.Zero))
                {
                    throw new Win32Exception();
                }

                info.Cb = Marshal.SizeOf<STARTUPINFOEX>();
                var startup = new STARTUPINFOEX { StartupInfo = info, Attributes = attributes };
                const uint extendedStartupInfoPresent = 0x00080000;
                if (!CreateProcessW(null, command, IntPtr.Zero, IntPtr.Zero, true, flags | extendedStartupInfoPresent, environment, directory, ref startup, out process))
                {
                    throw new Win32Exception();
                }

                return true;
            }
            finally
            {
                DeleteProcThreadAttributeList(attributes);
                Marshal.FreeHGlobal(handles);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(attributes);
        }
    }

    private static IntPtr OpenShellToken()
    {
        var shellWindow = GetShellWindow();
        if (shellWindow == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        _ = GetWindowThreadProcessId(shellWindow, out var shellPid);
        if (shellPid == 0)
        {
            return IntPtr.Zero;
        }

        var shellProcess = OpenProcess(PROCESSQUERYINFORMATION, false, shellPid);
        if (shellProcess == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        try
        {
            return OpenProcessToken(shellProcess, TOKENDUPLICATE, out var token)
                ? token
                : IntPtr.Zero;
        }
        finally
        {
            CloseHandle(shellProcess);
        }
    }

    private static bool IsExpectedShellToken(IntPtr token)
    {
        // Match the Workspaces handoff policy, checking the exact primary token passed to
        // CreateProcessWithTokenW against the host process (not an impersonating thread).
        var hostToken = new IntPtr(-4); // GetCurrentProcessToken() pseudo-handle from winbase.h.
        if (!TryReadTokenDword(hostToken, TokenInformationClass.SessionId, out var hostSession) || hostSession == 0 ||
            !TryReadTokenDword(token, TokenInformationClass.SessionId, out var shellSession) || shellSession != hostSession ||
            !TryReadTokenDword(token, TokenInformationClass.Elevation, out var elevated) || elevated != 0)
        {
            return false;
        }

        var hostUser = ReadTokenSid(hostToken, TokenInformationClass.User);
        return hostUser is not null && ReadTokenSid(token, TokenInformationClass.User) is { } shellUser && hostUser.Equals(shellUser) &&
            ReadTokenSid(token, TokenInformationClass.IntegrityLevel)?.IsWellKnown(WellKnownSidType.WinMediumLabelSid) == true;
    }

    private static bool TryReadTokenDword(IntPtr token, TokenInformationClass information, out uint value) =>
        GetTokenInformation(token, information, out value, sizeof(uint), out var length) && length == sizeof(uint);

    private static SecurityIdentifier? ReadTokenSid(IntPtr token, TokenInformationClass information)
    {
        // Both TOKEN_USER and TOKEN_MANDATORY_LABEL begin with SID_AND_ATTRIBUTES.
        if (GetTokenInformation(token, information, IntPtr.Zero, 0, out var length) ||
            Marshal.GetLastWin32Error() != ErrorInsufficientBuffer || length < IntPtr.Size)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal(length);
        try
        {
            return GetTokenInformation(token, information, buffer, length, out var written) && written >= IntPtr.Size
                ? new SecurityIdentifier(Marshal.ReadIntPtr(buffer))
                : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Composes a Windows command line from the start info, quoting each argument.</summary>
    private static string BuildCommandLine(ProcessStartInfo startInfo)
    {
        var builder = new StringBuilder();
        AppendArgument(builder, startInfo.FileName);
        foreach (var argument in startInfo.ArgumentList)
        {
            builder.Append(' ');
            AppendArgument(builder, argument);
        }

        return builder.ToString();
    }

    /// <summary>Applies the standard Windows CommandLineToArgvW quoting rules to a single argument.</summary>
    private static void AppendArgument(StringBuilder builder, string argument)
    {
        if (argument.Length > 0 && !argument.AsSpan().ContainsAny(" \t\n\v\""))
        {
            builder.Append(argument);
            return;
        }

        builder.Append('"');
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            if (c == '"')
            {
                builder.Append('\\', (backslashes * 2) + 1);
                backslashes = 0;
                builder.Append('"');
                continue;
            }

            builder.Append('\\', backslashes);
            backslashes = 0;
            builder.Append(c);
        }

        builder.Append('\\', backslashes * 2);
        builder.Append('"');
    }

    /// <summary>Builds a double-null-terminated Unicode environment block from the start info.</summary>
    private static string BuildEnvironmentBlock(ProcessStartInfo startInfo)
    {
        var builder = new StringBuilder();
        foreach (var entry in startInfo.Environment.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append(entry.Key).Append('=').Append(entry.Value).Append('\0');
        }

        builder.Append('\0');
        return builder.ToString();
    }

    private const int ErrorInsufficientBuffer = 122;
    private const uint TOKENDUPLICATE = 0x0002;
    private const uint TOKENQUERY = 0x0008;
    private const uint TOKENASSIGNPRIMARY = 0x0001;
    private const uint PROCESSQUERYINFORMATION = 0x0400;
    private const uint CREATEUNICODEENVIRONMENT = 0x00000400;
    private const uint CREATENOWINDOW = 0x08000000;
    private const uint CREATESUSPENDED = 0x00000004;
    private const int STARTFUSESTDHANDLES = 0x00000100;
    private const int STARTFUSESHOWWINDOW = 0x00000001;
    private const short SWHIDE = 0;
    private const uint WAITOBJECT0 = 0x00000000;

    private enum TokenInformationClass
    {
        User = 1,
        SessionId = 12,
        Elevation = 20,
        IntegrityLevel = 25,
    }

    private enum SECURITY_IMPERSONATION_LEVEL
    {
        SecurityImpersonation = 2,
    }

    private const SECURITY_IMPERSONATION_LEVEL SecurityImpersonation = SECURITY_IMPERSONATION_LEVEL.SecurityImpersonation;

    private enum TOKEN_TYPE
    {
        TokenPrimary = 1,
    }

    private const TOKEN_TYPE TokenPrimary = TOKEN_TYPE.TokenPrimary;

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr HProcess;
        public IntPtr HThread;
        public int DwProcessId;
        public int DwThreadId;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int Cb;
        public string? LpReserved;
        public string? LpDesktop;
        public string? LpTitle;
        public int DwX;
        public int DwY;
        public int DwXSize;
        public int DwYSize;
        public int DwXCountChars;
        public int DwYCountChars;
        public int DwFillAttribute;
        public int DwFlags;
        public short WShowWindow;
        public short CbReserved2;
        public IntPtr LpReserved2;
        public IntPtr HStdInput;
        public IntPtr HStdOutput;
        public IntPtr HStdError;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetShellWindow();

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr Attributes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref nuint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr list, int flags, nuint attribute, IntPtr value, nuint size, IntPtr previous, IntPtr returned);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr list);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string? application, StringBuilder command, IntPtr processAttributes, IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment, string? directory, ref STARTUPINFOEX startup, out PROCESS_INFORMATION process);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(IntPtr token, TokenInformationClass information, out uint value, int bufferLength, out int returnLength);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(IntPtr token, TokenInformationClass information, IntPtr buffer, int bufferLength, out int returnLength);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(
        IntPtr existingToken,
        uint desiredAccess,
        IntPtr tokenAttributes,
        SECURITY_IMPERSONATION_LEVEL impersonationLevel,
        TOKEN_TYPE tokenType,
        out IntPtr newToken);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessWithTokenW(
        IntPtr hToken,
        uint dwLogonFlags,
        string? lpApplicationName,
        StringBuilder lpCommandLine,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(IntPtr hProcess, out int lpExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
