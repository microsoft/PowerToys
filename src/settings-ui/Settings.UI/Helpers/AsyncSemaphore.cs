// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.PowerToys.Settings.UI.Helpers
{
    internal sealed class AsyncSemaphore : IDisposable
    {
        private readonly SemaphoreSlim _semaphore;
        private readonly Action _releaseAction;
        private int _disposed;

        public AsyncSemaphore(int initialCount)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(initialCount, 1);
            _semaphore = new SemaphoreSlim(initialCount, initialCount);
            _releaseAction = Release;
        }

        public async Task<IDisposable> EnterAsync(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new Releaser(_releaseAction);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _semaphore.Dispose();
        }

        private void Release()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            try
            {
                _semaphore.Release();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private sealed class Releaser : IDisposable
        {
            private Action? _release;

            public Releaser(Action release)
            {
                _release = release;
            }

            public void Dispose()
            {
                Interlocked.Exchange(ref _release, null)?.Invoke();
            }
        }
    }
}
