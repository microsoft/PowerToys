// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Awake.Core.Models
{
    /// <summary>
    /// NOTIFYICONIDENTIFIER: says which notification icon is meant.
    /// </summary>
    internal struct NotifyIconIdentifier
    {
        public uint CbSize;
        public nint HWnd;
        public uint UId;
        public Guid GuidItem;
    }
}
