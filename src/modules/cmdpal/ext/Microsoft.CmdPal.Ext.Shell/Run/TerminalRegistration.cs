// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Windows.ApplicationModel.AppExtensions;
using Windows.Foundation.Collections;

namespace Microsoft.CmdPal.Ext.Run;

internal sealed record TerminalRegistration(string FullName, string FamilyName, string DisplayName)
{
    internal static async Task<TerminalRegistration[]> FindAsync(CancellationToken cancellationToken)
    {
        var consoles = ReadAsync("com.microsoft.windows.console.host", cancellationToken);
        var terminals = ReadAsync("com.microsoft.windows.terminal.host", cancellationToken);
        await Task.WhenAll(consoles, terminals).ConfigureAwait(false);

        return Pair(await consoles.ConfigureAwait(false), await terminals.ConfigureAwait(false));
    }

    internal static TerminalRegistration[] Pair(IEnumerable<TerminalRegistration> consoles, IEnumerable<TerminalRegistration> terminals)
    {
        // Both halves of the Windows handoff contract must belong to the same installed package.
        var packages = consoles.Select(item => item.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return terminals.Where(item => packages.Contains(item.FullName))
            .DistinctBy(item => item.FamilyName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static async Task<List<TerminalRegistration>> ReadAsync(string name, CancellationToken cancellationToken)
    {
        var extensions = await AppExtensionCatalog.Open(name).FindAllAsync().AsTask(cancellationToken).ConfigureAwait(false);
        var registrations = new List<TerminalRegistration>();
        foreach (var extension in extensions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var properties = await extension.GetExtensionPropertiesAsync().AsTask(cancellationToken).ConfigureAwait(false);
                if (properties.TryGetValue("Clsid", out var value) && value is IPropertySet clsid &&
                    clsid.TryGetValue("#text", out var text) && Guid.TryParse(text as string, out var id) && id != Guid.Empty)
                {
                    var package = extension.Package;
                    var identity = package.Id;
                    registrations.Add(new TerminalRegistration(identity.FullName, identity.FamilyName, package.DisplayName));
                }
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // A package can be removed or updated while its properties are being read.
            }
        }

        return registrations;
    }
}
