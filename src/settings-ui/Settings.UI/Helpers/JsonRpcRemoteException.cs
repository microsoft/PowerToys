// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;

namespace Microsoft.PowerToys.Settings.UI.Helpers
{
    internal sealed class JsonRpcRemoteException : Exception
    {
        public JsonRpcRemoteException(string message)
            : this(message, 0, null)
        {
        }

        public JsonRpcRemoteException(string message, int errorCode, string? remoteTypeName = null)
            : base(string.IsNullOrEmpty(message) ? "Remote JSON-RPC invocation failed." : message)
        {
            ErrorCode = errorCode;
            RemoteTypeName = remoteTypeName;
        }

        public int ErrorCode { get; }

        public string? RemoteTypeName { get; }
    }
}
