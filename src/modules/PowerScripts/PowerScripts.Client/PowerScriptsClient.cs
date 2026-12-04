// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace PowerScripts.Client;

/// <summary>
/// The one-stop client for consuming PowerScripts from another module (or any .NET 8+ tool). It hides
/// host discovery, process spawning, argument building, and JSON parsing behind a few typed methods,
/// so a new consuming module never has to re-implement that boilerplate.
///
/// <para>Typical use:</para>
/// <code>
/// var client = new PowerScriptsClient("my-module");
/// if (!client.IsAvailable) return;                       // PowerScripts not installed
/// foreach (var s in client.ListActions())                // no-input action scripts
/// {
///     // show s.Name / s.Description in your UI...
/// }
/// client.Run("whats-my-ip");                              // run a script by id
/// </code>
///
/// <para>
/// The client speaks only the process + JSON contract of <c>PowerScripts.Host.exe</c>; it does not
/// reference the PowerScripts engine, so consuming modules stay fully decoupled and every run still
/// goes through the host's single, never-elevated, trust-gated execution path.
/// </para>
/// </summary>
public sealed class PowerScriptsClient : IDisposable
{
    private readonly string? _hostPath;
    private readonly string? _scriptsRoot;
    private readonly string _consumerId;
    private readonly PowerScriptsHostSession? _session;
    private readonly PowerScriptsHostPool? _executionSessions;

    /// <summary>
    /// Initializes a new instance of the <see cref="PowerScriptsClient"/> class.
    /// Creates a client attributed to the required, stable <paramref name="consumerId"/> module ID.
    /// Attribution is informational, not authentication. Pass <paramref name="hostPath"/> to point at a specific
    /// <c>PowerScripts.Host.exe</c> (otherwise it is auto-discovered), and <paramref name="scriptsRoot"/>
    /// to scan a specific folder (otherwise the host's configured/default root is used — handy for
    /// tests and demos where you want to choose the folder).
    /// </summary>
    public PowerScriptsClient(string consumerId, string? hostPath = null, string? scriptsRoot = null)
        : this(consumerId, reuseHost: false, hostPath, scriptsRoot)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PowerScriptsClient"/> class.
    /// Optionally retains consumer-owned Hosts for discovery and execution, including ordinary consent.
    /// Dispose a reusable client when its owner exits. Discovery stays separate from execution and
    /// concurrent executions use independent Hosts. Cancellation terminates only the affected Host
    /// and its child tree without replaying the interrupted invocation.
    /// </summary>
    public PowerScriptsClient(string consumerId, bool reuseHost, string? hostPath = null, string? scriptsRoot = null)
    {
        if (!PowerScriptConsumer.IsValid(consumerId))
        {
            throw new ArgumentException("Consumer ID must be 1-64 lowercase ASCII letters, digits or hyphens, beginning with a letter.", nameof(consumerId));
        }

        _consumerId = consumerId;
        _hostPath = string.IsNullOrWhiteSpace(hostPath) ? ResolveHostPath() : hostPath;
        _scriptsRoot = string.IsNullOrWhiteSpace(scriptsRoot) ? null : scriptsRoot;
        _session = reuseHost
            ? new PowerScriptsHostSession(() => CreateStartInfo(redirectStdIn: true, redirectStdOut: true, redirectStdErr: true))
            : null;
        _executionSessions = reuseHost
            ? new PowerScriptsHostPool(() => CreateStartInfo(redirectStdIn: true, redirectStdOut: true, redirectStdErr: true))
            : null;
    }

    /// <summary>Terminates any reusable Host and its child processes.</summary>
    public void Dispose()
    {
        _session?.Dispose();
        _executionSessions?.Dispose();
    }

    /// <summary>Gets the resolved host path, or null when the host could not be found.</summary>
    public string? HostPath => _hostPath;

    /// <summary>Gets a value indicating whether true when a usable host executable was found.</summary>
    public bool IsAvailable => !string.IsNullOrEmpty(_hostPath) && File.Exists(_hostPath);

