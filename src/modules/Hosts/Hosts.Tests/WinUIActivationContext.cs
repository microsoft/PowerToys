// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace Hosts.Tests
{
    // VSTest uses dotnet.exe rather than the test apphost, so its manifest and native
    // dependency search directory must be supplied explicitly for this WinUI test.
    internal sealed class WinUIActivationContext : IDisposable
    {
        private readonly IntPtr _handle;
        private readonly UIntPtr _cookie;
        private readonly List<IntPtr> _libraries = new();
        private bool _disposed;

        public WinUIActivationContext()
        {
            var executable = Path.ChangeExtension(typeof(WinUIActivationContext).Assembly.Location, ".exe");
            var directory = Path.GetDirectoryName(executable);
            var context = new ActCtx
            {
                Size = (uint)Marshal.SizeOf<ActCtx>(),
                Flags = 0x00000004 | 0x00000008,
                Source = executable,
                AssemblyDirectory = directory,
                ResourceName = new IntPtr(1),
            };
            _handle = CreateActCtx(ref context);
            if (_handle == new IntPtr(-1))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            if (!ActivateActCtx(_handle, out _cookie))
            {
                var error = Marshal.GetLastWin32Error();
                ReleaseActCtx(_handle);
                throw new Win32Exception(error);
            }

            try
            {
                LoadLibrary(directory, "CoreMessagingXP.dll");
                LoadLibrary(directory, "dcompi.dll");
                LoadLibrary(directory, "Microsoft.UI.Xaml.dll");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var deactivated = DeactivateActCtx(0, _cookie);
            var error = Marshal.GetLastWin32Error();
            for (var i = _libraries.Count - 1; i >= 0; i--)
            {
                NativeLibrary.Free(_libraries[i]);
            }

            ReleaseActCtx(_handle);
            if (!deactivated)
            {
                throw new Win32Exception(error);
            }
        }

        private void LoadLibrary(string directory, string name)
        {
            _libraries.Add(NativeLibrary.Load(
                Path.Combine(directory, name),
                typeof(WinUIActivationContext).Assembly,
                DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32));
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateActCtxW", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr CreateActCtx(ref ActCtx context);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ActivateActCtx(IntPtr context, out UIntPtr cookie);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeactivateActCtx(uint flags, UIntPtr cookie);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern void ReleaseActCtx(IntPtr context);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ActCtx
        {
            public uint Size;
            public uint Flags;
            public string Source;
            public ushort ProcessorArchitecture;
            public ushort LanguageId;
            public string AssemblyDirectory;
            public IntPtr ResourceName;
            public string ApplicationName;
            public IntPtr Module;
        }
    }
}
