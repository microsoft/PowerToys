// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PowerScripts.Core.Manifest;

namespace PowerScripts.Core.Security;

/// <summary>Keeps the verified Windows paths and their contents stable until the interpreter exits.</summary>
public sealed class ScriptContentLease : IDisposable
{
    private readonly List<SafeFileHandle> _handles = new();

    private ScriptContentLease()
    {
    }

    public PowerScriptManifest Manifest { get; private set; } = null!;

    public static ScriptContentLease Open(PowerScriptManifest listed)
    {
        var lease = new ScriptContentLease();
        try
        {
            var directories = new Stack<DirectoryInfo>();
            for (var dir = new DirectoryInfo(listed.FolderPath); dir.Parent is not null; dir = dir.Parent)
            {
                directories.Push(dir);
            }

            foreach (var dir in directories)
            {
                // Pin each ancestor against rename/deletion before resolving its child.
                const uint openDirectoryItself = 0x02000000 | 0x00200000; // BACKUP_SEMANTICS | OPEN_REPARSE_POINT
                var handle = CreateFileW(dir.FullName, 0x80, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, openDirectoryItself, IntPtr.Zero);
                if (handle.IsInvalid)
                {
                    var error = Marshal.GetLastWin32Error();
                    handle.Dispose();
                    throw new IOException("Unable to open the script directory.", new Win32Exception(error));
                }

                lease._handles.Add(handle);
                RejectReparsePoint(dir.FullName);
            }

            var descriptor = listed.EntryFullPath + ToolDescriptorParser.DescriptorSuffix;
            foreach (var path in new[] { listed.EntryFullPath, descriptor })
            {
                lease._handles.Add(File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read));
                RejectReparsePoint(path);
            }

            var manifest = ToolDescriptorParser.TryParseFile(descriptor) ?? throw new InvalidDataException("Missing script descriptor.");
            manifest.FolderPath = listed.FolderPath;
            manifest.ScriptsRoot = listed.ScriptsRoot;
            manifest.HasDescriptor = true;
            var errors = ManifestValidator.Validate(manifest, Path.GetFileName(listed.FolderPath));
            if (!string.Equals(manifest.Id, listed.Id, StringComparison.OrdinalIgnoreCase) || errors.Count != 0)
            {
                throw new InvalidDataException("The script definition changed or is invalid. Refresh the catalogue.");
            }

            lease.Manifest = manifest;
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        for (var i = _handles.Count - 1; i >= 0; i--)
        {
            _handles[i].Dispose();
        }

        _handles.Clear();
    }

    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("Approved script paths must not traverse links or junctions.");
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr securityAttributes, FileMode disposition, uint flags, IntPtr template);
}
