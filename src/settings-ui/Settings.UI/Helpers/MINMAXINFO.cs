// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Microsoft.PowerToys.Settings.UI.Helpers
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MINMAXINFO
    {
        public POINT Reserved { get; set; }

        public POINT MaxSize { get; set; }

        public POINT MaxPosition { get; set; }

        public POINT MinTrackSize { get; set; }

        public POINT MaxTrackSize { get; set; }
    }
}
