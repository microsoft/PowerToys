// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using Microsoft.PowerToys.Settings.UI.Library.Utilities;
using Microsoft.Win32.SafeHandles;

namespace PowerToys.Settings.Cli.Helpers;

internal static class RunnerModuleStateClient
{
    public static void SetModuleEnabled(string moduleName, bool enabled)
    {
        using var ownProcess = Process.GetCurrentProcess();
        var runnerPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "PowerToys.exe"));
        var candidates = new List<int>();
        foreach (var runner in Process.GetProcessesByName("PowerToys"))
        {
            using (runner)
            {
                if (!IsMatchingRunner(runner, ownProcess.SessionId, runnerPath))
                {
                    continue;
                }

                candidates.Add(runner.Id);
            }
        }

        if (candidates.Count == 0)
        {
            throw new InvalidOperationException("Start PowerToys from this installation before enabling or disabling a module.");
        }

        Send(candidates, ownProcess.SessionId, moduleName, enabled);
    }

    internal static bool IsMatchingRunner(Process runner, int sessionId, string expectedPath)
    {
        try
        {
            if (runner.SessionId != sessionId)
            {
                return false;
            }

            using var process = OpenProcess(0x1000, false, (uint)runner.Id);
            var imagePath = new StringBuilder(32768);
            var imagePathLength = imagePath.Capacity;
            return !process.IsInvalid && QueryFullProcessImageName(process, 0, imagePath, ref imagePathLength) &&
                string.Equals(imagePath.ToString(), expectedPath, StringComparison.OrdinalIgnoreCase);
        }
        catch (InvalidOperationException)
        {
            // A Runner may exit while its process information is being inspected.
            return false;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private static void Send(IReadOnlyList<int> candidates, int sessionId, string moduleName, bool enabled)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var connection = Connect(candidates, timeout.Token);
            using var pipe = connection.Pipe;
            var runnerPid = connection.RunnerPid;
            using var identity = WindowsIdentity.GetCurrent();
            var userSid = identity.User?.Value ?? throw new InvalidOperationException("Cannot determine the current user.");
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverPid) || serverPid != (uint)runnerPid ||
                !NamedPipePeerVerification.TryVerifyServer(pipe, "PowerToys.exe", userSid, sessionId, false, out _))
            {
                throw new InvalidOperationException("The running PowerToys instance is not from this installation or could not be authenticated.");
            }

            var runnerPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "PowerToys.exe"));
            using var serverProcess = OpenProcess(0x1000, false, serverPid);
            var imagePath = new StringBuilder(32768);
            var imagePathLength = imagePath.Capacity;
            if (serverProcess.IsInvalid || !QueryFullProcessImageName(serverProcess, 0, imagePath, ref imagePathLength) ||
                !string.Equals(imagePath.ToString(), runnerPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The running PowerToys instance is from a different installation.");
            }

            var runnerVersion = FileVersionInfo.GetVersionInfo(runnerPath);
            var cliVersion = FileVersionInfo.GetVersionInfo(Environment.ProcessPath!);
            if (runnerVersion.FileMajorPart != cliVersion.FileMajorPart ||
                runnerVersion.FileMinorPart != cliVersion.FileMinorPart ||
                runnerVersion.FileBuildPart != cliVersion.FileBuildPart ||
                runnerVersion.FilePrivatePart != cliVersion.FilePrivatePart)
            {
                throw new InvalidOperationException("The Settings CLI and Runner versions do not match.");
            }

            pipe.ReadMode = PipeTransmissionMode.Message;
            var nativeName = SettingsCliHelper.GetNativeModuleName(moduleName);
            var payload = Encoding.Unicode.GetBytes(JsonSerializer.Serialize(new System.Collections.Generic.Dictionary<string, bool> { [nativeName] = enabled }));
            pipe.WriteAsync(payload, timeout.Token).AsTask().GetAwaiter().GetResult();

            var buffer = new byte[4096];
            var length = 0;
            do
            {
                var read = pipe.ReadAsync(buffer.AsMemory(length), timeout.Token).AsTask().GetAwaiter().GetResult();
                if (read == 0 || length + read == buffer.Length)
                {
                    throw new IOException("Runner returned an incomplete or oversized response.");
                }

                length += read;
            }
            while (!pipe.IsMessageComplete);

            if (length % 2 != 0)
            {
                throw new IOException("Runner returned an invalid response encoding.");
            }

            var response = Encoding.Unicode.GetString(buffer, 0, length);
            pipe.WriteAsync(new byte[] { 1, 0 }, timeout.Token).AsTask().GetAwaiter().GetResult();
            ValidateResponse(response);
        }
        catch (OperationCanceledException ex)
        {
            throw new InvalidOperationException("PowerToys did not acknowledge the request in time. It may be starting, shutting down, or incompatible. Check the module status before retrying.", ex);
        }
    }

    internal static (NamedPipeClientStream Pipe, int RunnerPid) Connect(IReadOnlyList<int> candidates, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var runnerPid in candidates)
            {
                var pipeName = $@"\\.\pipe\powertoys_settings_cli_{runnerPid}";

                // GENERIC_WRITE includes FILE_CREATE_PIPE_INSTANCE. Request only data,
                // attribute and synchronization rights, with an identification-only token.
                var handle = CreateFile(pipeName, 0x100183, 0, IntPtr.Zero, 3, 0x40110000, IntPtr.Zero);
                if (!handle.IsInvalid)
                {
                    try
                    {
                        return (new NamedPipeClientStream(PipeDirection.InOut, true, handle), runnerPid);
                    }
                    catch
                    {
                        handle.Dispose();
                        throw;
                    }
                }

                var error = Marshal.GetLastWin32Error();
                handle.Dispose();
                if (error != 2 && error != 231)
                {
                    throw new IOException("Could not connect to the running PowerToys instance.", new Win32Exception(error));
                }
            }

            cancellationToken.WaitHandle.WaitOne(50);
        }
    }

    internal static void ValidateResponse(string response)
    {
        if (response == "applied")
        {
            return;
        }

        if (response.StartsWith("error: ", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(response[7..]);
        }

        throw new IOException("Runner returned an invalid module-state acknowledgement.");
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder imageName, ref int size);

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafePipeHandle CreateFile(string name, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flags, IntPtr templateFile);
}
