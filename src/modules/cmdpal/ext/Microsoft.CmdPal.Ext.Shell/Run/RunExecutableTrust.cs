// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.Ext.Run;

internal sealed class RunExecutableTrust
{
    private readonly Func<string, string?, RunExecutableResolver.Lease?> _open;
    private readonly HashSet<RunApproval> _approved = [];
    private readonly Lock _gate = new();

    internal RunExecutableTrust(Func<string, string?, RunExecutableResolver.Lease?> open)
    {
        _open = open;
    }

    internal static RunExecutableTrust Session { get; } = new(RunExecutableResolver.Open);

    internal RunExecutableResolver.Lease? OpenShell(RunShell shell)
    {
        return _open(shell.Executable, null);
    }

    internal RunExecutableResolver.Lease? OpenHost(RunTerminal host)
    {
        return host.Executable is null ? null : _open(host.Executable, RunShellCatalog.ExpectedFamily(host));
    }

    internal bool IsApproved(RunApproval request)
    {
        if (request.Shell.IsProtected && request.Host is not { IsProtected: false } &&
            request.ShellFlags is null && request.HostFlags is null)
        {
            return true;
        }

        lock (_gate)
        {
            return _approved.Contains(request);
        }
    }

    internal void Approve(RunApproval request)
    {
        lock (_gate)
        {
            _approved.Add(request);
        }
    }
}
