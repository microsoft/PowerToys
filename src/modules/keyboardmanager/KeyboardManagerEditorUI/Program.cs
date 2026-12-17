// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using KeyboardManagerEditorUI.Helpers;
using Microsoft.UI.Dispatching;

namespace KeyboardManagerEditorUI
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();

            using SingleInstanceHelper? singleInstance = SingleInstanceHelper.TryAcquire();
            if (singleInstance is null)
            {
                return 0;
            }

            Microsoft.UI.Xaml.Application.Start((p) =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new App(singleInstance);
            });

            return 0;
        }
    }
}
