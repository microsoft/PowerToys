// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using System.Text.Json.Nodes;
using PowerScripts.Core.Cli;
using PowerScripts.Core.Manifest;

namespace PowerScripts.Core.Templates;

public static partial class ScriptTemplates
{
    private static readonly HashSet<string> ReservedParameterNames = new(
        StringComparer.OrdinalIgnoreCase)
    {
        "true", "false", "null", "args", "input", "PSItem", "this", "PSBoundParameters", "PSCmdlet",
        "ExecutionContext", "Host", "HOME", "PID", "PWD", "PSVersionTable", "PSScriptRoot", "PSCommandPath",
        "MyInvocation", "Error", "Matches", "foreach", "switch", "ShellId", "EnabledExperimentalFeatures",
        "IsWindows", "IsLinux", "IsMacOS", "IsCoreCLR", "PSCulture", "PSUICulture", "PSHOME",
        "NestedPromptLevel", "StackTrace", "ConsoleFileName", "PSDebugContext", "ErrorActionPreference",
    };

    public static CreatedScriptTemplate Create(string scriptsRoot, ScriptTemplateOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.CliBindings is not null && options.CliContent is null)
        {
            throw new ArgumentException("CLI argument bindings require a module-call content template.", nameof(options));
        }

        if (options.CliContent is not null)
        {
            if (options.Operation is not null)
            {
                throw new ArgumentException("Choose either editable CLI content or a PowerToys operation.", nameof(options));
            }

            options = PowerShellCliTemplates.Configure(options);
        }

        if (options.Operation is not null)
        {
            return CreateOperation(scriptsRoot, options);
        }

        if (options.Runtime is not ("powershell" or "python") ||
            options.Input is not ("none" or "text" or "files" or "image" or "audio") ||
            options.Output is not ("none" or "text" or "files" or "image" or "audio"))
        {
            throw new ArgumentException("Choose PowerShell or Python and an input and output type of none, text, files, image, or audio. Video uses files.", nameof(options));
        }

        if (options.Input == "files")
        {
            if (options.MinFiles < 1 || options.MaxFiles < 0 ||
                (options.MaxFiles > 0 && options.MaxFiles < options.MinFiles))
            {
                throw new ArgumentException("Minimum files must be at least 1. Maximum files must be 0 (unlimited) or at least the minimum.", nameof(options));
            }
        }
        else if (!string.IsNullOrWhiteSpace(options.FileExtensions) || options.MinFiles != 1 || options.MaxFiles != 0)
        {
            throw new ArgumentException("File filters and file counts apply only to file input.", nameof(options));
        }

        var entryName = options.Runtime == "python" ? "script.py" : "script.ps1";
        var capabilities = new JsonArray();
        if (options.CliContent is not null)
        {
            foreach (var capability in PowerShellCliTemplates.HostCapabilities(options.CliContent))
            {
                capabilities.Add(capability);
            }
        }
        else if (options.Input == "files" || options.Parameters?.Any(parameter => parameter?.Schema?.IsFileParameter == true) == true)
        {
            capabilities.Add("fileRead");
        }

        if (options.CliContent is null && options.Output == "files")
        {
            capabilities.Add("fileWrite");
        }

