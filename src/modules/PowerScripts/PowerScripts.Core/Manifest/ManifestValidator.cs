// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Text;
using PowerScripts.Core.Cli;

namespace PowerScripts.Core.Manifest;

/// <summary>
/// Validates a parsed manifest. Returns human-readable errors rather than throwing so the registry
/// can skip a single bad script without failing the whole catalogue.
///
/// A script's <c>id</c> is its portable identity and is intentionally decoupled from the folder it
/// happens to live in: this lets a script keep a stable id when it is shared, downloaded from a
/// community catalogue, or dropped into a differently-named folder to avoid a local name clash.
/// Uniqueness of ids across the catalogue is enforced by the registry, not here.
/// </summary>
public static class ManifestValidator
{
    public static IReadOnlyList<string> Validate(PowerScriptManifest manifest, string folderName)
    {
        _ = folderName;
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(manifest.Id))
        {
            errors.Add("'id' is required.");
        }
        else if (!IsValidId(manifest.Id))
        {
            // The id is embedded unquoted into shell-verb commands and native context-menu args, and
            // is parsed by splitting on spaces, so restrict it to a safe, portable character set.
            errors.Add("'id' may only contain letters, digits, '.', '_' or '-'.");
        }

        if (string.IsNullOrWhiteSpace(manifest.Name))
        {
            errors.Add("'name' is required.");
        }

        if (manifest.Id is { Length: > 128 } || !IsSingleLine(manifest.Name, 128) ||
            !IsSingleLine(manifest.Publisher, 128) || !IsSingleLine(manifest.Source, 256))
        {
            errors.Add("Consent metadata must be single-line text without control or format characters (id, title and publisher: 128 characters; source: 256).");
        }

        if (string.IsNullOrWhiteSpace(manifest.Entry))
        {
            errors.Add("'entry' is required.");
        }
        else if (!string.IsNullOrEmpty(manifest.FolderPath) && !File.Exists(manifest.EntryFullPath))
        {
            errors.Add($"entry script not found: '{manifest.Entry}'.");
        }

        if (manifest.InputFormat is { } inputFormat && !ScriptIo.IsSupported(inputFormat))
        {
            errors.Add("'inputSchema' must describe none, text, files, image, or audio.");
        }

        if (manifest.OutputFormat is { } outputFormat && !ScriptIo.IsSupported(outputFormat))
        {
            errors.Add("'outputSchema' must describe none, text, files, image, or audio.");
        }

        if (manifest.Input is not null)
        {
            if (manifest.Input.Extensions.Count == 0)
            {
                errors.Add("file scripts must declare 'input.extensions'.");
            }

            if (manifest.Input is { MinFiles: < 0 })
            {
                errors.Add("'files.minItems' cannot be negative.");
            }

            if (manifest.Input.MaxFiles < 0 ||
                manifest.Input.MaxFiles < manifest.Input.MinFiles)
            {
                errors.Add("'input.maxFiles' must be omitted (unbounded) or >= minFiles.");
            }
        }

        if (manifest.Capabilities.Any(value => string.IsNullOrWhiteSpace(value) || !IsSingleLine(value, 384)) ||
            manifest.Capabilities.Sum(value => (long)value.Length) + (2L * Math.Max(manifest.Capabilities.Count - 1, 0)) > 384)
        {
            errors.Add("Each 'capabilities' entry must be a non-empty, single-line name without control or format characters; the full list must fit in 384 characters.");
        }

        if (manifest.Execute is { } execute)
        {
            if (execute.Provider is not null)
            {
                errors.AddRange(CliActionProvider.Validate(manifest));
            }
            else if (execute.Command is not { Count: > 0 } command ||
                command.Any(token => token is null || token.Contains('\0')) ||
                string.IsNullOrWhiteSpace(command[0]))
            {
                errors.Add("'x-execute.command' must contain an executable and valid argument tokens.");
            }
            else if (!IsEntryRecipe(command, manifest.Entry))
            {
                errors.Add("'x-execute.command' must launch the descriptor's own entry with a supported interpreter.");
            }

            if (execute.Provider is null && execute.Stdin is not null && !execute.UsesJsonStdin)
            {
                errors.Add("'x-execute.stdin' must be 'json' or omitted.");
            }
        }

        if (manifest.Runtime == ScriptRuntime.PowerToysOperation && manifest.Execute?.Provider is null)
        {
            errors.Add("PowerToys operation entries require their execution provider.");
        }

