// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using PowerScripts.Core.Security;

namespace PowerScripts.Host;

internal static class HostActionWorker
{
    internal static int Run()
    {
        if (!OperatingSystem.IsWindows() || ProcessElevation.IsElevated)
        {
            throw new InvalidOperationException("Host actions require standard-user Windows rights.");
        }

        var buffer = new char[16385];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = System.Console.In.Read(buffer, length, buffer.Length - length);
            if (read == 0)
            {
                break;
            }

            length += read;
        }

        if (length == buffer.Length)
        {
            throw new InvalidDataException("The host action exceeds 16 KiB.");
        }

        using var document = JsonDocument.Parse(new string(buffer, 0, length), new JsonDocumentOptions { MaxDepth = 8 });
        var request = document.RootElement;
        if (request.ValueKind != JsonValueKind.Object || request.EnumerateObject().Count() != 3 ||
            !request.TryGetProperty("scriptsRoot", out var scriptsRoot) || scriptsRoot.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException("Invalid host-action worker request.");
        }

        var settings = MxcSettings.Load();
        HostActionPolicy.Authorize(request, MxcPolicyResolver.Resolve(settings).Access, scriptsRoot.GetString()!);
        var action = request.GetProperty("action").GetString();
        var data = request.GetProperty("data");
        string Text(string name) => data.GetProperty(name).GetString()!;

        switch (action)
        {
            case "show-dialog":
                var result = MessageBoxW(IntPtr.Zero, Text("message"), Text("title"), 0x00010040);
                if (result == 0)
                {
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                }

                break;
            case "notify":
                ShowNotification(Text("title"), Text("message"));
                break;
            case "registry-read":
                using (var key = Registry.CurrentUser.OpenSubKey(SandboxAccessPolicy.NormalizeRegistryKey(Text("key"))[5..], writable: false))
                {
                    var value = key?.GetValue(Text("name"), null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (value is not (string or int or long) || (value is string text && text.Length > 4096))
                    {
                        throw new InvalidDataException("The registry value is absent or has an unsupported type/size.");
                    }

                    System.Console.Out.Write(JsonSerializer.Serialize(value));
                }

                break;
            case "registry-write":
                using (var key = Registry.CurrentUser.CreateSubKey(SandboxAccessPolicy.NormalizeRegistryKey(Text("key"))[5..], writable: true))
                {
                    var value = data.GetProperty("value");
                    var kind = Text("kind");
                    object typedValue = kind switch
                    {
                        "string" => (object)value.GetString()!,
                        "dword" => value.GetInt32(),
                        _ => value.GetInt64(),
                    };
                    var valueKind = kind switch
                    {
                        "string" => RegistryValueKind.String,
                        "dword" => RegistryValueKind.DWord,
                        _ => RegistryValueKind.QWord,
                    };
                    key.SetValue(Text("name"), typedValue, valueKind);
                }

                break;
            default:
                var application = SandboxAccessPolicy.NormalizePath(Text("application"));
                using (var image = new FileStream(application, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var start = new ProcessStartInfo(application)
                    {
                        UseShellExecute = false,
                        WorkingDirectory = Path.GetDirectoryName(application)!,
                    };
                    if (action == "open-file")
                    {
                        start.ArgumentList.Add(SandboxAccessPolicy.NormalizePath(Text("path")));
                    }
                    else if (action == "open-url")
                    {
                        start.ArgumentList.Add(new Uri(Text("url"), UriKind.Absolute).AbsoluteUri);
                    }

                    using var child = Process.Start(start) ?? throw new InvalidOperationException("The approved host application could not start.");
                }

                break;
        }

        return 0;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void ShowNotification(string title, string message)
    {
        var window = CreateWindowExW(0, "STATIC", string.Empty, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (window == IntPtr.Zero)
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        var data = new NotificationData
        {
            Size = (uint)Marshal.SizeOf<NotificationData>(),
            Window = window,
            Id = 1,
            Flags = 0x12,
            Icon = LoadIconW(IntPtr.Zero, new IntPtr(32516)),
            Tip = string.Empty,
            Info = message,
            Title = title,
            InfoFlags = 0x81,
            Timeout = 5000,
        };
        try
        {
            if (!Shell_NotifyIconW(0, ref data))
            {
                throw new InvalidOperationException("Windows refused the host notification.");
            }

            var elapsed = Stopwatch.StartNew();
            while (elapsed.ElapsedMilliseconds < 5000)
            {
                while (PeekMessageW(out var nativeMessage, IntPtr.Zero, 0, 0, 1))
                {
                    TranslateMessage(ref nativeMessage);
                    DispatchMessageW(ref nativeMessage);
                }

                Thread.Sleep(50);
            }
        }
        finally
        {
            Shell_NotifyIconW(2, ref data);
            DestroyWindow(window);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint extendedStyle, string className, string name, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr instance, IntPtr name);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint operation, ref NotificationData data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessageW(out NativeMessage message, IntPtr window, uint first, uint last, uint remove);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref NativeMessage message);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DispatchMessageW(ref NativeMessage message);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotificationData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint Callback;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Info;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string Title;
        public uint InfoFlags;
        public Guid Item;
        public IntPtr BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr Window;
        public uint Message;
        public UIntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }
}
