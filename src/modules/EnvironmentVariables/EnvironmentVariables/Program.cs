// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using System.Threading;

using Common.UI;
using ManagedCommon;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppLifecycle;

namespace EnvironmentVariables
{
    public static class Program
    {
        private const string InstanceKey = "PowerToys_EnvironmentVariables_Instance";

        [STAThread]
        public static void Main(string[] args)
        {
            Logger.InitializeLogger("\\EnvironmentVariables\\Logs");

            WinRT.ComWrappersSupport.InitializeComWrappers();

            var gpoState = PowerToys.GPOWrapper.GPOWrapper.GetConfiguredEnvironmentVariablesEnabledValue();
            if (gpoState == PowerToys.GPOWrapper.GpoRuleConfigured.Disabled)
            {
                Logger.LogWarning("Tried to start with a GPO policy setting the utility to always be disabled. Please contact your systems administrator.");
                return;
            }

            if (ModuleDirectLaunch.TryHandOff(
                args,
                "EnvironmentVariables",
                gpoState == PowerToys.GPOWrapper.GpoRuleConfigured.Enabled,
                () => SettingsDeepLink.OpenSettings(SettingsDeepLink.SettingsWindow.EnvironmentVariables),
                () => AppInstance.GetInstances().Any(instance => instance.Key == InstanceKey)))
            {
                return;
            }

            var instanceKey = AppInstance.FindOrRegisterForKey(InstanceKey);

            if (instanceKey.IsCurrent)
            {
                Microsoft.UI.Xaml.Application.Start((p) =>
                {
                    var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                    SynchronizationContext.SetSynchronizationContext(context);
                    _ = new App();
                });
            }
            else
            {
                Logger.LogWarning("Another instance of Environment Variables is running. Exiting.");
            }
        }
    }
}