        ValidateParameters(manifest, errors);
        errors.AddRange(HostCliBroker.Validate(manifest));
        errors.AddRange(PowerScripts.Core.Security.HostActionInvocation.Validate(manifest));

        return errors;
    }

    internal static bool IsEntryRecipe(IReadOnlyList<string> command, string entry)
    {
        if (command.Count < 2 || !string.Equals(command[^1], entry, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var args = command.Skip(1).Take(command.Count - 2).ToArray();
        switch (command[0].ToLowerInvariant())
        {
            case "python":
            case "python3":
                return Path.GetExtension(entry).Equals(".py", StringComparison.OrdinalIgnoreCase) && args.All(arg => arg is "-I" or "-B" or "-u");
            case "powershell":
            case "pwsh":
                if (!Path.GetExtension(entry).Equals(".ps1", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                for (var i = 0; i < args.Length; i++)
                {
                    switch (args[i].ToLowerInvariant())
                    {
                        case "-noprofile":
                        case "-noninteractive":
                            break;
                        case "-executionpolicy" when i + 1 < args.Length && args[i + 1].Equals("Bypass", StringComparison.OrdinalIgnoreCase):
                            i++;
                            break;
                        case "-file" when i == args.Length - 1:
                            break;
                        default:
                            return false;
                    }
                }

                return true;
            default:
                return false;
        }
    }

    private static bool IsSingleLine(string? value, int maxLength) =>
        value is null || (value.Length <= maxLength && !value.EnumerateRunes().Any(rune =>
            Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator));

    private static bool IsValidId(string id)
    {
        foreach (var c in id)
        {
            var ok = (c >= 'A' && c <= 'Z')
                || (c >= 'a' && c <= 'z')
                || (c >= '0' && c <= '9')
                || c is '.' or '_' or '-';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    private static void ValidateParameters(PowerScriptManifest manifest, List<string> errors)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in manifest.Parameters)
        {
            if (string.IsNullOrWhiteSpace(p.Name))
            {
                errors.Add("each parameter must have a non-empty 'name'.");
                continue;
            }

            if (!seen.Add(p.Name))
            {
                errors.Add($"duplicate parameter name '{p.Name}'.");
            }

            var type = p.Type ?? string.Empty;
            var known = type.Equals(ScriptParameter.ParameterTypeString, StringComparison.OrdinalIgnoreCase)
                || type.Equals(ScriptParameter.ParameterTypeInt, StringComparison.OrdinalIgnoreCase)
                || type.Equals(ScriptParameter.ParameterTypeBool, StringComparison.OrdinalIgnoreCase)
                || type.Equals(ScriptParameter.ParameterTypeChoice, StringComparison.OrdinalIgnoreCase)
                || type.Equals(ScriptParameter.ParameterTypeFile, StringComparison.OrdinalIgnoreCase);
            if (!known)
            {
                errors.Add($"parameter '{p.Name}' has unknown type '{p.Type}' (expected string, int, bool, choice or file).");
                continue;
            }

            if (p.IsChoice)
            {
                if (p.Options.Count == 0)
                {
                    errors.Add($"choice parameter '{p.Name}' must declare at least one 'options' value.");
                }
                else if (!string.IsNullOrEmpty(p.Default) &&
                    !p.Options.Contains(p.Default, StringComparer.Ordinal))
                {
                    errors.Add($"choice parameter '{p.Name}' has a default '{p.Default}' that is not one of its options.");
                }
            }

            if (p.IsInt)
            {
                if (p.Min is { } min && p.Max is { } max && max < min)
                {
                    errors.Add($"int parameter '{p.Name}' has max < min.");
                }

                if (!string.IsNullOrEmpty(p.Default))
                {
                    if (!int.TryParse(p.Default, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                    {
                        errors.Add($"int parameter '{p.Name}' has a non-integer default '{p.Default}'.");
                    }
                    else if ((p.Min is { } minimum && number < minimum) || (p.Max is { } maximum && number > maximum))
                    {
                        errors.Add($"int parameter '{p.Name}' has a default outside its declared bounds.");
                    }
                }
            }

            if (p.IsBool && !string.IsNullOrEmpty(p.Default) && !bool.TryParse(p.Default, out _))
            {
                errors.Add($"bool parameter '{p.Name}' must have a true or false default.");
            }
        }
    }
}
