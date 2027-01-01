// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using PowerScripts.Client;
using PowerScripts.Core.Storage;

namespace PowerScripts.Core.Security;

/// <summary>Validates every terminal host action against the currently accepted global scopes.</summary>
public static class HostActionPolicy
{
    public static void Authorize(JsonElement request, SandboxAccessSettings access, string scriptsRoot)
    {
        PowerScripts.Core.Cli.CliActionProvider.CheckDuplicateProperties(request);
        SandboxAccessPolicy.Validate(access);
        var action = request.GetProperty("action").GetString();
        var data = request.GetProperty("data");
        var desktop = access.Desktop;
        string[] fields = action switch
        {
            "notify" or "show-dialog" => ["title", "message"],
            "launch-application" => ["application"],
            "open-file" => ["application", "path"],
            "open-url" => ["application", "url"],
            "registry-read" => ["key", "name"],
            "registry-write" => ["key", "name", "kind", "value"],
            _ => throw new InvalidDataException("Unknown host action."),
        };
        if (data.ValueKind != JsonValueKind.Object ||
            data.EnumerateObject().Count() != fields.Length ||
            fields.Any(field => !data.TryGetProperty(field, out _)))
        {
            throw new InvalidDataException("The host action has missing or unrecognized arguments.");
        }

        if (action is "notify" or "show-dialog")
        {
            if (action == "notify" ? !desktop.AllowNotifications : !desktop.AllowDialogs)
            {
                throw new InvalidDataException("This host notification/dialog permission has not been accepted.");
            }

            _ = Text(data, "title", 63);
            _ = Text(data, "message", action == "notify" ? 255 : 4096);
            return;
        }

        if (action is "registry-read" or "registry-write")
        {
            if (!desktop.AllowRegistryAccess)
            {
                throw new InvalidDataException("Host registry access is blocked by the global restriction.");
            }

            var key = Text(data, "key", 1024);
            _ = Text(data, "name", 256, allowEmpty: true);
            if (!SandboxAccessPolicy.MatchesRegistryKey(
                key,
                action == "registry-read" ? desktop.RegistryReadKeys : desktop.RegistryWriteKeys))
            {
                throw new InvalidDataException("The host registry key is outside the accepted scope.");
            }

            if (action == "registry-write")
            {
                var kind = Text(data, "kind", 16);
                var value = data.GetProperty("value");
                if (kind == "string")
                {
                    _ = Text(data, "value", 4096, allowEmpty: true);
                }
                else if (kind == "dword" ? !value.TryGetInt32(out _) : kind == "qword" ? !value.TryGetInt64(out _) : true)
                {
                    throw new InvalidDataException("Registry values support only bounded string, signed DWORD or QWORD data.");
                }
            }

            return;
        }

        var application = SandboxAccessPolicy.NormalizePath(Text(data, "application", 32767));
        if (!desktop.AllowApplicationLaunch ||
            !desktop.AllowedApplications.Select(SandboxAccessPolicy.NormalizePath).Contains(application, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The host application is not explicitly approved.");
        }

        SandboxAccessPolicy.RequireExistingPath(application);
        if (!File.Exists(application))
        {
            throw new InvalidDataException("Approved applications must be existing executable files.");
        }

        if (action == "open-file")
        {
            var path = SandboxAccessPolicy.NormalizePath(Text(data, "path", 32767));
            SandboxAccessPolicy.RequireExistingPath(path);
            if (!File.Exists(path) || !SandboxAccessPolicy.MatchesPath(path, desktop.AllowedFilePaths) ||
                SandboxAccessPolicy.MatchesPath(path, access.Filesystem.BlockedPaths) ||
                (!string.IsNullOrWhiteSpace(scriptsRoot) && SandboxAccessPolicy.IsSameOrChild(path, scriptsRoot)) ||
                (SettingsStore.Current is FileSettingsStore store && SandboxAccessPolicy.IsSameOrChild(path, store.BaseDirectory)) ||
                !new[] { ".txt", ".md", ".pdf", ".png", ".bmp", ".jpg", ".jpeg", ".gif", ".csv", ".json", ".log", ".docx", ".xlsx", ".pptx" }
                    .Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Only approved document/image files outside protected or read-blocked paths may be opened.");
            }
        }
        else if (action == "open-url")
        {
            var url = Text(data, "url", 4096);
            if (url.Any(char.IsControl) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0 ||
                !desktop.AllowedUrlHosts.Select(SandboxAccessPolicy.NormalizeHost).Contains(
                    SandboxAccessPolicy.NormalizeHost(uri.IdnHost), StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Only HTTP(S) URLs with an approved initial host and no credentials may be opened.");
            }
        }
    }

    private static string Text(JsonElement data, string name, int maximum, bool allowEmpty = false)
    {
        var value = data.GetProperty(name);
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { } text ||
            text.Length > maximum || (!allowEmpty && string.IsNullOrWhiteSpace(text)) || text.Contains('\0'))
        {
            throw new InvalidDataException($"Invalid or oversized host-action argument: {name}.");
        }

        return text;
    }
}
