// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using PowerScripts.Client;
using PowerScripts.Core;
using PowerScripts.Core.Security;
using PowerScripts.Core.Storage;

if (args is ["job-child"])
{
    await Task.Delay(TimeSpan.FromSeconds(15));
    return 0;
}

if (args is ["job-parent"] or ["job-parent", _])
{
    if (Console.ReadLine() == "start")
    {
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { "job-child" }, UseShellExecute = false })!;
        Console.WriteLine(child.Id.ToString(CultureInfo.InvariantCulture));
        if (args.Length == 2)
        {
            File.WriteAllText(args[1] + ".parent", Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            File.WriteAllText(args[1] + ".tmp", child.Id.ToString(CultureInfo.InvariantCulture));
            File.Move(args[1] + ".tmp", args[1], overwrite: true);
        }

        Console.ReadLine();
    }

    return 0;
}

if (args is ["echo-stdin"] or ["slow-echo-stdin"])
{
    if (args[0] == "slow-echo-stdin")
    {
        await Task.Delay(TimeSpan.FromSeconds(10));
    }

    Console.Write(await Console.In.ReadToEndAsync());
    Console.Error.Write("done");
    return 0;
}

if (args is ["hold-activity-blob", var storeDirectory])
{
    new FileSettingsStore(storeDirectory).UpdateBlob("activity.json", current =>
    {
        Console.WriteLine("locked");
        Console.ReadLine();
        return current;
    });
    return 0;
}

if (args is ["save-scripts-root", var directory])
{
    SettingsStore.Current = new FileSettingsStore(directory);
    Console.WriteLine("ready");
    while (Console.ReadLine() is { } folder)
    {
        PowerScriptsPaths.SaveConfiguredScriptsRoot(folder);
        Console.WriteLine("saved");
    }

    return 0;
}

// Exercise the real Host entry point and process pipes without touching the user's settings.
var rootIndex = Array.IndexOf(args, "--root");
if (rootIndex >= 0)
{
    var root = args[rootIndex + 1];
    SettingsStore.Current = new FileSettingsStore(Path.Combine(root, ".test-settings"));
    ModuleState.GeneralSettingsPath = Path.Combine(root, ".test-settings", "general.json");
    if (!File.Exists(ModuleState.GeneralSettingsPath))
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ModuleState.GeneralSettingsPath)!);
        File.WriteAllText(ModuleState.GeneralSettingsPath, """{"enabled":{"PowerScripts":true}}""");
    }

    var entry = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "PowerScripts.Host.dll")).EntryPoint!;

    // A leading --root configures this test shim, not the real Host's session arguments.
    return (int)entry.Invoke(null, new object[] { rootIndex == 0 ? args[2..] : args })!;
}

using var input = Console.OpenStandardInput();
using var output = Console.OpenStandardOutput();
while (await PowerScriptsSessionProtocol.ReadAsync(input) is { } frame)
{
    using var document = JsonDocument.Parse(frame);
    var command = document.RootElement.GetProperty("arguments").EnumerateArray().Select(value => value.GetString()!).ToArray();
    if (command is ["capture-job", var markerPath])
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { "job-parent", markerPath } };
        ProcessRunner.Run(start, new ProcessExecutionContext(), "start\n", mxcSettings: new MxcSettings { Enabled = false, RiskAccepted = true });
    }

    if (command[0] is "block" or "exit")
    {
        var marker = Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + Environment.NewLine;
        if (command[0] == "exit")
        {
            await File.AppendAllTextAsync(command[1], marker);
            return 7;
        }

        var temporaryMarker = command[1] + ".tmp";
        await File.WriteAllTextAsync(temporaryMarker, marker);
        File.Move(temporaryMarker, command[1]);

        while (!File.Exists(command[2]))
        {
            await Task.Delay(10);
        }
    }

    await PowerScriptsSessionProtocol.WriteAsync(
        output,
        PowerScriptsSessionProtocol.CreateResponse(
            0,
            Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
            document.RootElement.GetProperty("input").GetString() ?? string.Empty));
}

return 0;
