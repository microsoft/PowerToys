// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    /// <summary>A file watch that can schedule retries after a transient read failure without idle polling.</summary>
    internal interface IFileWatchRetryHandle : IDisposable
    {
        void RequestRetry();
    }
}
