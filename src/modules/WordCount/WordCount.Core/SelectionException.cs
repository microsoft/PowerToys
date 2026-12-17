// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace WordCount.Core
{
    public sealed class SelectionException : Exception
    {
        public SelectionException(SelectionFailure failure)
            : base(failure.ToString())
        {
            Failure = failure;
        }

        public SelectionException(SelectionFailure failure, Exception innerException)
            : base(failure.ToString(), innerException)
        {
            Failure = failure;
        }

        public SelectionFailure Failure { get; }
    }
}
