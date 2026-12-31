// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.Helpers;

internal sealed class EnvironmentSnapshot
{
    public Dictionary<string, string> Variables { get; }

    // Windows can leave references in REG_SZ PATH entries unexpanded in the inherited environment.
    public string? LiteralPath { get; set; }

    public EnvironmentSnapshot(Dictionary<string, string> variables)
    {
        Variables = variables;
    }
}