        var inputSchema = CreateSchema(options.Input, options);
        AddParameters(inputSchema, options.Parameters);
        var descriptor = new JsonObject
        {
            ["inputSchema"] = inputSchema,
            ["outputSchema"] = CreateSchema(options.Output),
            ["x-powerscript"] = new JsonObject
            {
                ["capabilities"] = capabilities,
                ["hostCli"] = options.CliContent is null ? null :
                    JsonSerializer.SerializeToNode(PowerShellCliTemplates.CreateHostPermission(options), ToolDescriptorParser.JsonOptions),
            },
        };
        return CreatePackage(
            scriptsRoot,
            options.ProjectName,
            options.Description ?? string.Empty,
            entryName,
            descriptor,
            options.CliContent is not null ? PowerShellCliTemplates.CreateScript(options) : options.Runtime == "python" ? CreatePython(options) : CreatePowerShell(options),
            CreateGuide(options, entryName) + (options.CliContent is not null ? PowerShellCliTemplates.CreateGuide(options.CliContent) : string.Empty),
            iconPreset: options.IconPreset,
            iconSource: options.IconSource);
    }

    private static void AddParameters(JsonObject inputSchema, IReadOnlyList<ScriptTemplateParameter>? parameters)
    {
        if (parameters is not { Count: > 0 })
        {
            return;
        }

        var properties = new JsonObject();
        var required = new JsonArray();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in parameters)
        {
            if (parameter is null || string.IsNullOrEmpty(parameter.Name) ||
                !char.IsAsciiLetter(parameter.Name[0]) ||
                parameter.Name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_') ||
                ReservedParameterNames.Contains(parameter.Name) || !names.Add(parameter.Name))
            {
                throw new ArgumentException("Parameter names must be unique (ignoring case), start with a letter, contain only letters, digits or underscores, and not use PowerShell automatic variable names.", nameof(parameters));
            }

            if (parameter.Schema is not { Type: "string" or "integer" or "boolean" } schema)
            {
                throw new ArgumentException($"Parameter '{parameter.Name}' must declare a string, integer, or boolean schema.", nameof(parameters));
            }

            var definition = JsonSerializer.SerializeToNode(schema, ToolDescriptorParser.JsonOptions)!.AsObject();
            if (schema.IsFileParameter)
            {
                if (parameter.FileExtensions is not null || schema.PowerScript is null)
                {
                    definition["x-powerscript"] = new JsonObject
                    {
                        ["extensions"] = JsonSerializer.SerializeToNode(ParseFileExtensions(parameter.FileExtensions)),
                    };
                }
            }
            else if (!string.IsNullOrWhiteSpace(parameter.FileExtensions))
            {
                throw new ArgumentException($"File extensions apply only to file-path parameters ('{parameter.Name}').", nameof(parameters));
            }

            properties.Add(parameter.Name, definition);
            if (parameter.Required)
            {
                required.Add(parameter.Name);
            }
        }

        inputSchema["properties"]!["parameters"] = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = properties,
            ["required"] = required,
        };
    }

    private static JsonObject CreateSchema(string shape, ScriptTemplateOptions? options = null)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        if (shape == "text")
        {
            properties["text"] = new JsonObject { ["type"] = "string" };
            required.Add("text");
        }
        else if (shape == "files")
        {
            var items = new JsonObject { ["type"] = "string" };
            var files = new JsonObject { ["type"] = "array", ["items"] = items };
            if (options is not null)
            {
                items["x-powerscript"] = new JsonObject
                {
                    ["extensions"] = JsonSerializer.SerializeToNode(ParseFileExtensions(options.FileExtensions)),
                };
                files["minItems"] = options.MinFiles;
                if (options.MaxFiles > 0)
                {
                    files["maxItems"] = options.MaxFiles;
                }
            }

            properties["files"] = files;
            required.Add("files");
        }
        else if (shape is "image" or "audio")
        {
            properties[shape] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["properties"] = new JsonObject
                {
                    ["mimeType"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["enum"] = JsonSerializer.SerializeToNode(shape == "image" ? ScriptMedia.ImageMimeTypes : ScriptMedia.AudioMimeTypes),
                    },
                    ["data"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["contentEncoding"] = "base64",
                        ["minLength"] = 1,
                        ["maxLength"] = ScriptMedia.MaxEncodedLength,
                    },
                },
                ["required"] = new JsonArray("mimeType", "data"),
            };
            required.Add(shape);
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = required,
            ["additionalProperties"] = false,
        };
    }

    private static string CreatePowerShell(ScriptTemplateOptions options)
    {
        var bindings = new List<string>();
        var primary = options.Input switch
        {
            "text" => "[string]$Text = ''",
            "files" => "[string[]]$Files",
            "image" => "[object]$Image",
            "audio" => "[object]$Audio",
            _ => null,
        };
        if (primary is not null)
        {
            bindings.Add(primary);
        }

        foreach (var parameter in options.Parameters ?? Array.Empty<ScriptTemplateParameter>())
        {
            var type = parameter.Schema.Type switch { "integer" => "int", "boolean" => "bool", _ => "string" };
            bindings.Add($"[{type}]${parameter.Name}");
        }

        var declaration = bindings.Count == 0 ? string.Empty :
            "param(\n    " + string.Join(",\n    ", bindings) + "\n)\n";
        var retrieval = options.Input switch
        {
            "files" => """
                # Retrieve input file paths into $Files.
                if ($env:POWERSCRIPTS_FILES) {
                    $Files = @($env:POWERSCRIPTS_FILES -split "`n" | Where-Object { $_ })
                }
                """ + Environment.NewLine + (options.MinFiles == 1 && options.MaxFiles == 1 ? """
                # Input file.
                $__powerscriptFile = Get-Item -LiteralPath $Files[0] -ErrorAction Stop
                """ : string.Empty),
            "image" or "audio" => $"# Input {options.Input}.\n$__powerscriptMedia = ${(options.Input == "image" ? "Image" : "Audio")}",
            "none" => "# No input.",
            _ => string.Empty,
        };
        var input = options.Input switch
        {
            "text" => options.Output == "text" ? "$__powerscriptContent = $Text.ToUpperInvariant()" : "$__powerscriptContent = $Text",
            "files" when options.MinFiles == 1 && options.MaxFiles == 1 =>
                "$__powerscriptContent = '{0} ({1} bytes)' -f $__powerscriptFile.Name, $__powerscriptFile.Length",
            "files" => """
                $__powerscriptContent = ($Files | ForEach-Object {
                    $__powerscriptFile = Get-Item -LiteralPath $_ -ErrorAction Stop
                    '{0} ({1} bytes)' -f $__powerscriptFile.Name, $__powerscriptFile.Length
                }) -join [Environment]::NewLine
                """,
            "image" or "audio" => """
                $__powerscriptContent = (@($__powerscriptMedia) | ForEach-Object {
                    $__powerscriptBytes = [Convert]::FromBase64String($_.data)
                    $__powerscriptHasher = [Security.Cryptography.SHA256]::Create()
                    try {
                        $__powerscriptHash = [BitConverter]::ToString($__powerscriptHasher.ComputeHash($__powerscriptBytes)).Replace('-', '').ToLowerInvariant()
                    } finally {
                        $__powerscriptHasher.Dispose()
                    }
                    '{0} ({1} bytes), SHA-256: {2}' -f $_.mimeType, $__powerscriptBytes.Length, $__powerscriptHash
                }) -join [Environment]::NewLine
                """,
            _ => "$__powerscriptContent = 'Hello from your new PowerScript.'",
        };
        var output = options.Output switch
        {
            "text" => "Write-Output $__powerscriptContent",
            "files" when options.Input is "image" or "audio" => """
                $__powerscriptExtensions = @{
                    'image/png' = '.png'; 'image/jpeg' = '.jpg'; 'image/webp' = '.webp'
                    'audio/wav' = '.wav'; 'audio/mpeg' = '.mp3'; 'audio/flac' = '.flac'
                }
                $__powerscriptPaths = @(@($__powerscriptMedia) | ForEach-Object {
                    $__powerscriptPath = Join-Path $env:TEMP ('powerscript-' + [Guid]::NewGuid().ToString('N') + $__powerscriptExtensions[$_.mimeType])
                    [IO.File]::WriteAllBytes($__powerscriptPath, [Convert]::FromBase64String($_.data))
                    $__powerscriptPath
                })
                @{ files = $__powerscriptPaths } | ConvertTo-Json -Compress
                """,
            "files" => """
                $__powerscriptPath = Join-Path $env:TEMP ('powerscript-' + [Guid]::NewGuid().ToString('N') + '.txt')
                [IO.File]::WriteAllText($__powerscriptPath, $__powerscriptContent, [Text.UTF8Encoding]::new($false))
                @{ files = @($__powerscriptPath) } | ConvertTo-Json -Compress
                """,
            "image" or "audio" when options.Input == options.Output => $$"""
                @{ {{options.Output}} = $__powerscriptMedia } | ConvertTo-Json -Depth 8 -Compress
                """,
            "image" or "audio" => CreatePowerShellMedia(options.Output),
            _ => """[Console]::Error.WriteLine("Completed input inspection.`n" + $__powerscriptContent)""",
        };
        var parameters = string.Empty;
        var parameterSummary = string.Empty;
        if (options.Parameters is { Count: > 0 })
        {
            var assignments = string.Join(
                Environment.NewLine,
                options.Parameters.Select(parameter => $"if ($PSBoundParameters.ContainsKey('{parameter.Name}')) {{ $__powerscriptOptions['{parameter.Name}'] = ${parameter.Name} }}"));
            parameters = $$"""
                $__powerscriptOptions = [ordered]@{}
                {{assignments}}
                """;
            parameterSummary = """
                $__powerscriptOptionSummary = 'Parameters: ' + (ConvertTo-Json -InputObject $__powerscriptOptions -Depth 4 -Compress)
                $__powerscriptContent += "`n" + $__powerscriptOptionSummary
                # Diagnostics go to stderr; stdout is reserved for the result.
                [Console]::Error.WriteLine($__powerscriptOptionSummary)
                """;
        }

        return $"""
            # Edit the sibling script.ps1.tool.json to change the contract; see README.md.
            # Example: {DescribeExample(options)}
            {declaration}
            [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
            $ErrorActionPreference = 'Stop'
            {retrieval}
            {parameters}

            # Example processing; replace with your own task.
            {input}
            {parameterSummary}

            {DescribeOutputContract(options)}
            {output}

            """;
    }

    private static string CreatePython(ScriptTemplateOptions options)
    {
        var retrieval = options.Input switch
        {
            "text" => "# Input text.\ninput_text = request['text']",
            "files" when options.MinFiles == 1 && options.MaxFiles == 1 =>
                "# Input file.\ninput_file = Path(request['files'][0])",
            "files" => "# Input files.\ninput_files = [Path(path) for path in request['files']]",
            "image" or "audio" => $"# Input {options.Input}.\nmedia = request['{options.Input}']",
            _ => "# No input.",
        };
        var input = options.Input switch
        {
            "text" => options.Output == "text" ? "content = input_text.upper()" : "content = input_text",
            "files" when options.MinFiles == 1 && options.MaxFiles == 1 => """
                content = f'{input_file.name} ({input_file.stat().st_size} bytes)'
                """,
            "files" => "content = '\\n'.join(f'{path.name} ({path.stat().st_size} bytes)' for path in input_files)",
            "image" or "audio" => """
                items = media if isinstance(media, list) else [media]
                summaries = []
                for item in items:
                    data = base64.b64decode(item['data'], validate=True)
                    summaries.append(f"{item['mimeType']} ({len(data)} bytes), SHA-256: {hashlib.sha256(data).hexdigest()}")
                content = '\n'.join(summaries)
                """,
            _ => "content = 'Hello from your new PowerScript.'",
        };
        var output = options.Output switch
        {
            "text" => "print(content)",
            "files" when options.Input is "image" or "audio" => """
                extensions = {
                    'image/png': '.png', 'image/jpeg': '.jpg', 'image/webp': '.webp',
                    'audio/wav': '.wav', 'audio/mpeg': '.mp3', 'audio/flac': '.flac',
                }
                paths = []
                for item in items:
                    with tempfile.NamedTemporaryFile(prefix='powerscript-', suffix=extensions[item['mimeType']], delete=False) as output:
                        output.write(base64.b64decode(item['data'], validate=True))
                    paths.append(output.name)
                print(json.dumps({'files': paths}))
                """,
            "files" => """
                with tempfile.NamedTemporaryFile(mode='w', prefix='powerscript-', suffix='.txt', encoding='utf-8', newline='', delete=False) as output:
                    output.write(content)
                print(json.dumps({'files': [output.name]}))
                """,
            "image" or "audio" when options.Input == options.Output => $$"""
                print(json.dumps({'{{options.Output}}': media}))
                """,
            "image" or "audio" => CreatePythonMedia(options.Output),
            _ => """print('Completed input inspection.\n' + content, file=sys.stderr)""",
        };
        var parameters = options.Parameters is { Count: > 0 } ? $$"""
            # Retrieve parameters; edit their definitions in script.py.tool.json.
            parameters = request['parameters']
            {{string.Join(Environment.NewLine, options.Parameters.Select(parameter =>
                $"# parameter_{parameter.Name} contains parameter \"{parameter.Name}\" ({parameter.Schema.Type}).\nparameter_{parameter.Name} = parameters.get('{parameter.Name}')"))}}
            """ : string.Empty;
        var parameterSummary = options.Parameters is { Count: > 0 } ? """
            option_summary = 'Parameters: ' + json.dumps(parameters, ensure_ascii=False)
            content += '\n' + option_summary
            # Diagnostics go to stderr; stdout is reserved for the result.
            print(option_summary, file=sys.stderr)
            """ : string.Empty;
        var imports = new List<string> { "import json", "import sys" };
        if (options.Input == "files")
        {
            imports.Add("from pathlib import Path");
        }

        if (options.Output == "files")
        {
            imports.Add("import tempfile");
        }

        if (options.Input is "image" or "audio" || options.Output is "image" or "audio")
        {
            imports.Add("import base64");
            imports.Add("import hashlib");
        }

        return $"""
            # Edit script.py.tool.json to change the input, options or output contract.
            # Example: {DescribeExample(options)}
            {string.Join(Environment.NewLine, imports)}

            # Retrieve the Host request into request.
            request = json.load(sys.stdin)
            {retrieval}
            {parameters}

            # Example processing; replace with your own task.
            {input}
            {parameterSummary}

            {DescribeOutputContract(options)}
            {output}

            """;
    }

    private static string DescribeOutputContract(ScriptTemplateOptions options) => options.Output switch
    {
        "text" => options.Runtime == "python"
            ? """
                # Result: print() writes plain text to stdout, not a JSON wrapper, and adds a newline.
                # Use sys.stdout.write(content) for no extra newline; send diagnostics to stderr.
                """
            : """
                # Result: Write-Output writes plain text to stdout, not a JSON wrapper, and adds a newline.
                # Use [Console]::Out.Write(...) for no extra newline; send diagnostics to stderr.
                """,
        "files" => """
            # Save generated files in the temporary workspace, not the script folder.
            # Result: return one JSON object with a 'files' array of absolute paths, even for one file.
            # Keep stdout JSON-only; send diagnostic messages to stderr.
            """,
        "image" or "audio" => $"""
            # Result: return one JSON object with an '{options.Output}' field matching the descriptor.
            # Keep stdout JSON-only; send diagnostic messages to stderr.
            """,
        _ => "# No result data is returned; write completion messages to stderr.",
    };

    private static string DescribeExample(ScriptTemplateOptions options)
    {
        return (options.Input, options.Output) switch
        {
            (_, "none") => "Inspect the input and write a completion summary to stderr, without returning a result.",
            ("text", "text") => "Uppercase the input text.",
            ("image", "image") => "Return the original image, unchanged.",
            ("audio", "audio") => "Return the original audio, unchanged.",
            ("image" or "audio", "files") => "Export the original media bytes to a file with the matching extension.",
            (_, "image") => "Create a 64 x 64 PNG visual fingerprint of the input summary.",
            (_, "audio") => "Create a quiet 0.25-second WAV tone whose pitch depends on the input summary.",
            (_, "files") => "Save the greeting, input text, or selected-file metadata report as a UTF-8 text file.",
            ("files", "text") => "Report each selected file's name and size.",
            ("image" or "audio", "text") => "Report the media MIME type, decoded byte count, and SHA-256 digest.",
            _ => "Return a greeting.",
        };
    }

    private static string CreateGuide(ScriptTemplateOptions options, string entryName) => $$"""
        # Your PowerScript

        Edit `{{entryName}}` and `{{entryName}}.tool.json`, then refresh the catalogue.
        Selected contract: **{{options.Runtime}}, {{options.Input}} -> {{options.Output}}**.
        Creation neither runs code nor approves trust.

        ## Runnable example

        {{DescribeExample(options)}}
        No external packages, codecs, network access, or policy exceptions are needed.
        Python uses the standard library; PowerShell uses built-in Windows/.NET APIs.
        For no primary input, the example starts from a greeting. File input uses names and sizes,
        not file contents. Inline media summaries include a digest of the original bytes.
        Visual fingerprints and notification tones are diagnostic examples, not OCR, transcription,
        speech synthesis, or transcoding. Their appearance or pitch is derived from the input
        summary and supplied parameters.
        Matching media is returned byte-for-byte; exporting media preserves its format and bytes.

        With no parameters, no questions are asked. With parameters, the example reads the typed
        answers, includes them in text/report/fingerprint/tone output, and writes them to stderr.
        Media round trips and exports keep the original bytes; their answers are demonstrated
        in stderr only. Parameter names do not imply actions (for example, `count` does not
        automatically repeat work). Replace the marked example task with your own logic.
        Optional answers without defaults may be absent: check `$PSBoundParameters.ContainsKey("name")`
        in PowerShell or `"name" in parameters` in Python before using them.
        Required answers without defaults must be provided before execution.
        Do not use passwords or other secrets as demonstration parameters.

        ## Schemas

        Both `inputSchema` and `outputSchema` are required closed JSON Schema objects.
        Declare one required primary field: `text`, `files`, `image`, or `audio`, or neither for no primary data.
        Add named options in `inputSchema.properties.parameters`, an object with its own `properties`,
        `required` list and `additionalProperties: false`. Supported options are string, integer and boolean.
        String options support `enum`, `minLength`, `maxLength` and `pattern`; integers support
        `minimum` and `maximum`. Defaults are applied by PowerScripts. `format: "file-path"` enables a picker.
        Parameters selected during creation are already declared in the descriptor and PowerShell `param(...)`.
        In Python, read them from `parameters` using their exact names, for example `parameters.get("count")`.
        Parameter names start with a letter, contain only letters, digits or underscores, and are unique
        ignoring case. PowerShell automatic variable names and the active primary input name are reserved.
        Defaults and enum values remain data in the descriptor, never executable script text.
        Use `minItems` / `maxItems` on a files array and `x-powerscript.extensions` on its string `items`.
        Omit `maxItems` for no limit. Restrictions are enforced on invocation and output, not just discovery.
        Unsupported schema keywords are rejected rather than silently ignored.

        ## Script arguments and results

        Runtime is inferred from `.ps1` or `.py`; there is no entry function setting.
        PowerShell uses native `param(...)`: `$Text` or `$Files` for primary input, plus named options.
        `POWERSCRIPTS_FILES` contains the complete newline-separated selection.
        Python executes top-level statements and reads the complete request with `json.load(sys.stdin)`.
        Use `request["files"]`, `request["text"]` and `request["parameters"]` as declared.
        For exactly one file, the template extracts `$Files[0]` or `request["files"][0]` for you.
        Parameters retain JSON boolean and integer types; Python does not receive keyword arguments.
        Text output is literal stdout. File output is a JSON object `{"files": ["absolute path"]}`.
        No-output scripts emit no result; send diagnostics to stderr.
        Image/audio values contain `mimeType` and base64 `data`, never a file path.
        Python reads `request["image"]` / `request["audio"]`; PowerShell receives `$Image` / `$Audio`.
        Both directions support PNG, JPEG, static WebP, WAV, MP3 and FLAC according to the MIME enum.
        There is no implicit conversion, streaming, or codec installation.
        For collections, wrap the media object schema in `{"type":"array","minItems":1,"items":...}`,
        optionally set `maxItems`, and return an array even for one item.
        Limits: 64 items, 16 MiB decoded per item, 32 MiB decoded total per request/result.
        Host checks base64, MIME declarations and format headers; scripts still handle codec errors.
        Animated images, SVG, multipage images, video, and large assets use file contracts.
        For video, select files with extensions such as `.mp4, .webm, .mov, .mkv`.
        HTML markup uses text; HTML documents use files.

        ## Metadata and isolation

        `name`, `title`, `description`, `annotations`, `inputSchema` and `outputSchema` describe the tool.
        Optional `capabilities`, `publisher`, `version`, `source` and `icon` belong
        under root `x-powerscript`. They do not grant permissions.
        All scripts use the global MXC settings; there are no per-script settings or policy overrides.
        Python environment selection is also global. Managed Linux requires MXC and filesystem
        restriction; network access follows the global policy. Windows-only desktop-interaction,
        system-settings, and least-privilege switches do not apply to Linux and need not be relaxed for it.
        Write output only to the temporary workspace, never the source package.
        Source or metadata edits invalidate trust and require renewed consent.
        Advanced custom launch recipes use `x-execute`.

        """;
}
