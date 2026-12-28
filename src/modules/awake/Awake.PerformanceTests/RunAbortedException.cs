// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Thrown to unwind a run that the user cancelled.
    /// </summary>
    internal sealed class RunAbortedException : Exception
    {
        public RunAbortedException()
            : base("The run was cancelled.")
        {
        }

        public RunAbortedException(string message)
            : base(message)
        {
        }

        public RunAbortedException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
