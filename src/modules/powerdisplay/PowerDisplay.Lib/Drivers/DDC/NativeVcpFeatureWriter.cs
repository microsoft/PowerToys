// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using static PowerDisplay.Common.Drivers.PInvoke;

namespace PowerDisplay.Common.Drivers.DDC
{
    /// <summary>
    /// The production <see cref="IVcpFeatureWriter"/>: one <c>SetVCPFeature</c> transaction,
    /// with no retry, pacing, or readback verification. Those belong to the caller — see
    /// <see cref="DdcCiController"/>.
    /// </summary>
    internal sealed class NativeVcpFeatureWriter : IVcpFeatureWriter
    {
        public VcpWriteAttempt Write(IntPtr handle, byte code, uint value) =>
            SetVCPFeature(handle, code, value)
                ? VcpWriteAttempt.Success()
                : VcpWriteAttempt.Failure(Marshal.GetLastWin32Error());
    }

    internal readonly record struct VcpWriteAttempt(bool IsSuccess, int ErrorCode)
    {
        public static VcpWriteAttempt Success() => new(true, 0);

        public static VcpWriteAttempt Failure(int errorCode) => new(false, errorCode);
    }

    internal interface IVcpFeatureWriter
    {
        VcpWriteAttempt Write(IntPtr handle, byte code, uint value);
    }
}
