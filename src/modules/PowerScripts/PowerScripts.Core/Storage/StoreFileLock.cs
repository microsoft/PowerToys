// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;

namespace PowerScripts.Core.Storage;

internal static class StoreFileLock
{
    internal static FileStream Acquire(string dataPath, Func<Exception> timeoutError)
    {
        // Inherit the user's data-directory permissions rather than the first process's token DACL.
        // Keep the lock file separate from the atomically replaced data and never unlink it on release.
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(dataPath)!, ".locks"));
        var path = Path.Combine(directory.FullName, Path.GetFileName(dataPath) + ".lock");
        var timer = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.Read, FileShare.None);
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
            {
                if (timer.Elapsed >= TimeSpan.FromSeconds(5))
                {
                    throw timeoutError();
                }

                Thread.Sleep(25);
            }
        }
    }
}