    /// <summary>
    /// Enumerates installed scripts whose runtimes are enabled (<c>list --json</c>). Returns an empty list when the host is
    /// unavailable or fails, so a missing/disabled module simply surfaces no scripts.
    /// </summary>
    public IReadOnlyList<PowerScriptInfo> List()
    {
        if (!IsAvailable)
        {
            return [];
        }

        try
        {
            if (_session is not null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                return ListAsync(timeout.Token).GetAwaiter().GetResult();
            }

            var psi = CreateStartInfo(redirectStdOut: true);
            psi.ArgumentList.Add("list");
            psi.ArgumentList.Add("--json");
            psi.ArgumentList.Add("--consumer");
            psi.ArgumentList.Add(_consumerId);
            AppendRoot(psi);

            using var process = Process.Start(psi);
            if (process is null)
            {
                return [];
            }

            var jsonTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(5000))
            {
                TryKill(process);
                return [];
            }

            return PowerScriptInfo.ParseList(jsonTask.GetAwaiter().GetResult());
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>Enumerates only the action scripts (those that take no input) — e.g. Keyboard Manager hotkeys or Command Palette commands.</summary>
    public IReadOnlyList<PowerScriptInfo> ListActions() =>
        List().Where(s => s.IsAction).ToList();

    /// <summary>
    /// Enumerates scripts asynchronously, surfacing Host failures instead of treating them as an empty catalogue.
    /// Interactive consumers should supply a cancellation token with a bounded timeout.
    /// </summary>
    public async Task<IReadOnlyList<PowerScriptInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsAvailable)
        {
            throw new FileNotFoundException("The PowerScripts Host is not installed.", _hostPath);
        }

        var psi = CreateStartInfo(redirectStdOut: true, redirectStdErr: true);
        psi.ArgumentList.Add("list");
        psi.ArgumentList.Add("--json");
        psi.ArgumentList.Add("--consumer");
        psi.ArgumentList.Add(_consumerId);
        AppendRoot(psi);
        if (_session is not null)
        {
            var response = await _session.InvokeAsync(psi.ArgumentList, null, cancellationToken).ConfigureAwait(false);
            if (response.ExitCode != PowerScriptsProtocol.ExitCode.Ok)
            {
                throw new InvalidOperationException($"PowerScripts discovery failed ({response.ExitCode}): {response.StdErr}");
            }

            using var document = JsonDocument.Parse(response.StdOut);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new JsonException("PowerScripts discovery did not return a script list.");
            }

