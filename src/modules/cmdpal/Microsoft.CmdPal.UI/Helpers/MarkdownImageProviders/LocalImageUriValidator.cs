// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.Helpers.MarkdownImageProviders;

internal static class LocalImageUriValidator
{
    public static bool IsAllowedLocalUri(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme.Equals("ms-appx", StringComparison.OrdinalIgnoreCase) ||
            uri.Scheme.Equals("ms-appdata", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!uri.IsFile || uri.IsUnc || !string.IsNullOrEmpty(uri.Host))
        {
            return false;
        }

        var localPath = uri.LocalPath;
        return Path.IsPathFullyQualified(localPath) && localPath[0] is not ('\\' or '/');
    }
}
