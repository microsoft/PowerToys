// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Buffers.Binary;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32.SafeHandles;
using Windows.ApplicationModel;
using Windows.Management.Deployment;
using Windows.Win32;

namespace Microsoft.CmdPal.Ext.Run;

internal sealed record RunPackageAlias(string Family, string Application, string Target)
{
    internal static unsafe RunPackageAlias? Read(SafeFileHandle handle)
    {
        Span<byte> data = new byte[16 * 1024];
        if (!PInvoke.DeviceIoControl(handle, PInvoke.FSCTL_GET_REPARSE_POINT, default, data, out var length, null))
        {
            throw new IOException();
        }

        return Parse(data[..(int)length]);
    }

    internal static RunPackageAlias? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(data) != PInvoke.IO_REPARSE_TAG_APPEXECLINK)
        {
            return null;
        }

        // As in the Apps extension, alias layouts 2 and 3 begin with the family, AUMID and target.
        // Never interpret a partial or unfamiliar app link as a standalone executable.
        if (data.Length < 14 || (data.Length & 1) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(data[4..]) != data.Length - 8 ||
            BinaryPrimitives.ReadUInt32LittleEndian(data[8..]) is not (2 or 3))
        {
            throw new InvalidDataException();
        }

        var fields = Encoding.Unicode.GetString(data[12..]).Split('\0', 4);
        if (fields.Length != 4 || fields[0].Length == 0 || !fields[1].StartsWith(fields[0] + "!", StringComparison.OrdinalIgnoreCase) ||
            fields[1].Length == fields[0].Length + 1 || !Path.IsPathFullyQualified(fields[2]))
        {
            throw new InvalidDataException();
        }

        return new RunPackageAlias(fields[0], fields[1][(fields[0].Length + 1)..], fields[2]);
    }

    internal bool Verify(string alias, string target)
    {
        // A WindowsApps file name or a cached family name alone does not identify a package.
        foreach (var package in new PackageManager().FindPackagesForUser(string.Empty, Family))
        {
            if (!package.Id.FamilyName.Equals(Family, StringComparison.OrdinalIgnoreCase) || package.IsResourcePackage || package.IsFramework)
            {
                continue;
            }

            var root = package.InstalledPath;
            if (string.IsNullOrEmpty(root) || !target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var reader = XmlReader.Create(Path.Combine(root, "AppxManifest.xml"), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            if (!MatchesManifest(XDocument.Load(reader), Path.GetFileName(alias), Path.GetRelativePath(root, target)) || !package.Status.VerifyIsOK())
            {
                throw new InvalidDataException();
            }

            return !package.IsDevelopmentMode && package.SignatureKind is PackageSignatureKind.System or PackageSignatureKind.Store or PackageSignatureKind.Enterprise;
        }

        throw new InvalidDataException();
    }

    internal bool MatchesManifest(XDocument manifest, string alias, string relativeTarget)
    {
        foreach (var app in manifest.Descendants().Where(node => node.Name.LocalName == "Application" && (string?)node.Attribute("Id") == Application))
        {
            foreach (var extension in app.Descendants().Where(node => node.Name.LocalName == "Extension" && (string?)node.Attribute("Category") == "windows.appExecutionAlias"))
            {
                var executable = (string?)extension.Attribute("Executable") ?? (string?)app.Attribute("Executable");
                if (string.Equals(executable?.Replace('/', '\\'), relativeTarget, StringComparison.OrdinalIgnoreCase) &&
                    extension.Descendants().Any(node => node.Name.LocalName == "ExecutionAlias" && string.Equals((string?)node.Attribute("Alias"), alias, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
