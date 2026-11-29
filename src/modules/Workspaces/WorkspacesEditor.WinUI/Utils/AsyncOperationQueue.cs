// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading.Tasks;

namespace WorkspacesEditor.Utils;

internal sealed class AsyncOperationQueue
{
    private readonly object _sync = new();
    private Task _tail = Task.CompletedTask;

    internal async Task<T> RunAsync<T>(Func<Task<T>> operation)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task previous;
        lock (_sync)
        {
            previous = _tail;
            _tail = completion.Task;
        }

        await previous;
        try
        {
            return await operation();
        }
        finally
        {
            completion.SetResult();
        }
    }
}
