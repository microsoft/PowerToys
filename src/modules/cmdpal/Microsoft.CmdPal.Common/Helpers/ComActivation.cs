// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;

namespace Microsoft.CmdPal.Common.Helpers;

internal static class ComActivation
{
    internal static unsafe HRESULT CreateInstance(Guid clsid, CLSCTX context, Guid iid, out nint instance)
    {
        // CsWinRT projections aren't unmanaged CsWin32 types. Activate IUnknown, then
        // query the projection's IID so the caller owns just that interface reference.
        var hr = PInvoke.CoCreateInstance(clsid, null, context, out IUnknown* unknown);
        if (hr.Failed)
        {
            instance = 0;
            return hr;
        }

        try
        {
            return (HRESULT)Marshal.QueryInterface((nint)unknown, in iid, out instance);
        }
        finally
        {
            unknown->Release();
        }
    }
}
