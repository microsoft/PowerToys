// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using PowerScripts.Core.Manifest;
using PowerScripts.Core.Security;

namespace PowerScripts.Core.Execution;

/// <summary>
/// Runs a PowerScript authored via an explicit <c>.tool.json</c> descriptor, using its
/// <see cref="ScriptExecute"/> (<c>x-execute</c>) recipe. Unlike the header path, this is
/// language-agnostic: it launches the declared interpreter with the script directly, maps scalar
/// inputs to argv (via <c>argMap</c> or <c>--name</c>), passes selected files positionally (and via
/// <see cref="ScriptExecutor.FilesEnvironmentVariable"/>), and — for large / structured inputs —
/// writes one JSON object to stdin. Every launch goes through <see cref="ProcessRunner"/>, so a
/// descriptor script is subject to the same never-elevated guarantee as any other.
/// </summary>
public static class DescriptorExecutor
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static ScriptExecutionResult Run(
        PowerScriptManifest manifest,
        IReadOnlyList<string>? files,
        IReadOnlyDictionary<string, string?>? parameters,
        int timeoutMs = 0,
        MxcSettings? mxcSettings = null,
        string? text = null,
        JsonElement? image = null,
        JsonElement? audio = null)
    {
        var execute = manifest.Execute
            ?? throw new InvalidOperationException($"Script '{manifest.Id}' has no x-execute recipe.");

        if (execute.Command is not { Count: > 0 } command || !ManifestValidator.IsEntryRecipe(command, manifest.Entry))
        {
            return new ScriptExecutionResult { ExitCode = 2, StdErr = $"Script '{manifest.Id}' must launch its approved entry." };
        }

        if (!File.Exists(manifest.EntryFullPath))
        {
            return new ScriptExecutionResult { ExitCode = 2, StdErr = $"Script entry file not found: {manifest.EntryFullPath}" };
        }

        files ??= Array.Empty<string>();

        var psi = new ProcessStartInfo
        {
            FileName = ResolveInterpreter(command[0]),
            WorkingDirectory = manifest.FolderPath,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        // Fixed leading arguments from the recipe (command[1..]); a token that names the entry script
        // is resolved to its full path so the launch doesn't depend on the working directory.
        for (var i = 1; i < command.Count - 1; i++)
        {
            psi.ArgumentList.Add(command[i]);
        }

        if ((command[0].Equals("powershell", StringComparison.OrdinalIgnoreCase) || command[0].Equals("pwsh", StringComparison.OrdinalIgnoreCase)) &&
            !command[^2].Equals("-File", StringComparison.OrdinalIgnoreCase))
        {
            psi.ArgumentList.Add("-File");
        }

        psi.ArgumentList.Add(manifest.EntryFullPath);
        var usesJsonStdin = execute.UsesJsonStdin;
        if (!usesJsonStdin)
        {
            if (manifest.InputFormat == PowerScriptDataFormat.Text)
            {
                psi.ArgumentList.Add(FlagFor(execute, "text"));
                psi.ArgumentList.Add(text ?? string.Empty);
            }

            // Scalars go on argv: an explicit argMap flag, else --name.
            if (parameters is not null)
            {
                foreach (var (name, value) in parameters)
                {
                    psi.ArgumentList.Add(FlagFor(execute, name));
                    psi.ArgumentList.Add(value ?? string.Empty);
                }
            }

            // Files are passed positionally (the universal "operate on these paths" convention).
            foreach (var file in files)
            {
                psi.ArgumentList.Add(file);
            }
        }

        if (files.Count > 0)
        {
            psi.Environment[ScriptExecutor.FilesEnvironmentVariable] = string.Join('\n', files);
        }

        var standardInput = usesJsonStdin ? new PythonTransformInput
        {
            Text = text,
            Image = image,
            Audio = audio,
            FilePaths = files.ToList(),
            Params = parameters?.ToDictionary(pair => pair.Key, pair => pair.Value ?? string.Empty),
        }.CreateRequest(manifest).ToJsonString() : null;

        if (usesJsonStdin)
        {
            psi.StandardInputEncoding = Utf8NoBom;
        }

        var context = ProcessExecutionContext.FromManifest(manifest, files, parameters);
        var result = ProcessRunner.Run(psi, context, standardInput, timeoutMs, mxcSettings);

        return new ScriptExecutionResult
        {
            ExitCode = result.ExitCode,
            StdOut = result.StdOut,
            StdErr = DecorateExitMeaning(result, execute),
        };
    }

    /// <summary>Maps a param name to its command-line flag: the declared argMap entry, else <c>--name</c>.</summary>
    private static string FlagFor(ScriptExecute execute, string name) =>
        execute.ArgMap is not null && execute.ArgMap.TryGetValue(name, out var flag) && !string.IsNullOrWhiteSpace(flag)
            ? flag
            : "--" + name;

    /// <summary>
    /// Resolves a supported interpreter before launch, independently of the script working directory.
    /// </summary>
    private static string ResolveInterpreter(string command)
    {
        switch (command.ToLowerInvariant())
        {
            case "python":
            case "python3":
                return FirstOnPath("python.exe", "python3.exe", "py.exe") ?? throw new FileNotFoundException("Python interpreter not found.");
            case "pwsh":
            case "powershell":
                return FirstOnPath("pwsh.exe", "powershell.exe") ?? throw new FileNotFoundException("PowerShell interpreter not found.");
            default:
                throw new InvalidDataException("Unsupported PowerScripts interpreter.");
        }
    }

    private static string? FirstOnPath(params string[] fileNames)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var directories = pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var fileName in fileNames)
        {
            foreach (var directory in directories)
            {
                try
                {
                    var candidate = Path.Combine(directory.Trim(), fileName);
                    if (Path.IsPathFullyQualified(candidate) && File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch (Exception)
                {
                    // Ignore malformed PATH entries.
                }
            }
        }

        return null;
    }

    /// <summary>Appends the declared human meaning of a non-zero exit code to stderr, when present.</summary>
    private static string DecorateExitMeaning(ProcessRunResult result, ScriptExecute execute)
    {
        if (result.ExitCode == 0 || execute.ExitCodes is null)
        {
            return result.StdErr;
        }

        if (!execute.ExitCodes.TryGetValue(result.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture), out var meaning) || string.IsNullOrWhiteSpace(meaning))
        {
            return result.StdErr;
        }

        return string.IsNullOrEmpty(result.StdErr) ? meaning : $"{meaning}{Environment.NewLine}{result.StdErr}";
    }
}
