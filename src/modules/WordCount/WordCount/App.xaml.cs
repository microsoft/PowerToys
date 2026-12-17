// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.ApplicationModel.Resources;
using WordCount.Core;
using WordCount.Platform;

namespace WordCount
{
    public sealed partial class App : Application, IDisposable
    {
        private readonly int runnerPid;
        private readonly CancellationTokenSource cancellation = new();
        private readonly CancellationTokenSource listenerCancellation = new();
        private Task? operation;
        private Task? listener;
        private ResultWindow? result;
        private bool stopping;
        private bool disposed;

        public App(int runnerPid)
        {
            this.runnerPid = runnerPid;
            var language = LanguageHelper.LoadLanguage();
            if (!string.IsNullOrEmpty(language))
            {
                Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = language;
            }

            InitializeComponent();
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            listener = Task.Run(() =>
            {
                using var terminate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PowerToys_WordCount_Terminate");
                if (WaitHandle.WaitAny([listenerCancellation.Token.WaitHandle, terminate]) == 1)
                {
                    queue.TryEnqueue(() => _ = StopAsync());
                }
            });
            if (runnerPid >= 0)
            {
                RunnerHelper.WaitForPowerToysRunner(runnerPid, () => queue.TryEnqueue(() => _ = StopAsync()));
            }

            operation = CountAndShowAsync();
        }

        private async Task CountAndShowAsync()
        {
            try
            {
                await CountAndShowResultAsync();
            }
            catch (Exception)
            {
                Logger.LogWarning("Word Count could not display its result.");
                DispatcherQueue.GetForCurrentThread().TryEnqueue(() => _ = StopAsync());
            }
        }

        private async Task CountAndShowResultAsync()
        {
            var resources = new ResourceLoader("PowerToys.WordCount.pri");
            string message;
            try
            {
                var counter = new SelectionCounter(new WindowsSelectionPlatform());
                var count = await counter.CountAsync(cancellation.Token);
                message = string.Format(
                    CultureInfo.CurrentCulture,
                    resources.GetString(count == 1 ? "SingleWord" : "MultipleWords"),
                    count);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                return;
            }
            catch (SelectionException exception)
            {
                message = resources.GetString(exception.Failure.ToString());
            }
            catch (Exception)
            {
                // Clipboard contents and selected text must never be logged.
                Logger.LogWarning("Word Count could not access the current selection.");
                message = resources.GetString(nameof(SelectionFailure.ClipboardUnavailable));
            }

            if (!stopping)
            {
                result = new ResultWindow(message, resources);
                result.Closed += (_, _) =>
                {
                    result = null;
                    _ = StopAsync();
                };
                result.Activate();
            }
        }

        private async Task StopAsync()
        {
            if (stopping)
            {
                return;
            }

            stopping = true;
            cancellation.Cancel();
            if (operation is not null)
            {
                await operation;
            }

            listenerCancellation.Cancel();
            if (listener is not null)
            {
                await listener;
            }

            result?.Close();
            Dispose();
            Exit();
        }

        public void Dispose()
        {
            if (!disposed)
            {
                cancellation.Dispose();
                listenerCancellation.Dispose();
                disposed = true;
            }

            GC.SuppressFinalize(this);
        }
    }
}
