// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;

namespace Awake.Core.Native
{
    /// <summary>
    /// Reads and writes small files in one go.
    /// </summary>
    /// <remarks>
    /// These go straight to the operating system: open, one read or write, close. Awake reads at
    /// most two tiny files while it starts and this keeps that to a handful of system calls.
    /// </remarks>
    internal static unsafe class NativeFile
    {
        // Nothing Awake reads comes anywhere near this. A file that does is not one of ours.
        private const long MaximumFileSize = 16 * 1024 * 1024;

        // Where things are in BY_HANDLE_FILE_INFORMATION, counted in 32-bit values.
        private const int ByHandleFileInformationLength = 13;
        private const int LastWriteTimeLow = 5;
        private const int LastWriteTimeHigh = 6;
        private const int FileSizeHigh = 8;
        private const int FileSizeLow = 9;

        /// <summary>
        /// Reads a whole file. Other processes may read, write or replace the file meanwhile.
        /// </summary>
        /// <returns>The content, or null when the file cannot be read; <paramref name="error"/>
        /// then holds the Win32 error code.</returns>
        internal static byte[]? ReadAllBytes(string path, out int error)
        {
            return ReadAllBytes(path, out _, out error);
        }

        /// <summary>
        /// Reads a whole file and tells when it was last written, as a FILETIME.
        /// </summary>
        internal static byte[]? ReadAllBytes(string path, out long lastWriteTime, out int error)
        {
            lastWriteTime = 0;

            nint handle;
            fixed (char* pathChars = path)
            {
                handle = Bridge.CreateFileW(
                    pathChars,
                    Constants.GENERIC_READ,
                    Constants.FILE_SHARE_READ | Constants.FILE_SHARE_WRITE | Constants.FILE_SHARE_DELETE,
                    null,
                    Constants.OPEN_EXISTING,
                    Constants.FILE_ATTRIBUTE_NORMAL,
                    0);
            }

            if (handle == Constants.INVALID_HANDLE_VALUE)
            {
                error = Marshal.GetLastSystemError();
                return null;
            }

            try
            {
                // BY_HANDLE_FILE_INFORMATION, as the thirteen 32-bit values it is made of.
                uint* information = stackalloc uint[ByHandleFileInformationLength];
                if (Bridge.GetFileInformationByHandle(handle, information) == 0)
                {
                    error = Constants.ERROR_INVALID_DATA;
                    return null;
                }

                lastWriteTime = ((long)information[LastWriteTimeHigh] << 32) | information[LastWriteTimeLow];
                long size = ((long)information[FileSizeHigh] << 32) | information[FileSizeLow];
                if (size > MaximumFileSize)
                {
                    error = Constants.ERROR_INVALID_DATA;
                    return null;
                }

                byte[] content = new byte[size];
                int total = 0;

                fixed (byte* buffer = content)
                {
                    while (total < content.Length)
                    {
                        uint read;
                        if (Bridge.ReadFile(handle, buffer + total, (uint)(content.Length - total), &read, null) == 0)
                        {
                            error = Marshal.GetLastSystemError();
                            return null;
                        }

                        if (read == 0)
                        {
                            break;
                        }

                        total += (int)read;
                    }
                }

                if (total != content.Length)
                {
                    // The file shrank while it was being read.
                    Array.Resize(ref content, total);
                }

                error = Constants.ERROR_SUCCESS;
                return content;
            }
            finally
            {
                _ = Bridge.CloseHandle(handle);
            }
        }

        /// <summary>
        /// Tells when a file was last written, as a FILETIME; zero when that cannot be found out.
        /// </summary>
        internal static long GetLastWriteTime(string path)
        {
            // WIN32_FILE_ATTRIBUTE_DATA starts like BY_HANDLE_FILE_INFORMATION.
            uint* information = stackalloc uint[ByHandleFileInformationLength];

            fixed (char* pathChars = path)
            {
                if (Bridge.GetFileAttributesExW(pathChars, 0, information) == 0)
                {
                    return 0;
                }
            }

            return ((long)information[LastWriteTimeHigh] << 32) | information[LastWriteTimeLow];
        }

        /// <summary>
        /// Replaces the content of a file, creating the file when it does not exist. The file is
        /// written in place, as File.WriteAllText does, so programs that watch it see a change.
        /// </summary>
        /// <returns>Zero, or the Win32 error code.</returns>
        internal static int WriteAllBytes(string path, byte[] content)
        {
            nint handle;
            fixed (char* pathChars = path)
            {
                handle = Bridge.CreateFileW(
                    pathChars,
                    Constants.GENERIC_WRITE,
                    Constants.FILE_SHARE_READ,
                    null,
                    Constants.CREATE_ALWAYS,
                    Constants.FILE_ATTRIBUTE_NORMAL,
                    0);
            }

            if (handle == Constants.INVALID_HANDLE_VALUE)
            {
                return Marshal.GetLastSystemError();
            }

            try
            {
                fixed (byte* buffer = content)
                {
                    uint written;
                    if (Bridge.WriteFile(handle, buffer, (uint)content.Length, &written, null) == 0)
                    {
                        return Marshal.GetLastSystemError();
                    }

                    return written == content.Length ? Constants.ERROR_SUCCESS : Constants.ERROR_WRITE_FAULT;
                }
            }
            finally
            {
                _ = Bridge.CloseHandle(handle);
            }
        }
    }
}
