// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using ManagedCommon;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using PowerToys.GPOWrapper;

namespace WordCount
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            Logger.InitializeLogger("\\WordCount\\Logs");
            WinRT.ComWrappersSupport.InitializeComWrappers();
            if (GPOWrapper.GetConfiguredWordCountEnabledValue() == GpoRuleConfigured.Disabled)
            {
                Logger.LogWarning("Word Count is disabled by policy.");
                return;
            }

            using var instance = new Mutex(true, @"Local\PowerToys_WordCount_Instance", out var createdNew);
            if (!createdNew)
            {
                return;
            }

            var runnerPid = args.Length > 0 && int.TryParse(args[0], out var parsedPid) ? parsedPid : -1;
            Application.Start(initializationParameters =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                _ = new App(runnerPid);
            });
        }
    }
}
