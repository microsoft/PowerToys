// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using Windows.Win32.Foundation;

namespace Microsoft.CmdPal.UI.Helpers;

internal static class WindowRegion
{
    // Bounds are physical pixels relative to the window, with exclusive right and bottom edges.
    internal static bool Set(HWND window, int left, int top, int right, int bottom)
    {
        var region = CreateRectRgn(left, top, right, bottom);
        if (region == IntPtr.Zero)
        {
            return false;
        }

        // SetWindowRgn transfers ownership to the system only on success.
        if (SetWindowRgn((nint)window, region, true) != 0)
        {
            return true;
        }

        _ = DeleteObject(region);
        return false;
    }

    internal static bool Clear(HWND window) => SetWindowRgn((nint)window, IntPtr.Zero, true) != 0;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, [MarshalAs(UnmanagedType.Bool)] bool bRedraw);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);
}
