// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Windows.ApplicationModel.AppExtensions;
using Windows.Foundation.Collections;

namespace Microsoft.CmdPal.Ext.Run;

internal sealed record TerminalRegistration(string FullName, string FamilyName, string DisplayName)
{
    internal Guid ClassId { get; init; }

    internal Guid ConsoleClassId { get; init; }

    internal static async Task<(TerminalRegistration[] Registrations, bool IsPartial)> FindAsync(CancellationToken cancellationToken)
    {
        var consoles = ReadAsync("com.microsoft.windows.console.host", cancellationToken);
        var terminals = ReadAsync("com.microsoft.windows.terminal.host", cancellationToken);
        await Task.WhenAll(consoles, terminals).ConfigureAwait(false);

        var consoleResult = await consoles.ConfigureAwait(false);
        var terminalResult = await terminals.ConfigureAwait(false);
        return (Pair(consoleResult.Registrations, terminalResult.Registrations), consoleResult.IsPartial || terminalResult.IsPartial);
    }

    internal static TerminalRegistration[] Pair(IEnumerable<TerminalRegistration> consoles, IEnumerable<TerminalRegistration> terminals)
    {
        // Both halves of the Windows handoff contract must belong to the same installed package.
        return terminals.Join(
                consoles,
                terminal => terminal.FullName,
                console => console.FullName,
                (terminal, console) => terminal with { ConsoleClassId = console.ClassId },
                StringComparer.OrdinalIgnoreCase)
            .DistinctBy(item => item.FamilyName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static async Task<(List<TerminalRegistration> Registrations, bool IsPartial)> ReadAsync(string name, CancellationToken cancellationToken)
    {
        var extensions = await AppExtensionCatalog.Open(name).FindAllAsync().AsTask(cancellationToken).ConfigureAwait(false);
        return await ReadEntriesAsync(extensions, ReadPackageAsync, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<(List<TerminalRegistration> Registrations, bool IsPartial)> ReadEntriesAsync<T>(
        IEnumerable<T> entries,
        Func<T, CancellationToken, Task<TerminalRegistration?>> read,
        CancellationToken cancellationToken)
    {
        var registrations = new List<TerminalRegistration>();
        var isPartial = false;
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (await read(entry, cancellationToken).ConfigureAwait(false) is { } registration)
                {
                    registrations.Add(registration);
                }
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // A package can be updated while its properties are being read. Retry on the next visit.
                isPartial = true;
            }
        }

        return (registrations, isPartial);
    }

    private static async Task<TerminalRegistration?> ReadPackageAsync(AppExtension extension, CancellationToken cancellationToken)
    {
        var properties = await extension.GetExtensionPropertiesAsync().AsTask(cancellationToken).ConfigureAwait(false);
        if (properties.TryGetValue("Clsid", out var value) && value is IPropertySet clsid &&
            clsid.TryGetValue("#text", out var text) && Guid.TryParse(text as string, out var id) && id != Guid.Empty)
        {
            var package = extension.Package;
            var identity = package.Id;
            return new TerminalRegistration(identity.FullName, identity.FamilyName, package.DisplayName) { ClassId = id };
        }

        return null;
    }
}
