// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Hosts.Tests
{
    // VSTest loads the test DLL without activating the apphost's self-contained WinRT manifest.
    // Activate that generated manifest on the thread which creates the WinUI objects.
    internal sealed class WinUIActivationContext : IDisposable
    {
        private readonly IntPtr _handle;
        private readonly UIntPtr _cookie;
        private bool _disposed;

        public WinUIActivationContext()
        {
            var executable = Path.ChangeExtension(typeof(WinUIActivationContext).Assembly.Location, ".exe");
            var context = new ActCtx
            {
                Size = (uint)Marshal.SizeOf<ActCtx>(),
                Flags = 0x00000004 | 0x00000008, // Assembly directory and manifest resource name are valid.
                Source = executable,
                AssemblyDirectory = Path.GetDirectoryName(executable),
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
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            internal static void WriteDiagnostics()
            {
                const string runtimeClass = "Microsoft.UI.Dispatching.DispatcherQueueController";
                Console.WriteLine($"AppContext.BaseDirectory={AppContext.BaseDirectory}");
                Console.WriteLine($"ProcessPath={Environment.ProcessPath}; ProcessId={Environment.ProcessId}; Apartment={System.Threading.Thread.CurrentThread.GetApartmentState()}");
                Console.WriteLine($"RuntimeBase={Environment.GetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY")}");
                Console.WriteLine($"RuntimeBasePID={Environment.GetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY_PID")}");
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name.Contains("WinRT", StringComparison.OrdinalIgnoreCase)
                    || a.GetName().Name.Contains("Interactive", StringComparison.OrdinalIgnoreCase)
                    || a.GetName().Name.Contains("WinUI", StringComparison.OrdinalIgnoreCase)))
                {
                    Console.WriteLine($"Managed={assembly.FullName}; Path={assembly.Location}");
                }

                var keyed = new ActCtxSectionData { Size = (uint)Marshal.SizeOf<ActCtxSectionData>() };
                var mapped = FindActCtxSectionString(0, IntPtr.Zero, 12, runtimeClass, ref keyed);
                Console.WriteLine($"ManifestMappingFound={mapped}; Error={Marshal.GetLastWin32Error()}; DataLength={keyed.Length}");
                PrintModules();
                var hr = WindowsCreateString(runtimeClass, (uint)runtimeClass.Length, out var className);
                Console.WriteLine($"WindowsCreateString=0x{hr:X8}");
                if (hr >= 0)
                {
                    try
                    {
                        var iid = new Guid("00000035-0000-0000-C000-000000000046");
                        hr = RoGetActivationFactory(className, ref iid, out var factory);
                        Console.WriteLine($"Native RoGetActivationFactory(IActivationFactory)=0x{hr:X8}");
                        if (factory != IntPtr.Zero)
                        {
                            Marshal.Release(factory);
                        }
                    }
                    finally
                    {
                        WindowsDeleteString(className);
                    }
                }

                PrintModules();
            }

            private static void PrintModules()
            {
                using var process = Process.GetCurrentProcess();
                foreach (ProcessModule module in process.Modules)
                {
                    if (module.ModuleName.Contains("CoreMessaging", StringComparison.OrdinalIgnoreCase)
                        || module.ModuleName.Contains("Microsoft.UI", StringComparison.OrdinalIgnoreCase)
                        || module.ModuleName.Contains("WindowsAppRuntime", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine($"Native={module.FileName}; Version={module.FileVersionInfo.FileVersion}");
                    }
                }

                var path = Path.Combine(Path.GetDirectoryName(typeof(WinUIActivationContext).Assembly.Location), "CoreMessagingXP.dll");
                using var stream = File.OpenRead(path);
                using var reader = new BinaryReader(stream);
                stream.Position = 0x3c;
                var peOffset = reader.ReadInt32();
                stream.Position = peOffset + 4;
                Console.WriteLine($"Payload={path}; Version={FileVersionInfo.GetVersionInfo(path).FileVersion}; Machine=0x{reader.ReadUInt16():X4}");
            }

            [DllImport("kernel32.dll", EntryPoint = "FindActCtxSectionStringW", CharSet = CharSet.Unicode, SetLastError = true)]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool FindActCtxSectionString(uint flags, IntPtr extension, uint section, string key, ref ActCtxSectionData data);

            [DllImport("combase.dll", CharSet = CharSet.Unicode)]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            private static extern int WindowsCreateString(string value, uint length, out IntPtr result);

            [DllImport("combase.dll")]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            private static extern int WindowsDeleteString(IntPtr value);

            [DllImport("combase.dll")]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            private static extern int RoGetActivationFactory(IntPtr name, ref Guid iid, out IntPtr factory);

            _disposed = true;
            var deactivated = DeactivateActCtx(0, _cookie);
            var error = Marshal.GetLastWin32Error();
            ReleaseActCtx(_handle);
            if (!deactivated)
            {
                throw new Win32Exception(error);
            }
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

        [StructLayout(LayoutKind.Sequential)]
        private struct ActCtxSectionData
        {
            public uint Size;
            public uint DataFormatVersion;
            public IntPtr Data;
            public uint Length;
            public IntPtr SectionGlobalData;
            public uint SectionGlobalDataLength;
            public IntPtr SectionBase;
            public uint SectionTotalLength;
            public IntPtr ActivationContext;
            public uint AssemblyRosterIndex;
        }
    }
}
