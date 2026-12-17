// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using Microsoft.CmdPal.Common.Helpers;
using Windows.Win32.System.Com;
using WinRT;

namespace Microsoft.CmdPal.Common.WinGet.Interop;

public class WindowsPackageManagerStandardFactory : WindowsPackageManagerFactory
{
    public WindowsPackageManagerStandardFactory(ClsidContext clsidContext = ClsidContext.Prod)
        : base(clsidContext)
    {
    }

    protected override T CreateInstance<T>(Guid clsid, Guid iid)
    {
        var hr = ComActivation.CreateInstance(clsid, CLSCTX.CLSCTX_ALL, iid, out var instance);
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            return MarshalGeneric<T>.FromAbi(instance);
        }
        finally
        {
            Marshal.Release(instance);
        }
    }
}
