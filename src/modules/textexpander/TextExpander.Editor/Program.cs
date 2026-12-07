// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppLifecycle;
using PowerToys.GPOWrapper;
using Windows.ApplicationModel.Activation;

namespace Microsoft.PowerToys.TextExpander.Editor;

public static partial class Program
{
    /// <summary>Names the PowerToys runner that opened the editor, which closes with it: <c>--runner-pid:&lt;id&gt;</c>.</summary>
    internal const string RunnerPidSwitch = "--runner-pid:";

    private const string LogDirectory = "\\TextExpander\\Editor\\Logs";

    [LibraryImport("ole32.dll")]
    private static partial int CoWaitForMultipleObjects(uint flags, uint timeout, int count, nint[] handles, out uint index);

    [STAThread]
    public static void Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        if (GPOWrapper.GetConfiguredTextExpanderEnabledValue() == GpoRuleConfigured.Disabled)
        {
            Logger.InitializeLogger(LogDirectory);
            Logger.LogWarning("Text Expander editor launch blocked by group policy.");
            return;
        }

        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        var instance = AppInstance.FindOrRegisterForKey("PowerToys_TextExpander_Editor");
        if (!instance.IsCurrent)
        {
            RedirectActivation(instance, activation);
            return;
        }

        Logger.InitializeLogger(LogDirectory);

        App app = null;
        instance.Activated += (_, e) =>
        {
            // Opened again, maybe by a PowerToys started since.
            app?.FollowRunner(RunnerProcessId(LaunchArguments(e)));
            app?.ActivateEditor();
        };
        Microsoft.UI.Xaml.Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            app = new App();
        });
    }

    /// <summary>Gets the runner <paramref name="commandLine"/> names with <see cref="RunnerPidSwitch"/>, or null when it names none.</summary>
    internal static int? RunnerProcessId(string commandLine)
    {
        int start = commandLine?.IndexOf(RunnerPidSwitch, StringComparison.OrdinalIgnoreCase) ?? -1;
        if (start < 0)
        {
            return null;
        }

        start += RunnerPidSwitch.Length;
        int end = start;
        while (end < commandLine.Length && char.IsAsciiDigit(commandLine[end]))
        {
            end++;
        }

        return int.TryParse(commandLine.AsSpan(start, end - start), NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && pid > 0 ? pid : null;
    }

    private static string LaunchArguments(AppActivationArguments activation)
        => activation?.Kind == ExtendedActivationKind.Launch && activation.Data is ILaunchActivatedEventArgs launch ? launch.Arguments : null;

    private static void RedirectActivation(AppInstance instance, AppActivationArguments activation)
    {
        using var completed = new ManualResetEvent(false);
        Task redirect = Task.Run(async () =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await instance.RedirectActivationToAsync(activation).AsTask(timeout.Token);
            }
            finally
            {
                completed.Set();
            }
        });

        // Pump COM while the original instance completes the activation handshake.
        nint[] handles = { completed.SafeWaitHandle.DangerousGetHandle() };
        Marshal.ThrowExceptionForHR(CoWaitForMultipleObjects(0, uint.MaxValue, 1, handles, out _));
        try
        {
            redirect.GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is OperationCanceledException or COMException)
        {
            Logger.InitializeLogger(LogDirectory);
            Logger.LogError("Could not activate the existing Text Expander editor.", ex);
        }
    }
}
