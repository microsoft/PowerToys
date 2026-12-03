// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppLifecycle;
using PowerToys.GPOWrapper;

namespace Microsoft.PowerToys.TextExpander.Editor;

public static partial class Program
{
    private const uint RedirectWaitTimeoutMs = 15_000;

    private static volatile App _app;

    [LibraryImport("ole32.dll")]
    private static partial int CoWaitForMultipleObjects(uint flags, uint timeout, int count, nint[] handles, out uint index);

    [STAThread]
    public static void Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        if (GPOWrapper.GetConfiguredTextExpanderEnabledValue() == GpoRuleConfigured.Disabled)
        {
            Logger.InitializeLogger("\\TextExpander\\Editor\\Logs");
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

        Logger.InitializeLogger("\\TextExpander\\Editor\\Logs");
        instance.Activated += (_, _) => _app?.ActivateEditor();
        Microsoft.UI.Xaml.Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _app = new App();
        });
        _app = null;
    }

    private static void RedirectActivation(AppInstance instance, AppActivationArguments activation)
    {
        var gate = new object();
        bool disposed = false;
        var completed = new ManualResetEvent(false);
        Exception redirectError = null;

        try
        {
            _ = Task.Run(async () =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try
                {
                    await instance.RedirectActivationToAsync(activation).AsTask(timeout.Token);
                }
                catch (Exception ex)
                {
                    Volatile.Write(ref redirectError, ex);
                }
                finally
                {
                    lock (gate)
                    {
                        if (!disposed)
                        {
                            completed.Set();
                        }
                    }
                }
            });

            // Pump COM while the original instance completes the activation handshake.
            bool addedRef = false;
            int hr;
            try
            {
                completed.SafeWaitHandle.DangerousAddRef(ref addedRef);
                nint[] handles = { completed.SafeWaitHandle.DangerousGetHandle() };
                hr = CoWaitForMultipleObjects(0, RedirectWaitTimeoutMs, 1, handles, out _);
            }
            finally
            {
                if (addedRef)
                {
                    completed.SafeWaitHandle.DangerousRelease();
                }
            }

            Exception error = hr < 0 ? Marshal.GetExceptionForHR(hr) : Volatile.Read(ref redirectError);
            if (error != null)
            {
                Logger.InitializeLogger("\\TextExpander\\Editor\\Logs");
                Logger.LogError("Could not activate the existing Text Expander editor.", error);
            }
        }
        catch (Exception ex)
        {
            Logger.InitializeLogger("\\TextExpander\\Editor\\Logs");
            Logger.LogError("Could not activate the existing Text Expander editor.", ex);
        }
        finally
        {
            lock (gate)
            {
                disposed = true;
                completed.Dispose();
            }
        }
    }
}