            return PowerScriptInfo.ParseList(response.StdOut);
        }

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start the PowerScripts Host.");
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (process.ExitCode != PowerScriptsProtocol.ExitCode.Ok)
            {
                throw new InvalidOperationException($"PowerScripts discovery failed ({process.ExitCode}): {await stderr}");
            }

            var json = await stdout;
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new JsonException("PowerScripts discovery did not return a script list.");
            }

            return PowerScriptInfo.ParseList(json);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Reads the effective integration preference and policy state for this client's registered
    /// consumer using <c>consumers list</c>. This does not discover or execute scripts.
    /// Interactive consumers should supply a cancellation token with a bounded timeout.
    /// </summary>
    public async Task<PowerScriptConsumerState> GetConsumerStateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsAvailable)
        {
            throw new FileNotFoundException("The PowerScripts Host is not installed.", _hostPath);
        }

        var psi = CreateStartInfo(redirectStdOut: true, redirectStdErr: true);
        psi.ArgumentList.Add("consumers");
        psi.ArgumentList.Add("list");

        // Consumer settings are global: the Host rejects --root and --consumer for this verb.
        if (_session is not null)
        {
            var response = await _session.InvokeAsync(psi.ArgumentList, null, cancellationToken).ConfigureAwait(false);
            if (response.ExitCode != PowerScriptsProtocol.ExitCode.Ok)
            {
                throw new InvalidOperationException($"PowerScripts integration settings failed ({response.ExitCode}): {response.StdErr}");
            }

            return PowerScriptConsumerState.ParseSnapshot(response.StdOut, _consumerId);
        }

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start the PowerScripts Host.");
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (process.ExitCode != PowerScriptsProtocol.ExitCode.Ok)
            {
                throw new InvalidOperationException($"PowerScripts integration settings failed ({process.ExitCode}): {await stderr}");
            }

            return PowerScriptConsumerState.ParseSnapshot(await stdout, _consumerId);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Enumerates the scripts that consume <paramref name="input"/> — e.g. <c>ListAccepting(PowerScriptIO.Text)</c> when text is on the clipboard.</summary>
    public IReadOnlyList<PowerScriptInfo> ListAccepting(PowerScriptIO input) =>
        List().Where(s => s.Accepts(input)).ToList();

    /// <summary>Enumerates the scripts that produce <paramref name="output"/>.</summary>
    public IReadOnlyList<PowerScriptInfo> ListProducing(PowerScriptIO output) =>
        List().Where(s => s.Produces(output)).ToList();

    /// <summary>Enumerates the file scripts that accept <paramref name="extension"/> (e.g. <c>.md</c>). A <c>*</c> filter matches any extension.</summary>
    public IReadOnlyList<PowerScriptInfo> ListForFileExtension(string extension)
    {
        return List().Where(s => s.AcceptsFileExtension(extension)).ToList();
    }

    /// <summary>
    /// Enumerates scripts accepting the entire selection by extensions and count. Clipboard
    /// temporary files and Explorer selections use the same contract.
    /// </summary>
    public IReadOnlyList<PowerScriptInfo> ListForFiles(IEnumerable<string> paths)
    {
        var selection = paths.ToArray();
        return List().Where(s => s.AcceptsFiles(selection)).ToList();
    }

    /// <summary>
    /// Runs a script by id (<c>run &lt;id&gt;</c>) and waits for it to finish. Supply
    /// <paramref name="files"/> for file scripts and <paramref name="parameters"/> for named inputs.
    /// Set <paramref name="noConsent"/> to refuse (rather than prompt) an untrusted script — pre-approve it
    /// with <see cref="TrustApprove"/> first.
    /// </summary>
    public PowerScriptRunResult Run(
        string id,
        IEnumerable<string>? files = null,
        IReadOnlyDictionary<string, string?>? parameters = null,
        bool noConsent = false,
        int timeoutMs = 60000)
    {
        if (string.IsNullOrWhiteSpace(id) || !IsAvailable)
        {
            return new PowerScriptRunResult { ExitCode = PowerScriptsProtocol.ExitCode.Usage };
        }

        var psi = CreateStartInfo(redirectStdOut: true, redirectStdErr: true);
        psi.ArgumentList.Add("run");
        psi.ArgumentList.Add(id);
        psi.ArgumentList.Add("--consumer");
        psi.ArgumentList.Add(_consumerId);

        if (files is not null)
        {
            var fileList = files.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
            if (fileList.Count > 0)
            {
                psi.ArgumentList.Add("--files");
                foreach (var file in fileList)
                {
                    psi.ArgumentList.Add(file);
                }
            }
        }

        if (parameters is not null)
        {
            foreach (var (key, value) in parameters)
            {
                psi.ArgumentList.Add("--set");
                psi.ArgumentList.Add($"{key}={value ?? string.Empty}");
            }
        }

        if (noConsent)
        {
            psi.ArgumentList.Add("--no-consent");
        }

        AppendRoot(psi);

        try
        {
            if (_executionSessions is not null)
            {
                using var timeout = new CancellationTokenSource(timeoutMs);
                var response = _executionSessions.InvokeAsync(psi.ArgumentList, null, timeout.Token).GetAwaiter().GetResult();
                return new PowerScriptRunResult
                {
                    ExitCode = response.ExitCode,
                    StdOut = response.StdOut,
                    StdErr = response.StdErr,
                };
            }

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start the PowerScripts host.");

            var stdOut = process.StandardOutput.ReadToEndAsync();
            var stdErr = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(timeoutMs))
            {
                TryKill(process);
                return new PowerScriptRunResult { ExitCode = PowerScriptsProtocol.ExitCode.Timeout };
            }

            return new PowerScriptRunResult
            {
                ExitCode = process.ExitCode,
                StdOut = stdOut.GetAwaiter().GetResult(),
                StdErr = stdErr.GetAwaiter().GetResult(),
            };
        }
        catch (OperationCanceledException) when (_executionSessions is not null)
        {
            return new PowerScriptRunResult { ExitCode = PowerScriptsProtocol.ExitCode.Timeout, StdErr = "PowerScript timed out; the invocation was not retried." };
        }
        catch (Exception exception)
        {
            return new PowerScriptRunResult { ExitCode = PowerScriptsProtocol.ExitCode.Error, StdErr = exception.Message };
        }
    }

    /// <summary>
    /// Runs a script as a data transform (<c>transform &lt;id&gt;</c>): serializes
    /// <paramref name="input"/> to the host's stdin and parses the JSON result from stdout. Use this
    /// for clipboard-style "data in, data out" scripts (the Advanced Paste pattern).
    /// </summary>
    public async Task<PowerScriptTransformResult> TransformAsync(
        string id,
        PowerScriptTransformInput input,
        bool noConsent = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (string.IsNullOrWhiteSpace(id) || !IsAvailable)
        {
            return new PowerScriptTransformResult { ExitCode = PowerScriptsProtocol.ExitCode.Usage };
        }

        var psi = CreateStartInfo(redirectStdIn: true, redirectStdOut: true, redirectStdErr: true);
        psi.ArgumentList.Add("transform");
        psi.ArgumentList.Add(id);
        psi.ArgumentList.Add("--consumer");
        psi.ArgumentList.Add(_consumerId);
        if (noConsent)
        {
            psi.ArgumentList.Add("--no-consent");
        }

        AppendRoot(psi);

        var payload = SerializeInput(input);
        if (_executionSessions is not null)
        {
            var response = await _executionSessions.InvokeAsync(psi.ArgumentList, payload, cancellationToken).ConfigureAwait(false);
            return ParseTransformResult(response.StdOut, response.StdErr, response.ExitCode);
        }

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start the PowerScripts host.");

        try
        {
            await process.StandardInput.WriteAsync(payload.AsMemory(), cancellationToken);
            process.StandardInput.Close();

            // Drain stdout and stderr concurrently: the host writes all of stderr before any stdout, so
            // reading only one first can deadlock on a chatty script.
            var stdOutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stdErrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await Task.WhenAll(stdOutTask, stdErrTask).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            return ParseTransformResult(await stdOutTask, await stdErrTask, process.ExitCode);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Pre-approves a script's current content so it can later run non-interactively
    /// (<c>trust approve &lt;id&gt;</c>). Do this when assigning a script to a hotkey or other silent
    /// trigger — that assignment is itself the user's consent.
    /// </summary>
    public bool TrustApprove(string id) => RunTrustVerb("approve", id);

    /// <summary>Revokes approval for a script (<c>trust revoke &lt;id&gt;</c>), so the next run re-prompts.</summary>
    public bool TrustRevoke(string id) => RunTrustVerb("revoke", id);

    private bool RunTrustVerb(string verb, string id)
    {
        if (string.IsNullOrWhiteSpace(id) || !IsAvailable)
        {
            return false;
        }

        try
        {
            var psi = CreateStartInfo();
            psi.ArgumentList.Add("trust");
            psi.ArgumentList.Add(verb);
            psi.ArgumentList.Add(id);
            AppendRoot(psi);

            using var process = Process.Start(psi);
            if (process is null)
            {
                return false;
            }

            process.WaitForExit(5000);
            return process.ExitCode == PowerScriptsProtocol.ExitCode.Ok;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private ProcessStartInfo CreateStartInfo(
        bool redirectStdIn = false,
        bool redirectStdOut = false,
        bool redirectStdErr = false) => new()
        {
            FileName = _hostPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = redirectStdIn,
            RedirectStandardOutput = redirectStdOut,
            RedirectStandardError = redirectStdErr,
            StandardOutputEncoding = redirectStdOut ? Encoding.UTF8 : null,
            StandardErrorEncoding = redirectStdErr ? Encoding.UTF8 : null,
        };

    private void AppendRoot(ProcessStartInfo psi)
    {
        if (_scriptsRoot is not null)
        {
            psi.ArgumentList.Add("--root");
            psi.ArgumentList.Add(_scriptsRoot);
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
            // Best effort.
        }
    }

    private static string SerializeInput(PowerScriptTransformInput input)
    {
        var primaryCount = (input.Text is not null ? 1 : 0) + (input.FilePaths is not null ? 1 : 0) +
            (input.Image is not null ? 1 : 0) + (input.Audio is not null ? 1 : 0);
        if (primaryCount > 1)
        {
            throw new JsonException("Supply only one primary input: text, files, image, or audio.");
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            WriteString(writer, "text", input.Text);
            if (input.Image is { } image)
            {
                writer.WritePropertyName("image");
                image.Write(writer, "image");
            }

            if (input.Audio is { } audio)
            {
                writer.WritePropertyName("audio");
                audio.Write(writer, "audio");
            }

            if (input.FilePaths is not null)
            {
                writer.WriteStartArray("files");
                foreach (var path in input.FilePaths)
                {
                    writer.WriteStringValue(path);
                }

                writer.WriteEndArray();
            }

            if (input.Parameters is not null)
            {
                writer.WriteStartObject("parameters");
                foreach (var (key, value) in input.Parameters)
                {
                    writer.WritePropertyName(key);
                    value.WriteTo(writer);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }

    private static PowerScriptTransformResult ParseTransformResult(string stdOut, string stdErr, int exitCode)
    {
        if (string.IsNullOrWhiteSpace(stdOut) && exitCode != PowerScriptsProtocol.ExitCode.Ok)
        {
            return new PowerScriptTransformResult { ExitCode = exitCode, StdErr = stdErr };
        }

        try
        {
            using var document = JsonDocument.Parse(stdOut);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("Expected an output object.");
            }

            foreach (var property in root.EnumerateObject())
            {
                if (property.Name is not ("text" or "files" or "image" or "audio"))
                {
                    throw new JsonException($"Unsupported output field '{property.Name}'. Use text, files, image, or audio.");
                }
            }

            var text = ReadString(root, "text");
            var files = ReadStringArray(root, "files");
            var image = root.TryGetProperty("image", out var imageValue) ? PowerScriptMedia.Read(imageValue, "image") : null;
            var audio = root.TryGetProperty("audio", out var audioValue) ? PowerScriptMedia.Read(audioValue, "audio") : null;
            if ((text is not null ? 1 : 0) + (files is not null ? 1 : 0) +
                (image is not null ? 1 : 0) + (audio is not null ? 1 : 0) > 1)
            {
                throw new JsonException("An output must contain at most one primary field.");
            }

            return new PowerScriptTransformResult
            {
                Text = text,
                FilePaths = files,
                Image = image,
                Audio = audio,
                ExitCode = exitCode,
                StdErr = stdErr,
            };
        }
        catch (JsonException ex)
        {
            var error = $"Invalid PowerScripts output: {ex.Message}";
            return new PowerScriptTransformResult
            {
                ExitCode = exitCode == PowerScriptsProtocol.ExitCode.Ok ? PowerScriptsProtocol.ExitCode.Error : exitCode,
                StdErr = string.IsNullOrEmpty(stdErr) ? error : $"{stdErr}{Environment.NewLine}{error}",
            };
        }
    }

    private static string? ReadString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new JsonException($"'{name}' must be a string.");
    }

    private static IReadOnlyList<string>? ReadStringArray(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var array) || array.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException($"'{name}' must be a file-path list.");
        }

        var items = new List<string>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
            {
                throw new JsonException($"'{name}' must contain nonempty file-path strings.");
            }

            items.Add(item.GetString()!);
        }

        return items;
    }

    /// <summary>
    /// Resolves <c>PowerScripts.Host.exe</c>, or null when it cannot be found. Search order matches
    /// every existing surface: the <c>POWERSCRIPTS_HOST</c> override, next to the calling app, a
    /// <c>PowerScripts</c> subfolder or sibling, the per-user module directory, then (for in-repo dev builds) a
    /// walk up to the architecture-matched deployment or host project output.
    /// </summary>
    public static string? ResolveHostPath() => ResolveHostPath(AppContext.BaseDirectory);

    internal static string? ResolveHostPath(string baseDirectory) => ResolveHostPath(
        baseDirectory,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys", "PowerScripts"),
        Environment.GetEnvironmentVariable(PowerScriptsProtocol.HostPathEnvironmentVariable));

    internal static string? ResolveHostPath(string baseDirectory, string moduleDirectory, string? overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath))
        {
            return overridePath;
        }

        // WinUI3Apps may contain a stale private copy from an earlier layout.
        var runnerDirectory = new DirectoryInfo(baseDirectory).Parent?.FullName;
        if (runnerDirectory is not null && File.Exists(Path.Combine(runnerDirectory, "PowerToys.exe")))
        {
            var deployedHost = Path.Combine(runnerDirectory, "PowerScripts", PowerScriptsProtocol.HostExeName);
            if (File.Exists(deployedHost))
            {
                return deployedHost;
            }
        }

        var candidates = new List<string>
        {
            Path.Combine(baseDirectory, PowerScriptsProtocol.HostExeName),
            Path.Combine(baseDirectory, "PowerScripts", PowerScriptsProtocol.HostExeName),
            Path.GetFullPath(Path.Combine(baseDirectory, "..", "PowerScripts", PowerScriptsProtocol.HostExeName)),
            Path.Combine(moduleDirectory, PowerScriptsProtocol.HostExeName),
        };

        var platform = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "ARM64" : "x64";
        var dir = new DirectoryInfo(baseDirectory);
        while (dir is not null)
        {
            foreach (var config in new[] { "Debug", "Release" })
            {
                candidates.Add(Path.Combine(dir.FullName, platform, config, "PowerScripts", PowerScriptsProtocol.HostExeName));
                var hostRoot = Path.Combine(dir.FullName, "src", "modules", "PowerScripts", "PowerScripts.Host", "bin");
                foreach (var hostBin in new[] { Path.Combine(hostRoot, platform, config), Path.Combine(hostRoot, config) })
                {
                    if (Directory.Exists(hostBin))
                    {
                        try
                        {
                            var found = Directory
                                .EnumerateFiles(hostBin, PowerScriptsProtocol.HostExeName, SearchOption.AllDirectories)
                                .FirstOrDefault();
                            if (!string.IsNullOrEmpty(found))
                            {
                                candidates.Add(found);
                            }
                        }
                        catch (Exception)
                        {
                            // Ignore an unreadable probe directory.
                        }
                    }
                }
            }

            dir = dir.Parent;
        }

        return candidates.FirstOrDefault(File.Exists);
    }
}
